using UnityEngine;
using System.Collections.Generic;
using BIMViewer;

namespace BIMViewer
{
    /// <summary>
    /// Highlights elements in the Unity scene based on GlobalId.
    /// Supports X-ray mode to fade non-highlighted elements.
    /// Supports multiple colors for different element groups.
    /// </summary>
    public static class ElementHighlighter
    {
        // ═══════════════════════════════════════════════════════
        // SETTINGS
        // ═══════════════════════════════════════════════════════

        public static Color HighlightColor = new Color(1f, 0.9f, 0.2f, 1f);
        public static float FadeAlpha = 0.15f;
        public static bool XRayModeEnabled = false;

        // Color palette for multiple groups
        private static readonly Color[] ColorPalette = new Color[]
        {
            new Color(1f, 0.9f, 0.2f, 1f),    // Yellow
            new Color(0.2f, 0.8f, 1f, 1f),    // Cyan
            new Color(0.6f, 1f, 0.3f, 1f),    // Lime Green
            new Color(1f, 0.5f, 0.2f, 1f),    // Orange
            new Color(1f, 0.4f, 0.8f, 1f),    // Magenta
            new Color(0.5f, 0.5f, 1f, 1f),    // Light Blue
        };

        // Storage
        private static Dictionary<GameObject, Material[]> originalMaterials = new Dictionary<GameObject, Material[]>();
        private static Dictionary<GameObject, Material[]> fadedMaterials = new Dictionary<GameObject, Material[]>();
        private static HashSet<GameObject> highlightedObjects = new HashSet<GameObject>();
        private static HashSet<GameObject> fadedObjects = new HashSet<GameObject>();

        // Cached highlight materials (one per color)
        private static Dictionary<Color, Material> highlightMaterials = new Dictionary<Color, Material>();
        private static Dictionary<Color, Material> transparentHighlightMaterials = new Dictionary<Color, Material>();

        // ═══════════════════════════════════════════════════════
        // PUBLIC API - SINGLE COLOR
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Highlight all elements with the given GlobalIds (single color - yellow).
        /// </summary>
        public static int HighlightElements(List<string> globalIds)
        {
            if (globalIds == null || globalIds.Count == 0)
            {
                Debug.Log("No GlobalIds to highlight");
                return 0;
            }

            // Clear previous highlights first
            ClearHighlights();

            // Build lookup set
            HashSet<string> targetIds = new HashSet<string>(globalIds);

            // Find all GlobalIdComponents
            GlobalIdComponent[] allComponents = Object.FindObjectsOfType<GlobalIdComponent>();

            int highlightedCount = 0;

            foreach (GlobalIdComponent comp in allComponents)
            {
                if (string.IsNullOrEmpty(comp.GlobalId))
                    continue;

                if (targetIds.Contains(comp.GlobalId))
                {
                    HighlightObject(comp.gameObject, HighlightColor);
                    highlightedCount++;
                }
            }

            // Apply X-ray mode if enabled
            if (XRayModeEnabled)
            {
                ApplyXRayMode();
            }

            Debug.Log($"Highlighted {highlightedCount} of {globalIds.Count} elements");
            return highlightedCount;
        }

        // ═══════════════════════════════════════════════════════
        // PUBLIC API - MULTIPLE COLORS
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Highlight multiple groups of elements with different colors.
        /// Key = group name (for logging), Value = list of GlobalIds
        /// </summary>
        public static Dictionary<string, int> HighlightGroups(Dictionary<string, List<string>> groups)
        {
            // Default: all groups are solid
            Dictionary<string, bool> transparentGroups = new Dictionary<string, bool>();
            foreach (var g in groups) transparentGroups[g.Key] = false;

            return HighlightGroups(groups, transparentGroups);
        }

