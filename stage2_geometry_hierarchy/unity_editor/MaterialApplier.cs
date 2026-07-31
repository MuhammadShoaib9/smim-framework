using UnityEngine;
using UnityEditor;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Globalization;

/// <summary>
/// MaterialApplier - Applies IFC materials from MTL file to Unity meshes.
/// 
/// Workflow:
///   1. Reads MTL file → builds materialName → Color dictionary
///   2. Reads OBJ file → builds meshGroupName → materialName dictionary
///   3. Finds all GameObjects with product-{uuid}-body names (before Map Elements renames them)
///   4. Creates Unity .mat files in Assets/Materials/ folder
///   5. Assigns materials to MeshRenderers
/// 
/// IMPORTANT: Run BEFORE Build Hierarchy and Map Elements.
/// After Map Elements runs, mesh names change to IFC element names and lookup breaks.
/// </summary>
public class MaterialApplier
{
    // ─────────────────────────────────────────────────────────────────────
    // MAIN ENTRY POINT
    // ─────────────────────────────────────────────────────────────────────

    public static int ApplyMaterials(string objPath, string mtlPath)
    {
        // ── Validate paths ───────────────────────────────────────────────
        if (!File.Exists(objPath))
        {
            EditorUtility.DisplayDialog("Error", $"OBJ file not found:\n{objPath}", "OK");
            return 0;
        }

        if (!File.Exists(mtlPath))
        {
            EditorUtility.DisplayDialog("Error", $"MTL file not found:\n{mtlPath}", "OK");
            return 0;
        }

        // ── Step 1: Parse MTL → materialName → Color ─────────────────────
        Dictionary<string, MaterialData> mtlMaterials = ParseMTL(mtlPath);
        Debug.Log($"Parsed MTL: {mtlMaterials.Count} materials");

        if (mtlMaterials.Count == 0)
        {
            EditorUtility.DisplayDialog("Warning",
                "No materials found in MTL file.\n\nCheck file format.", "OK");
            return 0;
        }

        // ── Step 2: Parse OBJ → meshGroupName → materialName ─────────────
        Dictionary<string, string> meshToMaterial = ParseOBJ(objPath);
        Debug.Log($"Parsed OBJ: {meshToMaterial.Count} mesh-material mappings");

        // ── Step 3: Create Materials folder if needed ────────────────────
        string materialsFolder = "Assets/Materials";
        if (!AssetDatabase.IsValidFolder(materialsFolder))
        {
            AssetDatabase.CreateFolder("Assets", "Materials");
            Debug.Log("Created Assets/Materials folder");
        }

        // ── Step 4: Create or get Unity materials ────────────────────────
        Dictionary<string, Material> unityMaterials = new Dictionary<string, Material>();

        foreach (var kvp in mtlMaterials)
        {
            string matName = kvp.Key;
            MaterialData matData = kvp.Value;

            // Sanitize material name for file system
            string safeName = SanitizeFileName(matName);
            string matPath = $"{materialsFolder}/{safeName}.mat";

            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);

            if (mat == null)
            {
                // Create new material
                mat = new Material(Shader.Find("Standard"));
                mat.name = matName;

                // Set diffuse color
                mat.SetColor("_Color", matData.DiffuseColor);

                // Set specular if present
                if (matData.HasSpecular)
                {
                    mat.SetColor("_SpecColor", matData.SpecularColor);
                    mat.SetFloat("_Glossiness", 0.5f);
                }

                // Set transparency if present
                if (matData.Transparency < 1.0f)
                {
                    SetMaterialTransparent(mat, matData.Transparency);
                }

                AssetDatabase.CreateAsset(mat, matPath);
                Debug.Log($"Created material: {matPath}");
            }

            unityMaterials[matName] = mat;
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        // ── Step 5: Find meshes and apply materials ──────────────────────
        MeshRenderer[] allMeshes = Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None);
        Debug.Log($"Found {allMeshes.Length} mesh renderers in scene");

