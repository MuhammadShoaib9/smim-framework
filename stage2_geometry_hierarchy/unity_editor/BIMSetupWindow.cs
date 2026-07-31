using UnityEngine;
using UnityEditor;
using BIMViewer;

namespace BIMViewer
{
    public class BIMSetupWindow : EditorWindow
    {
        // File paths
        private string objPath = "Assets/Models/model.obj";
        private string mtlPath = "Assets/Models/model.mtl";
        private string hierarchyJsonPath = "Assets/Data/hierarchy.json";

        // Neo4j settings
        private string neo4jUri = "http://localhost:7474";
        private string neo4jDatabase = "neo4j";
        private string neo4jUsername = "neo4j";
        private string neo4jPassword = "";

        // Status
        private string materialStatus = "Not applied";
        private string hierarchyStatus = "Not built";
        private string mappingStatus = "Not mapped";
        private string neo4jStatus = "Not tested";
        private int materialsAppliedCount = 0;
        private int hierarchyNodesCount = 0;
        private int elementsMappedCount = 0;

        // Scroll position
        private Vector2 scrollPosition;

        [MenuItem("Window/BIM Tools/Setup Window")]
        public static void ShowWindow()
        {
            BIMSetupWindow window = GetWindow<BIMSetupWindow>("BIM Viewer Setup");
            window.minSize = new Vector2(400, 750);
        }

