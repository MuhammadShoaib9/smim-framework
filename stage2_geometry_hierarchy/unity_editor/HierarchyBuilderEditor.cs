using UnityEngine;
using UnityEditor;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using BIMViewer;

public class HierarchyBuilderEditor
{
    public static int BuildHierarchyFromJSON(string jsonPath)
    {
        if (!File.Exists(jsonPath))
        {
            EditorUtility.DisplayDialog("Error", $"Hierarchy file not found:\n{jsonPath}", "OK");
            Debug.LogError($"Hierarchy file not found: {jsonPath}");
            return 0;
        }

        string jsonContent = File.ReadAllText(jsonPath);
        JObject hierarchyData = JObject.Parse(jsonContent);

        // ── Validate new format ───────────────────────────────────────────
        JObject root = hierarchyData["root"] as JObject;
        JObject spatialTree = hierarchyData["spatial_tree"] as JObject;

        if (root == null || spatialTree == null)
        {
            EditorUtility.DisplayDialog("Error",
                "hierarchy.json is missing 'root' or 'spatial_tree'.\n\n" +
                "Make sure you generated this file with ifc_to_unity.py.", "OK");
            return 0;
        }

        // ── Clear existing hierarchy ──────────────────────────────────────
        GameObject existingHierarchy = GameObject.Find("IFC_Hierarchy");
        if (existingHierarchy != null)
        {
            if (!EditorUtility.DisplayDialog("Hierarchy Exists",
                "An IFC_Hierarchy already exists. Replace it?",
                "Yes", "Cancel"))
                return 0;

            Object.DestroyImmediate(existingHierarchy);
        }

        // ── Create root GameObject ────────────────────────────────────────
        GameObject hierarchyRoot = new GameObject("IFC_Hierarchy");
        Undo.RegisterCreatedObjectUndo(hierarchyRoot, "Create IFC Hierarchy");

        // ── Build tree recursively from spatial_tree ──────────────────────
        int nodeCount = 0;
        Dictionary<string, GameObject> createdNodes = new Dictionary<string, GameObject>();

        string rootGlobalId = root["GlobalId"]?.ToString();
        string rootType = root["type"]?.ToString() ?? "IfcProject";
        string rootName = root["name"]?.ToString() ?? "";

        // Create IfcProject node under hierarchy root
        GameObject projectNode = CreateNode(rootGlobalId, rootType, rootName, hierarchyRoot);
        createdNodes[rootGlobalId] = projectNode;
        nodeCount++;

        // Recursively build children from spatial_tree
        BuildChildren(rootGlobalId, projectNode, spatialTree, createdNodes, ref nodeCount);

        // ── Mark scene dirty ──────────────────────────────────────────────
        EditorUtility.SetDirty(hierarchyRoot);
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(
            UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene());

        Debug.Log($"Hierarchy built successfully! {nodeCount} nodes created.");
        EditorUtility.DisplayDialog("Success",
            $"Hierarchy built successfully!\n\nNodes created: {nodeCount}", "OK");

        return nodeCount;
    }

    // ─────────────────────────────────────────────────────────────────────
    // Recursively create child nodes from spatial_tree
    // spatial_tree format: { parentGlobalId: [ {GlobalId, type, name}, ... ] }
    // ─────────────────────────────────────────────────────────────────────

    private static void BuildChildren(
        string parentGlobalId,
        GameObject parentObject,
        JObject spatialTree,
        Dictionary<string, GameObject> createdNodes,
        ref int nodeCount)
    {
        // Check if this parent has children in the spatial tree
        if (!spatialTree.ContainsKey(parentGlobalId))
            return;

        JArray children = spatialTree[parentGlobalId] as JArray;
        if (children == null || children.Count == 0)
            return;

        foreach (JObject child in children)
        {
            string globalId = child["GlobalId"]?.ToString();
            string type = child["type"]?.ToString() ?? "IfcElement";
            string name = child["name"]?.ToString() ?? "";

            if (string.IsNullOrEmpty(globalId))
            {
                Debug.LogWarning("Child node has no GlobalId — skipping");
                continue;
            }

            // Create the child node
            GameObject childNode = CreateNode(globalId, type, name, parentObject);
            createdNodes[globalId] = childNode;
            nodeCount++;

            // Recurse — this child may also have children
            BuildChildren(globalId, childNode, spatialTree, createdNodes, ref nodeCount);
        }
    }

    // ─────────────────────────────────────────────────────────────────────
    // Create a single hierarchy GameObject with GlobalIdComponent
    // ─────────────────────────────────────────────────────────────────────

    private static GameObject CreateNode(
        string globalId,
        string type,
        string name,
        GameObject parent)
    {
        // Name: use IFC element name if available, otherwise type
        string displayName = string.IsNullOrEmpty(name)
            ? type
            : $"{type}_{name}";

        GameObject node = new GameObject(displayName);
        node.transform.SetParent(parent.transform);
        Undo.RegisterCreatedObjectUndo(node, "Create Hierarchy Node");

        // Attach GlobalIdComponent
        GlobalIdComponent comp = node.AddComponent<GlobalIdComponent>();
        comp.GlobalId = globalId;
        comp.ElementType = type;
        comp.ElementName = name;

        return node;
    }
}