        int appliedCount = 0;
        int notFoundCount = 0;

        foreach (MeshRenderer meshRenderer in allMeshes)
        {
            string meshName = meshRenderer.gameObject.name;

            // Check if this mesh has a material mapping
            if (!meshToMaterial.ContainsKey(meshName))
            {
                // Maybe it's already been renamed — skip
                continue;
            }

            string materialName = meshToMaterial[meshName];

            // Find the Unity material
            if (!unityMaterials.ContainsKey(materialName))
            {
                Debug.LogWarning($"Material '{materialName}' not found for mesh '{meshName}'");
                notFoundCount++;
                continue;
            }

            Material mat = unityMaterials[materialName];

            // Apply material
            Undo.RecordObject(meshRenderer, "Apply Material");
            meshRenderer.sharedMaterial = mat;
            appliedCount++;

            Debug.Log($"✓ Applied '{materialName}' to '{meshName}'");
        }

        // ── Summary ──────────────────────────────────────────────────────
        Debug.Log($"Material application complete! Applied: {appliedCount}, Not found: {notFoundCount}");

        EditorUtility.DisplayDialog("Materials Applied",
            $"Material application complete!\n\n" +
            $"✓ Materials created: {unityMaterials.Count}\n" +
            $"✓ Meshes updated: {appliedCount}\n" +
            $"⚠ Not found: {notFoundCount}", "OK");