        /// <summary>
        /// Highlight multiple groups with different colors.
        /// transparentGroups specifies which groups should be semi-transparent.
        /// </summary>
        public static Dictionary<string, int> HighlightGroups(Dictionary<string, List<string>> groups, Dictionary<string, bool> transparentGroups)
        {
            if (groups == null || groups.Count == 0)
            {
                Debug.Log("No groups to highlight");
                return new Dictionary<string, int>();
            }

            // Clear previous highlights first
            ClearHighlights();

            // Build lookup: GlobalId → (Color, IsTransparent)
            Dictionary<string, (Color color, bool transparent)> idToStyle = new Dictionary<string, (Color, bool)>();
            int colorIndex = 0;

            foreach (var group in groups)
            {
                Color color = ColorPalette[colorIndex % ColorPalette.Length];
                bool isTransparent = transparentGroups.ContainsKey(group.Key) && transparentGroups[group.Key];

                foreach (string globalId in group.Value)
                {
                    if (!idToStyle.ContainsKey(globalId))
                    {
                        idToStyle[globalId] = (color, isTransparent);
                    }
                }

                colorIndex++;
            }

            // Find all GlobalIdComponents
            GlobalIdComponent[] allComponents = Object.FindObjectsOfType<GlobalIdComponent>();

            // Track counts per group
            Dictionary<string, int> highlightedCounts = new Dictionary<string, int>();
            foreach (var group in groups)
            {
                highlightedCounts[group.Key] = 0;
            }

            // Highlight elements
            foreach (GlobalIdComponent comp in allComponents)
            {
                if (string.IsNullOrEmpty(comp.GlobalId))
                    continue;

                if (idToStyle.TryGetValue(comp.GlobalId, out var style))
                {
                    HighlightObject(comp.gameObject, style.color, style.transparent);

                    // Update count for matching group
                    foreach (var group in groups)
                    {
                        if (group.Value.Contains(comp.GlobalId))
                        {
                            highlightedCounts[group.Key]++;
                            break;
                        }
                    }
                }
            }

            // Apply X-ray mode if enabled
            if (XRayModeEnabled)
            {
                ApplyXRayMode();
            }

            // Log results
            foreach (var count in highlightedCounts)
            {
                Debug.Log($"Highlighted {count.Value} elements for group '{count.Key}'");
            }

            return highlightedCounts;
        }

        /// <summary>
        /// Get the color for a specific group index.
        /// </summary>
        public static Color GetGroupColor(int index)
        {
            return ColorPalette[index % ColorPalette.Length];
        }

        /// <summary>
        /// Get color names for legend display.
        /// </summary>
        public static string GetColorName(int index)
        {
            string[] names = { "Yellow", "Cyan", "Lime", "Orange", "Magenta", "Blue" };
            return names[index % names.Length];
        }

        // ═══════════════════════════════════════════════════════
        // PUBLIC API - CONTROLS
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Clear all highlights and restore original materials.
        /// </summary>
        public static void ClearHighlights()
        {
            // Turn off X-ray mode first
            XRayModeEnabled = false;

            // Restore highlighted objects
            foreach (var kvp in originalMaterials)
            {
                GameObject obj = kvp.Key;
                Material[] origMats = kvp.Value;

                if (obj == null) continue;

                MeshRenderer renderer = obj.GetComponent<MeshRenderer>();
                if (renderer != null && origMats != null)
                {
                    renderer.sharedMaterials = origMats;
                }
            }

            // Restore faded objects
            foreach (var kvp in fadedMaterials)
            {
                GameObject obj = kvp.Key;
                Material[] origMats = kvp.Value;

                if (obj == null) continue;

                MeshRenderer renderer = obj.GetComponent<MeshRenderer>();
                if (renderer != null && origMats != null)
                {
                    renderer.sharedMaterials = origMats;
                }
            }

            originalMaterials.Clear();
            fadedMaterials.Clear();
            highlightedObjects.Clear();
            fadedObjects.Clear();

            Debug.Log("Cleared all highlights and restored materials");
        }

        /// <summary>
        /// Toggle X-ray mode on/off.
        /// </summary>
        public static void SetXRayMode(bool enabled)
        {
            XRayModeEnabled = enabled;

            if (enabled && highlightedObjects.Count > 0)
            {
                ApplyXRayMode();
            }
            else if (!enabled)
            {
                RestoreFadedObjects();
            }
        }