        void OnGUI()
        {
            scrollPosition = EditorGUILayout.BeginScrollView(scrollPosition);

            // Title
            GUIStyle titleStyle = new GUIStyle(EditorStyles.boldLabel);
            titleStyle.fontSize = 16;
            titleStyle.alignment = TextAnchor.MiddleCenter;
            EditorGUILayout.LabelField("BIM Viewer Setup", titleStyle);
            EditorGUILayout.Space(10);

            // Instructions
            EditorGUILayout.HelpBox(
                "This tool sets up your BIM model for VR viewing with semantic data from Neo4j.\n\n" +
                "Steps:\n" +
                "1. Apply Materials — Assigns IFC colors from MTL file\n" +
                "2. Build Hierarchy — Creates IFC spatial structure\n" +
                "3. Map Elements   — Links meshes to hierarchy\n" +
                "4. Setup Neo4j    — Configure and test database connection\n\n" +
                "IMPORTANT: Apply Materials BEFORE Build Hierarchy!",
                MessageType.Info);

            EditorGUILayout.Space(10);

            // ═══════════════════════════════════════════
            // STEP 1: APPLY MATERIALS
            // ═══════════════════════════════════════════
            DrawSectionHeader("Step 1: Apply Materials");

            EditorGUILayout.HelpBox(
                "Apply materials BEFORE building hierarchy.\n" +
                "After Map Elements runs, mesh names change and lookup breaks.",
                MessageType.Warning);

            EditorGUILayout.Space(5);

            EditorGUILayout.LabelField("OBJ File:");
            EditorGUILayout.BeginHorizontal();
            objPath = EditorGUILayout.TextField(objPath);
            if (GUILayout.Button("Browse", GUILayout.Width(60)))
            {
                string path = EditorUtility.OpenFilePanel("Select OBJ File", "Assets", "obj");
                if (!string.IsNullOrEmpty(path))
                {
                    // Convert to relative path if inside Assets
                    if (path.StartsWith(Application.dataPath))
                        objPath = "Assets" + path.Substring(Application.dataPath.Length);
                    else
                        objPath = path;
                }
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.LabelField("MTL File:");
            EditorGUILayout.BeginHorizontal();
            mtlPath = EditorGUILayout.TextField(mtlPath);
            if (GUILayout.Button("Browse", GUILayout.Width(60)))
            {
                string path = EditorUtility.OpenFilePanel("Select MTL File", "Assets", "mtl");
                if (!string.IsNullOrEmpty(path))
                {
                    if (path.StartsWith(Application.dataPath))
                        mtlPath = "Assets" + path.Substring(Application.dataPath.Length);
                    else
                        mtlPath = path;
                }
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(5);

            // Auto-detect MTL from OBJ path
            if (GUILayout.Button("Auto-detect MTL from OBJ"))
            {
                if (!string.IsNullOrEmpty(objPath))
                {
                    string autoMtl = System.IO.Path.ChangeExtension(objPath, ".mtl");
                    if (System.IO.File.Exists(autoMtl))
                    {
                        mtlPath = autoMtl;
                        Debug.Log($"Auto-detected MTL: {mtlPath}");
                    }
                    else
                    {
                        EditorUtility.DisplayDialog("Not Found",
                            $"MTL file not found at:\n{autoMtl}", "OK");
                    }
                }
            }

            EditorGUILayout.Space(5);

            GUI.backgroundColor = new Color(0.6f, 0.8f, 1f); // Light blue
            if (GUILayout.Button("Apply Materials", GUILayout.Height(30)))
                ApplyMaterials();
            GUI.backgroundColor = Color.white;

            EditorGUILayout.LabelField("Status: " + materialStatus);
            if (materialsAppliedCount > 0)
                EditorGUILayout.LabelField($"Materials Applied: {materialsAppliedCount}");

            EditorGUILayout.Space(15);

            // ═══════════════════════════════════════════
            // STEP 2: BUILD HIERARCHY
            // ═══════════════════════════════════════════
            DrawSectionHeader("Step 2: Build Hierarchy");

            EditorGUILayout.LabelField("Hierarchy JSON File:");
            EditorGUILayout.BeginHorizontal();
            hierarchyJsonPath = EditorGUILayout.TextField(hierarchyJsonPath);
            if (GUILayout.Button("Browse", GUILayout.Width(60)))
            {
                string path = EditorUtility.OpenFilePanel("Select Hierarchy JSON", "Assets", "json");
                if (!string.IsNullOrEmpty(path))
                {
                    if (path.StartsWith(Application.dataPath))
                        hierarchyJsonPath = "Assets" + path.Substring(Application.dataPath.Length);
                    else
                        hierarchyJsonPath = path;
                }
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(5);

            if (GUILayout.Button("Build Hierarchy", GUILayout.Height(30)))
                BuildHierarchy();

            EditorGUILayout.LabelField("Status: " + hierarchyStatus);
            if (hierarchyNodesCount > 0)
                EditorGUILayout.LabelField($"Nodes Created: {hierarchyNodesCount}");

            EditorGUILayout.Space(15);

            // ═══════════════════════════════════════════
            // STEP 3: MAP ELEMENTS
            // ═══════════════════════════════════════════
            DrawSectionHeader("Step 3: Map Elements");

            // mapping.json no longer needed — IfcConvert UUID → GlobalId
            // conversion is handled directly in ElementMapperEditor.cs
            EditorGUILayout.HelpBox(
                "Mesh names (product-{uuid}-body) are converted to IFC GlobalIds\n" +
                "automatically. No mapping.json required.",
                MessageType.Info);

            EditorGUILayout.Space(5);

            EditorGUI.BeginDisabledGroup(hierarchyNodesCount == 0);
            if (GUILayout.Button("Map Elements to Hierarchy", GUILayout.Height(30)))
                MapElements();
            EditorGUI.EndDisabledGroup();

            if (hierarchyNodesCount == 0)
                EditorGUILayout.HelpBox("Build hierarchy first before mapping elements.", MessageType.Warning);

            EditorGUILayout.LabelField("Status: " + mappingStatus);
            if (elementsMappedCount > 0)
                EditorGUILayout.LabelField($"Elements Mapped: {elementsMappedCount}");

            EditorGUILayout.Space(15);

            // ═══════════════════════════════════════════
            // STEP 4: NEO4J CONNECTION
            // ═══════════════════════════════════════════
            DrawSectionHeader("Step 4: Neo4j Connection");

            EditorGUILayout.LabelField("Neo4j URI (HTTP):");
            neo4jUri = EditorGUILayout.TextField(neo4jUri);

            EditorGUILayout.LabelField("Database:");
            neo4jDatabase = EditorGUILayout.TextField(neo4jDatabase);

            EditorGUILayout.LabelField("Username:");
            neo4jUsername = EditorGUILayout.TextField(neo4jUsername);

            EditorGUILayout.LabelField("Password:");
            neo4jPassword = EditorGUILayout.PasswordField(neo4jPassword);

            EditorGUILayout.Space(5);

            if (GUILayout.Button("Setup Neo4j Client", GUILayout.Height(30)))
                SetupNeo4jClient();

            EditorGUILayout.Space(5);

            if (GUILayout.Button("Test Connection", GUILayout.Height(30)))
                TestNeo4jConnection();

            EditorGUILayout.LabelField("Status: " + neo4jStatus);

            EditorGUILayout.Space(15);

            // ═══════════════════════════════════════════
            // UTILITIES
            // ═══════════════════════════════════════════
            DrawSectionHeader("Utilities");

            if (GUILayout.Button("Clear Hierarchy"))
                ClearHierarchy();

            if (GUILayout.Button("Refresh Statistics"))
                RefreshStatistics();

            EditorGUILayout.EndScrollView();
        }

        private void DrawSectionHeader(string title)
        {
            GUIStyle headerStyle = new GUIStyle(EditorStyles.boldLabel);
            headerStyle.fontSize = 12;
            EditorGUILayout.LabelField(title, headerStyle);
            EditorGUILayout.Space(5);
        }

        // ═══════════════════════════════════════════
        // APPLY MATERIALS
        // ═══════════════════════════════════════════

        private void ApplyMaterials()
        {
            try
            {
                // Convert relative paths to absolute if needed
                string absObjPath = objPath;
                string absMtlPath = mtlPath;

                if (objPath.StartsWith("Assets/"))
                    absObjPath = System.IO.Path.Combine(
                        System.IO.Directory.GetParent(Application.dataPath).FullName, objPath);

                if (mtlPath.StartsWith("Assets/"))
                    absMtlPath = System.IO.Path.Combine(
                        System.IO.Directory.GetParent(Application.dataPath).FullName, mtlPath);

                int count = MaterialApplier.ApplyMaterials(absObjPath, absMtlPath);
                materialsAppliedCount = count > 0 ? count : 0;
                materialStatus = count > 0 ? "Applied successfully" : "No materials applied";
            }
            catch (System.Exception ex)
            {
                Debug.LogError($"Material application error: {ex.Message}");
                materialStatus = "Error: " + ex.Message;
            }
            Repaint();
        }

        // ═══════════════════════════════════════════
        // BUILD HIERARCHY
        // ═══════════════════════════════════════════

        private void BuildHierarchy()
        {
            try
            {
                int nodeCount = HierarchyBuilderEditor.BuildHierarchyFromJSON(hierarchyJsonPath);
                hierarchyNodesCount = nodeCount > 0 ? nodeCount : 0;
                hierarchyStatus = nodeCount > 0 ? "Built successfully" : "Build failed";
            }
            catch (System.Exception ex)
            {
                Debug.LogError($"Hierarchy build error: {ex.Message}");
                hierarchyStatus = "Error: " + ex.Message;
            }
            Repaint();
        }

        // ═══════════════════════════════════════════
        // MAP ELEMENTS
        // ═══════════════════════════════════════════

        private void MapElements()
        {
            try
            {
                // Pass empty string for mappingJsonPath — no longer needed.
                // ElementMapperEditor converts product-{uuid}-body → GlobalId directly.
                int mappedCount = ElementMapperEditor.MapElementsFromJSON("", hierarchyJsonPath);
                elementsMappedCount = mappedCount > 0 ? mappedCount : 0;
                mappingStatus = mappedCount > 0 ? "Mapped successfully" : "Mapping failed";
            }
            catch (System.Exception ex)
            {
                Debug.LogError($"Element mapping error: {ex.Message}");
                mappingStatus = "Error: " + ex.Message;
            }
            Repaint();
        }

        // ═══════════════════════════════════════════
        // NEO4J SETUP & TEST
        // ═══════════════════════════════════════════

        private void SetupNeo4jClient()
        {
            Neo4jClient existingClient = GameObject.FindObjectOfType<Neo4jClient>();

            if (existingClient != null)
            {
                existingClient.Neo4jUri = neo4jUri;
                existingClient.Database = neo4jDatabase;
                existingClient.Username = neo4jUsername;
                existingClient.Password = neo4jPassword;

                EditorUtility.SetDirty(existingClient);
                neo4jStatus = "Client updated with new settings";
                Debug.Log("Neo4jClient settings updated.");
            }
            else
            {
                GameObject clientObj = new GameObject("Neo4jClient");
                Neo4jClient client = clientObj.AddComponent<Neo4jClient>();

                client.Neo4jUri = neo4jUri;
                client.Database = neo4jDatabase;
                client.Username = neo4jUsername;
                client.Password = neo4jPassword;

                UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(
                    UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene());

                neo4jStatus = "Neo4jClient created in scene";
                Debug.Log("Neo4jClient GameObject created in scene.");
            }

            Repaint();
        }

        private void TestNeo4jConnection()
        {
            Neo4jClient client = GameObject.FindObjectOfType<Neo4jClient>();

            if (client == null)
            {
                EditorUtility.DisplayDialog("Error",
                    "Neo4jClient not found in scene.\n\nClick 'Setup Neo4j Client' first.", "OK");
                return;
            }

            neo4jStatus = "Testing...";
            Repaint();

            client.TestConnection((success, message) =>
            {
                neo4jStatus = success ? "✓ " + message : "✗ " + message;
                Debug.Log($"Neo4j connection test: {neo4jStatus}");
                Repaint();
            });
        }

        // ═══════════════════════════════════════════
        // UTILITIES
        // ═══════════════════════════════════════════

        private void ClearHierarchy()
        {
            if (EditorUtility.DisplayDialog("Clear Hierarchy",
                "This will delete the IFC_Hierarchy GameObject and all its children. Continue?",
                "Yes", "Cancel"))
            {
                GameObject hierarchy = GameObject.Find("IFC_Hierarchy");
                if (hierarchy != null)
                {
                    DestroyImmediate(hierarchy);
                    hierarchyNodesCount = 0;
                    elementsMappedCount = 0;
                    hierarchyStatus = "Cleared";
                    mappingStatus = "Not mapped";
                    Debug.Log("Hierarchy cleared.");
                }
                Repaint();
            }
        }

        private void RefreshStatistics()
        {
            GameObject hierarchy = GameObject.Find("IFC_Hierarchy");
            if (hierarchy != null)
            {
                GlobalIdComponent[] components = hierarchy.GetComponentsInChildren<GlobalIdComponent>();
                hierarchyNodesCount = components.Length;

                int meshCount = 0;
                foreach (GlobalIdComponent comp in components)
                {
                    if (comp.GetComponent<MeshRenderer>() != null)
                        meshCount++;
                }
                elementsMappedCount = meshCount;
            }
            else
            {
                hierarchyNodesCount = 0;
                elementsMappedCount = 0;
            }

            Neo4jClient client = GameObject.FindObjectOfType<Neo4jClient>();
            if (client != null)
                neo4jStatus = $"Client configured ({client.Neo4jUri})";

            // Count materials in scene
            MeshRenderer[] meshes = Object.FindObjectsOfType<MeshRenderer>();
            int withMaterials = 0;
            foreach (MeshRenderer mr in meshes)
            {
                if (mr.sharedMaterial != null && mr.sharedMaterial.name != "Default-Material")
                    withMaterials++;
            }
            if (withMaterials > 0)
                materialStatus = $"Applied ({withMaterials} meshes)";

            Repaint();
        }
    }
}