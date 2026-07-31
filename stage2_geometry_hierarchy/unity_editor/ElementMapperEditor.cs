using UnityEngine;
using UnityEditor;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using BIMViewer;

public class ElementMapperEditor
{
    // IfcConvert mesh name pattern: product-{uuid}-body
    private static readonly Regex IfcConvertPattern = new Regex(
        @"^product-([0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})-body$",
        RegexOptions.IgnoreCase
    );

    // IFC GlobalId base64 character set (not standard base64)
    private const string IFC_CHARS = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz_$";

    /// <summary>
    /// Convert UUID string (with hyphens) to IFC base64 GlobalId (22 chars).
    /// Uses BigInteger for correct 128-bit arithmetic.
    /// </summary>
    private static string UuidToGlobalId(string uuidStr)
    {
        string hex = uuidStr.Replace("-", "");
        if (hex.Length != 32) return null;

        try
        {
            // Parse as positive BigInteger (prepend 00 to ensure positive)
            BigInteger num = BigInteger.Parse("00" + hex,
                System.Globalization.NumberStyles.HexNumber);

            char[] result = new char[22];
            for (int i = 21; i >= 0; i--)
            {
                result[i] = IFC_CHARS[(int)(num % 64)];
                num /= 64;
            }
            return new string(result);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Try to extract IFC GlobalId from an IfcConvert mesh name.
    /// Returns null if name does not match the product-{uuid}-body pattern.
    /// </summary>
    private static string TryGetGlobalIdFromIfcConvertName(string meshName)
    {
        Match match = IfcConvertPattern.Match(meshName);
        if (!match.Success) return null;

        string uuid = match.Groups[1].Value;
        return UuidToGlobalId(uuid);
    }

    // ─────────────────────────────────────────────────────────────────────
    // MAIN ENTRY POINT
    // mappingJsonPath is optional — pass null or empty when using IfcConvert
    // ─────────────────────────────────────────────────────────────────────

    public static int MapElementsFromJSON(string mappingJsonPath, string hierarchyJsonPath)
    {
        if (!File.Exists(hierarchyJsonPath))
        {
            EditorUtility.DisplayDialog("Error", $"Hierarchy file not found:\n{hierarchyJsonPath}", "OK");
            return 0;
        }

        GameObject hierarchyRoot = GameObject.Find("IFC_Hierarchy");
        if (hierarchyRoot == null)
        {
            EditorUtility.DisplayDialog("Error",
                "IFC_Hierarchy not found in scene.\n\nPlease build the hierarchy first.", "OK");
            return 0;
        }

        // mapping.json is optional — only loaded if path provided and file exists
        Dictionary<string, string> mappingData = new Dictionary<string, string>();
        bool hasMappingFile = !string.IsNullOrEmpty(mappingJsonPath) && File.Exists(mappingJsonPath);
        if (hasMappingFile)
        {
            mappingData = LoadMappingFile(mappingJsonPath);
            Debug.Log($"Loaded mapping file: {mappingData.Count} entries");
        }
        else
        {
            Debug.Log("No mapping file — using IfcConvert UUID→GlobalId conversion");
        }

        // Load containment map
        Dictionary<string, ContainmentData> containmentMap = LoadContainmentMap(hierarchyJsonPath);

        // Build hierarchy node lookup
        Dictionary<string, GameObject> hierarchyNodesByGlobalId = BuildHierarchyLookup(hierarchyRoot);

        // Find all meshes in scene
        MeshRenderer[] allMeshes = UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None);
        Debug.Log($"Found {allMeshes.Length} mesh renderers in scene");

        int mappedCount = 0;
        int notFoundCount = 0;

        foreach (MeshRenderer meshRenderer in allMeshes)
        {
            GameObject meshObject = meshRenderer.gameObject;

            if (meshObject.transform.IsChildOf(hierarchyRoot.transform))
                continue;

            if (MapSingleElement(meshObject, mappingData, containmentMap, hierarchyNodesByGlobalId))
                mappedCount++;
            else
                notFoundCount++;
        }

        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(
            UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene());

        Debug.Log($"Element mapping complete! Mapped: {mappedCount}, Not found: {notFoundCount}");

        EditorUtility.DisplayDialog("Mapping Complete",
            $"Element mapping complete!\n\n" +
            $"✓ Successfully mapped: {mappedCount}\n" +
            $"⚠ Not found in hierarchy: {notFoundCount}", "OK");

        return mappedCount;
    }

    // ─────────────────────────────────────────────────────────────────────
    // CORE MAPPING LOGIC
    // ─────────────────────────────────────────────────────────────────────

    private static bool MapSingleElement(
        GameObject meshObject,
        Dictionary<string, string> mappingData,
        Dictionary<string, ContainmentData> containmentMap,
        Dictionary<string, GameObject> hierarchyNodes)
    {
        string meshName = meshObject.name;
        string elementGlobalId = null;
        string revitId = null;

        // ── Path 1: IfcConvert mesh name (product-{uuid}-body) ────────────
        // Convert UUID directly to GlobalId — no mapping file needed
        string ifcConvertGlobalId = TryGetGlobalIdFromIfcConvertName(meshName);
        if (!string.IsNullOrEmpty(ifcConvertGlobalId))
        {
            elementGlobalId = ifcConvertGlobalId;
        }

        // ── Path 2: Revit mesh name (Wall_1200302) ────────────────────────
        // Extract Revit ID and look up GlobalId in mapping.json
        if (string.IsNullOrEmpty(elementGlobalId) && mappingData.Count > 0)
        {
            revitId = ExtractRevitIdFromName(meshName);
            if (!string.IsNullOrEmpty(revitId) && mappingData.ContainsKey(revitId))
            {
                elementGlobalId = mappingData[revitId];
            }
        }

        // ── Neither path worked ───────────────────────────────────────────
        if (string.IsNullOrEmpty(elementGlobalId))
        {
            Debug.LogWarning($"Could not resolve GlobalId for mesh: {meshName}");
            return false;
        }

        if (!containmentMap.ContainsKey(elementGlobalId))
        {
            Debug.LogWarning($"No containment info for GlobalId: {elementGlobalId}");
            return false;
        }

        ContainmentData data = containmentMap[elementGlobalId];
        string ifcType = data.IfcType;
        string containerGlobalId = data.ContainerGlobalId;

        // Add or update GlobalIdComponent
        GlobalIdComponent component = meshObject.GetComponent<GlobalIdComponent>();
        if (component == null)
        {
            component = meshObject.AddComponent<GlobalIdComponent>();
            Undo.RegisterCreatedObjectUndo(component, "Add GlobalId Component");
        }

        component.GlobalId = elementGlobalId;
        component.RevitId = revitId ?? "";
        component.ElementType = ifcType;
        component.ElementName = data.Name;

        // Rename GameObject from product-{uuid}-body to IFC element name
        string displayName = string.IsNullOrEmpty(data.Name) ? ifcType : data.Name;
        meshObject.name = displayName;

        // ── Spatial elements (IfcSpace, IfcSite) ─────────────────────────
        // Attach mesh directly to existing hierarchy node
        if (data.IsSpatial && hierarchyNodes.ContainsKey(elementGlobalId))
        {
            GameObject existingNode = hierarchyNodes[elementGlobalId];
            Undo.SetTransformParent(meshObject.transform, existingNode.transform,
                "Attach spatial mesh to hierarchy node");

            GlobalIdComponent existingComp = existingNode.GetComponent<GlobalIdComponent>();
            if (existingComp != null)
                component.ContainingStorey = existingComp.ContainingStorey;

            Debug.Log($"✓ Spatial: {meshObject.name} → {existingNode.name}");
            return true;
        }

        // ── Regular elements ──────────────────────────────────────────────
        if (!hierarchyNodes.ContainsKey(containerGlobalId))
        {
            Debug.LogWarning($"Container node not found: {containerGlobalId}");
            return false;
        }

        GameObject containerNode = hierarchyNodes[containerGlobalId];
        GameObject typeGroup = GetOrCreateTypeGroup(containerNode, ifcType);
        Undo.SetTransformParent(meshObject.transform, typeGroup.transform, "Map element to hierarchy");

        GlobalIdComponent containerComp = containerNode.GetComponent<GlobalIdComponent>();
        if (containerComp != null)
            component.ContainingStorey = containerComp.ElementName;

        Debug.Log($"✓ {meshObject.name} ({ifcType}) → {typeGroup.name} → {containerNode.name}");
        return true;
    }

    // ─────────────────────────────────────────────────────────────────────
    // FILE LOADERS — unchanged from original
    // ─────────────────────────────────────────────────────────────────────

    private static Dictionary<string, string> LoadMappingFile(string jsonPath)
    {
        Dictionary<string, string> mapping = new Dictionary<string, string>();

        string jsonContent = File.ReadAllText(jsonPath);
        JObject root = JObject.Parse(jsonContent);
        JObject mappingsObj = root["mappings"] as JObject;

        if (mappingsObj != null)
        {
            foreach (var kvp in mappingsObj)
            {
                string revitId = kvp.Key;
                JToken valueToken = kvp.Value;

                if (valueToken is JObject data)
                {
                    string globalId = data["globalId"]?.ToString();
                    if (!string.IsNullOrEmpty(globalId))
                        mapping[revitId] = globalId;
                }
                else if (valueToken.Type == JTokenType.String)
                {
                    string globalId = valueToken.ToString();
                    if (!string.IsNullOrEmpty(globalId))
                        mapping[revitId] = globalId;
                }
            }
        }
        else
        {
            JArray mappingsArray = root["mappings"] as JArray;
            if (mappingsArray != null)
            {
                foreach (JObject item in mappingsArray)
                {
                    string revitId = item["RevitId"]?.ToString();
                    string globalId = item["GlobalId"]?.ToString();
                    if (!string.IsNullOrEmpty(revitId) && !string.IsNullOrEmpty(globalId))
                        mapping[revitId] = globalId;
                }
            }
        }

        return mapping;
    }

    private static Dictionary<string, ContainmentData> LoadContainmentMap(string jsonPath)
    {
        Dictionary<string, ContainmentData> containment = new Dictionary<string, ContainmentData>();

        string jsonContent = File.ReadAllText(jsonPath);
        JObject hierarchyData = JObject.Parse(jsonContent);
        JObject containmentMap = hierarchyData["containment_map"] as JObject;

        if (containmentMap != null)
        {
            foreach (var kvp in containmentMap)
            {
                string elementGlobalId = kvp.Key;
                JToken value = kvp.Value;

                if (value is JObject obj)
                {
                    containment[elementGlobalId] = new ContainmentData
                    {
                        ContainerGlobalId = obj["container"]?.ToString(),
                        IfcType = obj["ifc_type"]?.ToString() ?? "IfcBuildingElement",
                        Name = obj["name"]?.ToString() ?? "",
                        IsSpatial = obj["is_spatial"]?.Value<bool>() ?? false,
                    };
                }
                else if (value.Type == JTokenType.String)
                {
                    containment[elementGlobalId] = new ContainmentData
                    {
                        ContainerGlobalId = value.ToString(),
                        IfcType = "IfcBuildingElement",
                        Name = "",
                        IsSpatial = false,
                    };
                }
            }
        }

        Debug.Log($"Loaded {containment.Count} containment relationships");
        return containment;
    }

    private static Dictionary<string, GameObject> BuildHierarchyLookup(GameObject hierarchyRoot)
    {
        Dictionary<string, GameObject> lookup = new Dictionary<string, GameObject>();

        GlobalIdComponent[] components = hierarchyRoot.GetComponentsInChildren<GlobalIdComponent>();
        foreach (GlobalIdComponent comp in components)
        {
            if (!string.IsNullOrEmpty(comp.GlobalId))
                lookup[comp.GlobalId] = comp.gameObject;
        }

        Debug.Log($"Built lookup for {lookup.Count} hierarchy nodes");
        return lookup;
    }

    // ─────────────────────────────────────────────────────────────────────
    // TYPE GROUPS — unchanged from original
    // ─────────────────────────────────────────────────────────────────────

    private static GameObject GetOrCreateTypeGroup(GameObject parent, string ifcType)
    {
        string groupName = GetTypeGroupName(ifcType);

        Transform existingGroup = parent.transform.Find(groupName);
        if (existingGroup != null)
            return existingGroup.gameObject;

        GameObject typeGroup = new GameObject(groupName);
        Undo.RegisterCreatedObjectUndo(typeGroup, "Create type group");
        Undo.SetTransformParent(typeGroup.transform, parent.transform, "Parent type group");

        GlobalIdComponent groupComp = typeGroup.AddComponent<GlobalIdComponent>();
        groupComp.ElementType = "TypeGroup";
        groupComp.ElementName = groupName;

        Debug.Log($"Created type group: {groupName} under {parent.name}");
        return typeGroup;
    }

    private static string GetTypeGroupName(string ifcType)
    {
        Dictionary<string, string> typeNames = new Dictionary<string, string>
        {
            { "IfcWall",                  "Walls"           },
            { "IfcWallStandardCase",      "Walls"           },
            { "IfcDoor",                  "Doors"           },
            { "IfcWindow",                "Windows"         },
            { "IfcSlab",                  "Slabs"           },
            { "IfcRoof",                  "Roofs"           },
            { "IfcBeam",                  "Beams"           },
            { "IfcColumn",                "Columns"         },
            { "IfcMember",                "Members"         },
            { "IfcPlate",                 "Plates"          },
            { "IfcFooting",               "Footings"        },
            { "IfcPile",                  "Piles"           },
            { "IfcStair",                 "Stairs"          },
            { "IfcStairFlight",           "Stairs"          },
            { "IfcRamp",                  "Ramps"           },
            { "IfcRampFlight",            "Ramps"           },
            { "IfcRailing",               "Railings"        },
            { "IfcCovering",              "Coverings"       },
            { "IfcCurtainWall",           "Curtain Walls"   },
            { "IfcFurnishingElement",     "Furniture"       },
            { "IfcFlowTerminal",          "Flow Terminals"  },
            { "IfcLightFixture",          "Lighting"        },
            { "IfcOpeningElement",        "Openings"        },
            { "IfcBuildingElementProxy",  "Generic Models"  },
            { "IfcAnnotation",            "Annotations"     },
        };

        if (typeNames.ContainsKey(ifcType))
            return typeNames[ifcType];

        if (ifcType.StartsWith("Ifc"))
            return ifcType.Substring(3) + "s";

        return ifcType + "s";
    }

    // ─────────────────────────────────────────────────────────────────────
    // LEGACY REVIT ID EXTRACTION — unchanged from original
    // ─────────────────────────────────────────────────────────────────────

    private static string ExtractRevitIdFromName(string name)
    {
        if (name.Contains("_"))
        {
            string[] parts = name.Split('_');
            foreach (string part in parts.Reverse())
            {
                string cleaned = part.StartsWith("ID") ? part.Substring(2) : part;
                if (IsNumeric(cleaned))
                    return cleaned;
            }
        }

        if (IsNumeric(name))
            return name;

        string numbers = new string(name.Where(char.IsDigit).ToArray());
        if (!string.IsNullOrEmpty(numbers))
            return numbers;

        return null;
    }

    private static bool IsNumeric(string text)
    {
        return int.TryParse(text, out _);
    }
}

// Stores containment data per element
public class ContainmentData
{
    public string ContainerGlobalId;
    public string IfcType;
    public string Name;
    public bool IsSpatial;
}