        /// <summary>
        /// Set fade alpha for X-ray mode.
        /// </summary>
        public static void SetFadeAlpha(float alpha)
        {
            FadeAlpha = Mathf.Clamp(alpha, 0.05f, 0.5f);

            // Update existing faded objects
            if (XRayModeEnabled && fadedObjects.Count > 0)
            {
                UpdateFadeAlpha();
            }
        }

        /// <summary>
        /// Check if any elements are currently highlighted.
        /// </summary>
        public static bool HasHighlights()
        {
            return highlightedObjects.Count > 0;
        }

        /// <summary>
        /// Get count of currently highlighted elements.
        /// </summary>
        public static int HighlightCount()
        {
            return highlightedObjects.Count;
        }

        /// <summary>
        /// Select all highlighted objects in Unity Editor.
        /// </summary>
        public static void SelectHighlightedObjects()
        {
#if UNITY_EDITOR
            if (highlightedObjects.Count == 0)
            {
                Debug.Log("No highlighted objects to select");
                return;
            }

            List<GameObject> validObjects = new List<GameObject>();
            foreach (GameObject obj in highlightedObjects)
            {
                if (obj != null)
                    validObjects.Add(obj);
            }

            UnityEditor.Selection.objects = validObjects.ToArray();
            Debug.Log($"Selected {validObjects.Count} objects");
#endif
        }

        /// <summary>
        /// Focus camera on highlighted objects.
        /// </summary>
        public static void FocusOnHighlighted()
        {
#if UNITY_EDITOR
            if (highlightedObjects.Count == 0) return;

            Bounds bounds = new Bounds();
            bool first = true;

            foreach (GameObject obj in highlightedObjects)
            {
                if (obj == null) continue;

                MeshRenderer renderer = obj.GetComponent<MeshRenderer>();
                if (renderer != null)
                {
                    if (first)
                    {
                        bounds = renderer.bounds;
                        first = false;
                    }
                    else
                    {
                        bounds.Encapsulate(renderer.bounds);
                    }
                }
            }

            if (!first)
            {
                UnityEditor.SceneView.lastActiveSceneView?.Frame(bounds, false);
            }
#endif
        }

        // ═══════════════════════════════════════════════════════
        // INTERNAL - HIGHLIGHTING
        // ═══════════════════════════════════════════════════════

        private static void HighlightObject(GameObject obj, Color color, bool transparent = false)
        {
            if (obj == null) return;
            if (highlightedObjects.Contains(obj)) return;

            MeshRenderer renderer = obj.GetComponent<MeshRenderer>();
            if (renderer == null) return;

            // Store original materials
            originalMaterials[obj] = renderer.sharedMaterials;
            highlightedObjects.Add(obj);

            // Get or create highlight material for this color
            Material highlightMat = transparent
                ? GetOrCreateTransparentHighlightMaterial(color)
                : GetOrCreateHighlightMaterial(color);

            // Apply highlight material
            Material[] highlightMats = new Material[renderer.sharedMaterials.Length];
            for (int i = 0; i < highlightMats.Length; i++)
            {
                highlightMats[i] = highlightMat;
            }
            renderer.sharedMaterials = highlightMats;
        }

        private static Material GetOrCreateHighlightMaterial(Color color)
        {
            if (highlightMaterials.TryGetValue(color, out Material existing))
            {
                return existing;
            }

            Material mat = new Material(Shader.Find("Standard"));
            mat.name = $"BIM_Highlight_{color.GetHashCode()}";
            mat.color = color;

            // Enable emission for glow
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", color * 0.5f);

            mat.SetFloat("_Glossiness", 0.8f);
            mat.SetFloat("_Metallic", 0.2f);

            highlightMaterials[color] = mat;
            return mat;
        }