        return appliedCount;
    }

    // ─────────────────────────────────────────────────────────────────────
    // PARSE MTL FILE
    // Format:
    //   newmtl Anstrich
    //   Kd 0.81 0.81 0.81
    //   Ks 0.09 0.09 0.09
    //   d 0.12  (transparency)
    // ─────────────────────────────────────────────────────────────────────

    private static Dictionary<string, MaterialData> ParseMTL(string mtlPath)
    {
        Dictionary<string, MaterialData> materials = new Dictionary<string, MaterialData>();

        string[] lines = File.ReadAllLines(mtlPath);
        string currentMaterial = null;
        MaterialData currentData = null;

        foreach (string rawLine in lines)
        {
            string line = rawLine.Trim();
            if (string.IsNullOrEmpty(line) || line.StartsWith("#"))
                continue;

            // New material
            if (line.StartsWith("newmtl "))
            {
                // Save previous material
                if (currentMaterial != null && currentData != null)
                {
                    materials[currentMaterial] = currentData;
                }

                currentMaterial = line.Substring(7).Trim();
                currentData = new MaterialData();
                continue;
            }

            if (currentData == null)
                continue;

            // Diffuse color: Kd R G B
            if (line.StartsWith("Kd "))
            {
                float[] rgb = ParseColorLine(line.Substring(3));
                if (rgb != null)
                {
                    currentData.DiffuseColor = new Color(rgb[0], rgb[1], rgb[2], 1f);
                }
            }
            // Specular color: Ks R G B
            else if (line.StartsWith("Ks "))
            {
                float[] rgb = ParseColorLine(line.Substring(3));
                if (rgb != null)
                {
                    currentData.SpecularColor = new Color(rgb[0], rgb[1], rgb[2], 1f);
                    currentData.HasSpecular = true;
                }
            }
            // Transparency: d value (1 = opaque, 0 = fully transparent)
            else if (line.StartsWith("d "))
            {
                if (float.TryParse(line.Substring(2).Trim(),
                    NumberStyles.Float, CultureInfo.InvariantCulture, out float d))
                {
                    currentData.Transparency = d;
                }
            }
            // Alternative transparency: Tr value (0 = opaque, 1 = fully transparent)
            else if (line.StartsWith("Tr "))
            {
                if (float.TryParse(line.Substring(3).Trim(),
                    NumberStyles.Float, CultureInfo.InvariantCulture, out float tr))
                {
                    currentData.Transparency = 1f - tr;
                }
            }
        }

        // Save last material
        if (currentMaterial != null && currentData != null)
        {
            materials[currentMaterial] = currentData;
        }

        return materials;
    }

    private static float[] ParseColorLine(string colorStr)
    {
        string[] parts = colorStr.Trim().Split(new[] { ' ', '\t' },
            System.StringSplitOptions.RemoveEmptyEntries);

        if (parts.Length < 3)
            return null;

        float[] rgb = new float[3];
        for (int i = 0; i < 3; i++)
        {
            if (!float.TryParse(parts[i], NumberStyles.Float,
                CultureInfo.InvariantCulture, out rgb[i]))
            {
                return null;
            }
        }

        return rgb;
    }

    // ─────────────────────────────────────────────────────────────────────
    // PARSE OBJ FILE
    // Format:
    //   g product-{uuid}-body
    //   usemtl Anstrich
    // ─────────────────────────────────────────────────────────────────────

    private static Dictionary<string, string> ParseOBJ(string objPath)
    {
        Dictionary<string, string> meshToMaterial = new Dictionary<string, string>();

        string[] lines = File.ReadAllLines(objPath);
        string currentGroup = null;
        string currentMaterial = null;

        foreach (string rawLine in lines)
        {
            string line = rawLine.Trim();
            if (string.IsNullOrEmpty(line) || line.StartsWith("#"))
                continue;

            // Group name: g product-{uuid}-body
            if (line.StartsWith("g "))
            {
                // Save previous group's material if we have both
                if (currentGroup != null && currentMaterial != null)
                {
                    // Only save first material for each group
                    if (!meshToMaterial.ContainsKey(currentGroup))
                    {
                        meshToMaterial[currentGroup] = currentMaterial;
                    }
                }

                currentGroup = line.Substring(2).Trim();
                currentMaterial = null; // Reset for new group
            }
            // Material name: usemtl Anstrich
            else if (line.StartsWith("usemtl "))
            {
                // Take first usemtl in each group (primary material)
                if (currentMaterial == null)
                {
                    currentMaterial = line.Substring(7).Trim();
                }
            }
        }

        // Save last group
        if (currentGroup != null && currentMaterial != null)
        {
            if (!meshToMaterial.ContainsKey(currentGroup))
            {
                meshToMaterial[currentGroup] = currentMaterial;
            }
        }

        return meshToMaterial;
    }

    // ─────────────────────────────────────────────────────────────────────
    // HELPERS
    // ─────────────────────────────────────────────────────────────────────

    private static string SanitizeFileName(string name)
    {
        // Replace invalid characters with underscore
        char[] invalid = Path.GetInvalidFileNameChars();
        foreach (char c in invalid)
        {
            name = name.Replace(c, '_');
        }

        // Also replace comma (common in German material names like "Kiefer,_glänzend")
        name = name.Replace(',', '_');

        return name;
    }

    private static void SetMaterialTransparent(Material mat, float alpha)
    {
        // Set Standard shader to Transparent mode
        mat.SetFloat("_Mode", 3); // Transparent
        mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
        mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        mat.SetInt("_ZWrite", 0);
        mat.DisableKeyword("_ALPHATEST_ON");
        mat.EnableKeyword("_ALPHABLEND_ON");
        mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
        mat.renderQueue = 3000;

        // Set alpha
        Color color = mat.GetColor("_Color");
        color.a = alpha;
        mat.SetColor("_Color", color);
    }
}

// ─────────────────────────────────────────────────────────────────────────
// DATA CLASSES
// ─────────────────────────────────────────────────────────────────────────

public class MaterialData
{
    public Color DiffuseColor = new Color(0.7f, 0.7f, 0.7f, 1f); // Default grey
    public Color SpecularColor = Color.white;
    public bool HasSpecular = false;
    public float Transparency = 1f; // 1 = opaque
}