        private static Material GetOrCreateTransparentHighlightMaterial(Color color)
        {
            if (transparentHighlightMaterials.TryGetValue(color, out Material existing))
            {
                return existing;
            }

            Material mat = new Material(Shader.Find("Standard"));
            mat.name = $"BIM_Highlight_Trans_{color.GetHashCode()}";

            // Semi-transparent color
            Color transColor = color;
            transColor.a = 0.35f;
            mat.color = transColor;

            // Enable emission for glow (dimmer for transparent)
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", color * 0.3f);

            // Set to transparent rendering mode
            mat.SetFloat("_Mode", 3); // Transparent
            mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            mat.SetInt("_ZWrite", 0);
            mat.DisableKeyword("_ALPHATEST_ON");
            mat.EnableKeyword("_ALPHABLEND_ON");
            mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            mat.renderQueue = 3000;

            mat.SetFloat("_Glossiness", 0.5f);
            mat.SetFloat("_Metallic", 0.1f);

            transparentHighlightMaterials[color] = mat;
            return mat;
        }

        // ═══════════════════════════════════════════════════════
        // INTERNAL - X-RAY MODE
        // ═══════════════════════════════════════════════════════

        private static void ApplyXRayMode()
        {
            // Find all renderers in scene
            MeshRenderer[] allRenderers = Object.FindObjectsOfType<MeshRenderer>();

            foreach (MeshRenderer renderer in allRenderers)
            {
                GameObject obj = renderer.gameObject;

                // Skip if already highlighted
                if (highlightedObjects.Contains(obj)) continue;

                // Skip if already faded
                if (fadedObjects.Contains(obj)) continue;

                // Skip if no GlobalIdComponent (not a BIM element)
                GlobalIdComponent comp = obj.GetComponent<GlobalIdComponent>();
                if (comp == null) continue;

                // Store original and apply fade
                fadedMaterials[obj] = renderer.sharedMaterials;
                fadedObjects.Add(obj);

                // Create faded materials
                Material[] fadedMats = new Material[renderer.sharedMaterials.Length];
                for (int i = 0; i < fadedMats.Length; i++)
                {
                    fadedMats[i] = CreateFadedMaterial(renderer.sharedMaterials[i]);
                }
                renderer.sharedMaterials = fadedMats;
            }

            Debug.Log($"X-Ray mode: Faded {fadedObjects.Count} objects");
        }

        private static void RestoreFadedObjects()
        {
            foreach (var kvp in fadedMaterials)
            {
                GameObject obj = kvp.Key;
                Material[] origMats = kvp.Value;

                if (obj == null) continue;

                MeshRenderer renderer = obj.GetComponent<MeshRenderer>();
                if (renderer != null && origMats != null)
                {
                    renderer.sharedMaterials = origMats;
                }
            }

            fadedMaterials.Clear();
            fadedObjects.Clear();

            Debug.Log("Restored faded objects");
        }

        private static void UpdateFadeAlpha()
        {
            foreach (GameObject obj in fadedObjects)
            {
                if (obj == null) continue;

                MeshRenderer renderer = obj.GetComponent<MeshRenderer>();
                if (renderer == null) continue;

                foreach (Material mat in renderer.sharedMaterials)
                {
                    if (mat != null && mat.name.StartsWith("BIM_Faded"))
                    {
                        Color c = mat.color;
                        c.a = FadeAlpha;
                        mat.color = c;
                    }
                }
            }
        }

        private static Material CreateFadedMaterial(Material original)
        {
            Material mat = new Material(Shader.Find("Standard"));
            mat.name = "BIM_Faded";

            // Copy base color but make transparent
            if (original != null && original.HasProperty("_Color"))
            {
                Color c = original.color;
                c.a = FadeAlpha;
                mat.color = c;
            }
            else
            {
                mat.color = new Color(0.5f, 0.5f, 0.5f, FadeAlpha);
            }

            // Set to transparent rendering mode
            mat.SetFloat("_Mode", 3); // Transparent
            mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            mat.SetInt("_ZWrite", 0);
            mat.DisableKeyword("_ALPHATEST_ON");
            mat.EnableKeyword("_ALPHABLEND_ON");
            mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            mat.renderQueue = 3000;

            return mat;
        }
    }
}