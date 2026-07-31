using UnityEngine;
using UnityEditor;
using System.Collections.Generic;
using BIMViewer;

[CustomEditor(typeof(GlobalIdComponent))]
public class GlobalIdComponentEditor : Editor
{
    // ═══════════════════════════════════════════════════════
    // CACHED DATA
    // ═══════════════════════════════════════════════════════

    private static List<string> cachedIfcTypes = new List<string>();
    private static List<NamedElement> cachedStoreys = new List<NamedElement>();
    private static List<NamedElement> cachedSpaces = new List<NamedElement>();
    private static List<string> cachedPsetNames = new List<string>();
    private static List<string> cachedPropertyNames = new List<string>();

    private static bool metadataLoaded = false;
    private static string lastSelectedPset = "";

    // Dropdown indices
    private int selectedTypeIndex = 0;
    private int selectedTypeIndex2 = 0;
    private int selectedTypeIndex3 = 0;
    private int selectedStoreyIndex = 0;
    private int selectedStoreyElementTypeIndex = 0;
    private int selectedSpaceIndex = 0;
    private int selectedSpaceRelationshipIndex = 0;
    private int selectedSpaceElementTypeIndex = 0;
    private int selectedPsetIndex = 0;
    private int selectedPropertyIndex = 0;
    private string propertyValueFilter = "";

    // Add Property UI
    private bool addPropertyExpanded = false;
    private bool createNewPset = false;
    private int selectedExistingPsetIndex = 0;
    private string newPsetName = "Unity_CustomProperties";
    private string newPropertyName = "";
    private string newPropertyValue = "";

    // Relationship options
    private static readonly string[] spaceRelationships = new string[]
    {
        "Bounding", "Contained", "Adjacent", "ConnectedViaDoor",
        "InternalBoundary", "ExternalBoundary", "VirtualBoundary"
    };

    private static readonly string[] spaceRelationshipLabels = new string[]
    {
        "All Bounding Elements", "Contained Elements (Furniture)", "Adjacent Spaces",
        "Connected via Door", "Internal Boundaries Only", "External Boundaries Only", "Virtual Boundaries"
    };

    // Element relationships
    private static List<NamedElement> cachedElementsOfType = new List<NamedElement>();
    private int selectedRelTypeIndex = 0;
    private int selectedRelElementIndex = 0;
    private static string lastRelTypeLoaded = "";

    // Connectivity
    private static List<ConnectivityData> cachedConnections = new List<ConnectivityData>();
    private static List<string> cachedConnDoorIds = new List<string>();
    private static List<string> cachedConnSpaceIds = new List<string>();
    private int selectedConnStoreyIndex = 0;
    private bool connectivityLoaded = false;
    private Vector2 connectivityScrollPos;

    // Annotations
    private string newAnnotationText = "";
    private int selectedAnnotationCategory = 0;
    private string annotationAuthor = "Unity User";
    private Vector2 annotationsScrollPos;

    private static readonly string[] annotationCategories = new string[]
    {
        "Note", "Defect", "Instruction", "Warning", "Question"
    };

    private static readonly HashSet<string> readOnlyKeys = new HashSet<string>
    {
        "GlobalId", "id", "name", "Name", "ObjectType", "Tag", "Description"
    };

    // ═══════════════════════════════════════════════════════
    // MAIN INSPECTOR
    // ═══════════════════════════════════════════════════════

    public override void OnInspectorGUI()
    {
        GlobalIdComponent component = (GlobalIdComponent)target;

        // PART 1: ELEMENT INFO
        DrawBox("ELEMENT INFO", () =>
        {
            DrawInfoRow("GlobalId", component.GlobalId);
            DrawInfoRow("Type", component.ElementType);
            DrawInfoRow("Name", component.ElementName);
            DrawInfoRow("Storey", component.ContainingStorey);
        });

        EditorGUILayout.Space(10);

        // PART 2: NEO4J PROPERTIES
        DrawBox("NEO4J PROPERTIES", () =>
        {
            DrawPropertiesSection(component);
        });

        EditorGUILayout.Space(10);

        // PART 3: QUANTITY SETS
        DrawBox("QUANTITY SETS", () =>
        {
            DrawQuantitiesSection(component);
        });

        EditorGUILayout.Space(10);

        // PART 3.5: DATA MANAGEMENT
        if (component.IsDataLoaded)
        {
            DrawBox("DATA MANAGEMENT", () =>
            {
                DrawDataManagementSection(component);
            });

            EditorGUILayout.Space(10);
        }

        // PART 4: ANNOTATIONS
        DrawBox("ANNOTATIONS", () =>
        {
            DrawAnnotationsSection(component);
        });

        EditorGUILayout.Space(15);

        // PART 5: SEMANTIC QUERIES
        EditorGUILayout.LabelField("SEMANTIC QUERIES", EditorStyles.boldLabel);
        EditorGUILayout.Space(5);

        if (!metadataLoaded)
        {
            EditorGUILayout.HelpBox("Load model metadata to enable queries.", MessageType.Info);

            if (DrawButton("Load Model Metadata", new Color(0.3f, 0.5f, 0.8f)))
            {
                LoadModelMetadata();
            }
        }
        else
        {
            DrawQueryBox_Type();
            EditorGUILayout.Space(8);

            DrawQueryBox_Storey();
            EditorGUILayout.Space(8);

            DrawQueryBox_Space();
            EditorGUILayout.Space(8);

            DrawQueryBox_Relationships();
            EditorGUILayout.Space(8);

            DrawQueryBox_Connectivity();
            EditorGUILayout.Space(8);

            DrawQueryBox_Property();
            EditorGUILayout.Space(8);

            DrawQueryBox_Highlights();

            EditorGUILayout.Space(10);

            if (GUILayout.Button("Refresh Metadata"))
            {
                metadataLoaded = false;
                LoadModelMetadata();
            }
        }

        if (GUI.changed)
        {
            EditorUtility.SetDirty(target);
        }
    }

    // ═══════════════════════════════════════════════════════
    // PROPERTIES SECTION
    // ═══════════════════════════════════════════════════════

    private void DrawPropertiesSection(GlobalIdComponent component)
    {
        if (string.IsNullOrEmpty(component.GlobalId))
        {
            EditorGUILayout.LabelField("No GlobalId assigned.");
            return;
        }

        if (!component.IsDataLoaded)
        {
            EditorGUILayout.LabelField("Status: " + component.LoadStatus);
            EditorGUILayout.Space(5);

            if (DrawButton("Load Properties", new Color(0.3f, 0.5f, 0.8f)))
            {
                LoadPropertiesGrouped(component);
            }
        }
        else
        {
            int totalProps = component.TotalPropertyCount();
            int psetCount = component.PropertySets.Count;
            EditorGUILayout.LabelField($"Loaded: {totalProps} properties in {psetCount + 1} groups", EditorStyles.boldLabel);
            EditorGUILayout.Space(5);

            if (component.ElementAttributes.Properties.Count > 0)
            {
                DrawPsetFoldout(component.ElementAttributes, isElementAttrs: true);
            }

            foreach (var pset in component.PropertySets)
            {
                DrawPsetFoldout(pset, isElementAttrs: false);
            }

            if (!string.IsNullOrEmpty(component.MaterialName))
            {
                EditorGUILayout.Space(5);
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField("Material:", EditorStyles.boldLabel, GUILayout.Width(70));
                EditorGUILayout.LabelField(component.MaterialName);
                EditorGUILayout.EndHorizontal();
            }
        }
    }

    private void DrawPsetFoldout(PsetData pset, bool isElementAttrs)
    {
        int modifiedCount = 0;
        foreach (var prop in pset.Properties)
        {
            if (prop.IsModified) modifiedCount++;
        }

        string headerLabel = isElementAttrs
            ? $"Element Attributes ({pset.Properties.Count})"
            : $"{pset.PsetName} ({pset.Properties.Count})";

        if (modifiedCount > 0)
        {
            headerLabel += $" [*{modifiedCount}]";
        }

        EditorGUILayout.BeginVertical(EditorStyles.helpBox);

        EditorGUILayout.BeginHorizontal();
        pset.IsExpanded = EditorGUILayout.Foldout(pset.IsExpanded, headerLabel, true, EditorStyles.foldoutHeader);
        EditorGUILayout.EndHorizontal();

        if (pset.IsExpanded)
        {
            EditorGUI.indentLevel++;

            foreach (var prop in pset.Properties)
            {
                EditorGUILayout.BeginHorizontal();

                EditorGUILayout.LabelField(prop.Key, GUILayout.Width(180));

                bool isReadOnly = IsReadOnlyProperty(prop.Key);

                if (isReadOnly)
                {
                    EditorGUILayout.SelectableLabel(prop.Value, EditorStyles.textField, GUILayout.Height(18));
                }
                else
                {
                    EditorGUI.BeginChangeCheck();
                    string newValue = EditorGUILayout.TextField(prop.Value);
                    if (EditorGUI.EndChangeCheck() && newValue != prop.Value)
                    {
                        prop.Value = newValue;
                        prop.IsModified = true;
                    }
                }

                EditorGUILayout.EndHorizontal();
            }

            EditorGUI.indentLevel--;
        }

        EditorGUILayout.EndVertical();
    }

    private bool IsReadOnlyProperty(string key)
    {
        return readOnlyKeys.Contains(key);
    }

    private void LoadPropertiesGrouped(GlobalIdComponent component)
    {
        Neo4jClient client = GetClient();
        if (client == null) return;

        component.LoadStatus = "Loading...";
        component.IsDataLoaded = false;
        EditorUtility.SetDirty(component);

        client.GetPropertiesGroupedByPset(component.GlobalId, (success, elementAttrs, psets) =>
        {
            if (success)
            {
                component.ElementAttributes = elementAttrs ?? new PsetData("Element Attributes");
                component.PropertySets = psets ?? new List<PsetData>();
                component.IsDataLoaded = true;
                component.LoadStatus = "Loaded";

                client.GetQuantitySets(component.GlobalId, (qtoSuccess, qtos) =>
                {
                    if (qtoSuccess)
                    {
                        component.QuantitySets = qtos ?? new List<QuantityData>();
                    }

                    client.GetMaterial(component.GlobalId, (matSuccess, material) =>
                    {
                        if (matSuccess)
                        {
                            component.MaterialName = material ?? "";
                        }

                        client.GetAnnotations(component.GlobalId, (annSuccess, annotations) =>
                        {
                            if (annSuccess)
                            {
                                component.Annotations = annotations ?? new List<AnnotationData>();
                            }

                            EditorUtility.SetDirty(component);
                            Repaint();
                        });
                    });
                });
            }
            else
            {
                component.LoadStatus = "Failed to load";
                EditorUtility.SetDirty(component);
                Repaint();
            }
        });
    }

    // ═══════════════════════════════════════════════════════
    // DATA MANAGEMENT
    // ═══════════════════════════════════════════════════════

    private int CountModifiedProperties(GlobalIdComponent component)
    {
        int count = 0;

        if (component.ElementAttributes != null && component.ElementAttributes.Properties != null)
        {
            foreach (var prop in component.ElementAttributes.Properties)
            {
                if (prop.IsModified) count++;
            }
        }

        if (component.PropertySets != null)
        {
            foreach (var pset in component.PropertySets)
            {
                if (pset.Properties == null) continue;
                foreach (var prop in pset.Properties)
                {
                    if (prop.IsModified) count++;
                }
            }
        }

        return count;
    }

    private void SavePropertiesGrouped(GlobalIdComponent component)
    {
        Neo4jClient client = GetClient();
        if (client == null) return;

        int modifiedCount = CountModifiedProperties(component);
        if (modifiedCount == 0)
        {
            EditorUtility.DisplayDialog("Nothing to Save", "No modified properties found.", "OK");
            return;
        }

        EditorUtility.DisplayProgressBar("Write Back to Neo4j", "Updating modified properties...", 0.3f);

        client.WriteBackModifiedProperties(
            component.GlobalId,
            component.ElementAttributes,
            component.PropertySets,
            (success, saved, total) =>
            {
                EditorUtility.ClearProgressBar();

                if (success)
                {
                    component.ResetModifiedFlags();
                }

                EditorUtility.SetDirty(component);
                EditorUtility.DisplayDialog(
                    success ? "Saved" : "Partial Save",
                    $"Updated {saved}/{total} modified properties.",
                    "OK"
                );
                Repaint();
            });
    }

    private void DrawDataManagementSection(GlobalIdComponent component)
    {
        int modifiedCount = CountModifiedProperties(component);

        if (modifiedCount > 0)
        {
            EditorGUILayout.HelpBox($"Pending modified properties: {modifiedCount}", MessageType.Warning);
            EditorGUILayout.Space(3);
        }

        EditorGUILayout.BeginHorizontal();

        EditorGUI.BeginDisabledGroup(modifiedCount == 0);
        if (DrawButton("Write Back to Neo4j", new Color(0.2f, 0.6f, 0.9f), 160))
        {
            SavePropertiesGrouped(component);
        }
        EditorGUI.EndDisabledGroup();

        GUILayout.FlexibleSpace();

        if (DrawButton("Unload", new Color(0.7f, 0.3f, 0.3f), 80))
        {
            component.ClearProperties();
            EditorUtility.SetDirty(component);
        }

        EditorGUILayout.EndHorizontal();
        EditorGUILayout.Space(10);
        DrawAddPropertySection(component);
    }

    private void DrawAddPropertySection(GlobalIdComponent component)
    {
        addPropertyExpanded = EditorGUILayout.Foldout(addPropertyExpanded, "Add New Property", true);
        if (addPropertyExpanded)
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            createNewPset = EditorGUILayout.Toggle("Create New Pset", createNewPset);
            if (createNewPset)
            {
                newPsetName = EditorGUILayout.TextField("New Pset Name", newPsetName);
            }
            else
            {
                List<string> psetOptions = new List<string> { "Select Existing Pset" };
                foreach (var pset in component.PropertySets)
                {
                    psetOptions.Add(pset.PsetName);
                }
                selectedExistingPsetIndex = EditorGUILayout.Popup("Existing Psets", selectedExistingPsetIndex, psetOptions.ToArray());
            }
            newPropertyName = EditorGUILayout.TextField("Property Name", newPropertyName);
            newPropertyValue = EditorGUILayout.TextField("Property Value", newPropertyValue);
            bool canAdd = !string.IsNullOrWhiteSpace(newPropertyName) && !string.IsNullOrWhiteSpace(newPropertyValue);
            EditorGUI.BeginDisabledGroup(!canAdd);
            if (DrawButton("Add Property", new Color(0.3f, 0.7f, 0.3f)))
            {
                if (createNewPset)
                {
                    if (string.IsNullOrWhiteSpace(newPsetName))
                    {
                        EditorUtility.DisplayDialog("Error", "Enter Pset name.", "OK");
                        return;
                    }
                    Neo4jClient client = GetClient();
                    if (client == null) return;
                    client.CreateNewPsetWithProperty(component.GlobalId, newPsetName, newPropertyName, newPropertyValue, (success, msg) =>
                    {
                        if (success) { newPropertyName = ""; newPropertyValue = ""; LoadPropertiesGrouped(component); }
                        EditorUtility.DisplayDialog(success ? "Success" : "Error", msg, "OK");
                    });
                }
                else
                {
                    if (selectedExistingPsetIndex <= 0)
                    {
                        EditorUtility.DisplayDialog("Error", "Select a Pset.", "OK");
                        return;
                    }
                    var targetPset = component.PropertySets[selectedExistingPsetIndex - 1];
                    Neo4jClient client = GetClient();
                    if (client == null) return;
                    client.AddPropertyToExistingPset(component.GlobalId, targetPset.PsetGlobalId, targetPset.PsetName, newPropertyName, newPropertyValue, (success, msg) =>
                    {
                        if (success) { newPropertyName = ""; newPropertyValue = ""; LoadPropertiesGrouped(component); }
                        EditorUtility.DisplayDialog(success ? "Success" : "Error", msg, "OK");
                    });
                }
            }
            EditorGUI.EndDisabledGroup();
            EditorGUILayout.EndVertical();
        }
    }

    private void AddNewPropertyToNeo4j(GlobalIdComponent component)
        {
        Neo4jClient client = GetClient();
        if (client == null) return;
        string targetPsetName = createNewPset ? newPsetName : (selectedExistingPsetIndex > 0 ? component.PropertySets[selectedExistingPsetIndex - 1].PsetName : null);
        if (string.IsNullOrEmpty(targetPsetName))
        {
            EditorUtility.DisplayDialog("Error", "Please select an existing pset or enter a name for the new pset.", "OK");
            return;
        }
        var pset = component.GetOrCreatePset(targetPsetName);
        pset.AddProperty(newPropertyName, newPropertyValue);
        pset.Properties[pset.Properties.Count - 1].IsModified = true;
        SavePropertiesGrouped(component);
    }
    // ═══════════════════════════════════════════════════════
    // QUANTITIES SECTION
    // ═══════════════════════════════════════════════════════

    private void DrawQuantitiesSection(GlobalIdComponent component)
    {
        if (!component.IsDataLoaded)
        {
            EditorGUILayout.LabelField("Load properties first to view quantities.");
            return;
        }

        if (component.QuantitySets.Count == 0)
        {
            EditorGUILayout.LabelField("No quantity sets found for this element.");
            return;
        }

        int totalQty = component.TotalQuantityCount();
        EditorGUILayout.LabelField($"Loaded: {totalQty} quantities in {component.QuantitySets.Count} sets", EditorStyles.boldLabel);
        EditorGUILayout.Space(5);

        foreach (var qto in component.QuantitySets)
        {
            DrawQtoFoldout(qto);
        }
    }

    private void DrawQtoFoldout(QuantityData qto)
    {
        string headerLabel = $"{qto.QtoName} ({qto.Quantities.Count})";

        EditorGUILayout.BeginVertical(EditorStyles.helpBox);

        EditorGUILayout.BeginHorizontal();
        qto.IsExpanded = EditorGUILayout.Foldout(qto.IsExpanded, headerLabel, true, EditorStyles.foldoutHeader);
        EditorGUILayout.EndHorizontal();

        if (qto.IsExpanded)
        {
            EditorGUI.indentLevel++;

            foreach (var qty in qto.Quantities)
            {
                EditorGUILayout.BeginHorizontal();

                EditorGUILayout.LabelField(qty.Name, GUILayout.Width(150));

                string displayValue = string.IsNullOrEmpty(qty.Unit)
                    ? qty.Value
                    : $"{qty.Value} {qty.Unit}";

                EditorGUILayout.SelectableLabel(displayValue, EditorStyles.textField, GUILayout.Height(18));

                GUIStyle typeStyle = new GUIStyle(EditorStyles.miniLabel);
                typeStyle.alignment = TextAnchor.MiddleRight;
                EditorGUILayout.LabelField(qty.QuantityType, typeStyle, GUILayout.Width(50));

                EditorGUILayout.EndHorizontal();
            }

            EditorGUI.indentLevel--;
        }

        EditorGUILayout.EndVertical();
    }

    // ═══════════════════════════════════════════════════════
    // ANNOTATIONS SECTION
    // ═══════════════════════════════════════════════════════

    private void DrawAnnotationsSection(GlobalIdComponent component)
    {
        if (string.IsNullOrEmpty(component.GlobalId))
        {
            EditorGUILayout.LabelField("No GlobalId assigned.");
            return;
        }

        if (!component.IsDataLoaded)
        {
            EditorGUILayout.LabelField("Load properties first to manage annotations.");
            return;
        }

        EditorGUILayout.LabelField($"Annotations: {component.Annotations.Count}", EditorStyles.boldLabel);
        EditorGUILayout.Space(3);

        if (component.Annotations.Count > 0)
        {
            annotationsScrollPos = EditorGUILayout.BeginScrollView(annotationsScrollPos, GUILayout.MaxHeight(150));

            for (int i = 0; i < component.Annotations.Count; i++)
            {
                var ann = component.Annotations[i];
                DrawAnnotationItem(component, ann, i);
            }

            EditorGUILayout.EndScrollView();
        }
        else
        {
            EditorGUILayout.LabelField("No annotations yet.", EditorStyles.miniLabel);
        }

        EditorGUILayout.Space(10);

        EditorGUILayout.LabelField("Add New Annotation", EditorStyles.boldLabel);

        EditorGUILayout.BeginVertical(EditorStyles.helpBox);

        selectedAnnotationCategory = EditorGUILayout.Popup("Category", selectedAnnotationCategory, annotationCategories);
        annotationAuthor = EditorGUILayout.TextField("Author", annotationAuthor);

        EditorGUILayout.LabelField("Comment:");
        newAnnotationText = EditorGUILayout.TextArea(newAnnotationText, GUILayout.MinHeight(40));

        EditorGUILayout.Space(5);

        EditorGUI.BeginDisabledGroup(string.IsNullOrWhiteSpace(newAnnotationText));
        if (DrawButton("Add Annotation", new Color(0.3f, 0.7f, 0.3f)))
        {
            AddAnnotation(component);
        }
        EditorGUI.EndDisabledGroup();

        EditorGUILayout.EndVertical();
    }

    private void DrawAnnotationItem(GlobalIdComponent component, AnnotationData ann, int index)
    {
        Color bgColor = GetCategoryColor(ann.Category);
        GUI.backgroundColor = bgColor;

        EditorGUILayout.BeginVertical(EditorStyles.helpBox);
        GUI.backgroundColor = Color.white;

        EditorGUILayout.BeginHorizontal();

        GUIStyle categoryStyle = new GUIStyle(EditorStyles.boldLabel);
        categoryStyle.normal.textColor = GetCategoryTextColor(ann.Category);
        EditorGUILayout.LabelField($"[{ann.Category}]", categoryStyle, GUILayout.Width(80));

        EditorGUILayout.LabelField($"by {ann.Author}", EditorStyles.miniLabel, GUILayout.Width(100));

        GUILayout.FlexibleSpace();

        string timeDisplay = FormatTimestamp(ann.CreatedAt);
        EditorGUILayout.LabelField(timeDisplay, EditorStyles.miniLabel, GUILayout.Width(120));

        GUI.backgroundColor = new Color(0.9f, 0.4f, 0.4f);
        if (GUILayout.Button("X", GUILayout.Width(20), GUILayout.Height(18)))
        {
            DeleteAnnotation(component, ann, index);
        }
        GUI.backgroundColor = Color.white;

        EditorGUILayout.EndHorizontal();

        EditorGUILayout.LabelField(ann.Text, EditorStyles.wordWrappedLabel);

        EditorGUILayout.EndVertical();
        EditorGUILayout.Space(2);
    }

    private Color GetCategoryColor(string category)
    {
        switch (category)
        {
            case "Defect": return new Color(1f, 0.7f, 0.7f);
            case "Warning": return new Color(1f, 0.9f, 0.6f);
            case "Instruction": return new Color(0.7f, 0.85f, 1f);
            case "Question": return new Color(0.9f, 0.8f, 1f);
            case "Note":
            default: return new Color(0.85f, 0.95f, 0.85f);
        }
    }

    private Color GetCategoryTextColor(string category)
    {
        switch (category)
        {
            case "Defect": return new Color(0.6f, 0.1f, 0.1f);
            case "Warning": return new Color(0.6f, 0.4f, 0f);
            case "Instruction": return new Color(0.1f, 0.3f, 0.6f);
            case "Question": return new Color(0.4f, 0.2f, 0.6f);
            case "Note":
            default: return new Color(0.1f, 0.4f, 0.1f);
        }
    }

    private string FormatTimestamp(string isoTimestamp)
    {
        if (string.IsNullOrEmpty(isoTimestamp)) return "";

        try
        {
            if (System.DateTime.TryParse(isoTimestamp, out System.DateTime dt))
            {
                return dt.ToString("yyyy-MM-dd HH:mm");
            }
        }
        catch { }

        if (isoTimestamp.Length > 16)
            return isoTimestamp.Substring(0, 16);

        return isoTimestamp;
    }

    private void AddAnnotation(GlobalIdComponent component)
    {
        Neo4jClient client = GetClient();
        if (client == null) return;

        string category = annotationCategories[selectedAnnotationCategory];

        client.AddAnnotation(component.GlobalId, newAnnotationText, category, annotationAuthor, (success, msg) =>
        {
            if (success)
            {
                client.GetAnnotations(component.GlobalId, (annSuccess, annotations) =>
                {
                    if (annSuccess)
                    {
                        component.Annotations = annotations ?? new List<AnnotationData>();
                    }

                    newAnnotationText = "";

                    EditorUtility.SetDirty(component);
                    Repaint();
                });

                Debug.Log($"Annotation added: {msg}");
            }
            else
            {
                EditorUtility.DisplayDialog("Error", "Failed to add annotation: " + msg, "OK");
            }
        });
    }

    private void DeleteAnnotation(GlobalIdComponent component, AnnotationData ann, int index)
    {
        if (!EditorUtility.DisplayDialog("Delete Annotation",
            $"Delete this annotation?\n\n\"{ann.Text.Substring(0, Mathf.Min(50, ann.Text.Length))}...\"",
            "Delete", "Cancel"))
        {
            return;
        }

        Neo4jClient client = GetClient();
        if (client == null) return;

        client.DeleteAnnotation(ann.Id, (success, msg) =>
        {
            if (success)
            {
                component.Annotations.RemoveAt(index);
                EditorUtility.SetDirty(component);
                Debug.Log("Annotation deleted");
            }
            else
            {
                EditorUtility.DisplayDialog("Error", "Failed to delete: " + msg, "OK");
            }
            Repaint();
        });
    }

    // ═══════════════════════════════════════════════════════
    // QUERY BY TYPE
    // ═══════════════════════════════════════════════════════

    private void DrawQueryBox_Type()
    {
        DrawBox("Query by Type (Whole Model)", () =>
        {
            if (cachedIfcTypes.Count == 0)
            {
                EditorGUILayout.LabelField("No types found.");
                return;
            }

            selectedTypeIndex = EditorGUILayout.Popup("Element Type 1", selectedTypeIndex, cachedIfcTypes.ToArray());

            EditorGUILayout.Space(3);
            EditorGUILayout.LabelField("AND (optional - combine types):", EditorStyles.miniLabel);

            List<string> optionalTypes = new List<string> { "None" };
            optionalTypes.AddRange(cachedIfcTypes);

            selectedTypeIndex2 = EditorGUILayout.Popup("Element Type 2", selectedTypeIndex2, optionalTypes.ToArray());
            selectedTypeIndex3 = EditorGUILayout.Popup("Element Type 3", selectedTypeIndex3, optionalTypes.ToArray());

            EditorGUILayout.Space(5);

            string desc = cachedIfcTypes[selectedTypeIndex];
            List<string> typesToQuery = new List<string> { cachedIfcTypes[selectedTypeIndex] };

            if (selectedTypeIndex2 > 0)
            {
                desc += $" + {optionalTypes[selectedTypeIndex2]}";
                typesToQuery.Add(optionalTypes[selectedTypeIndex2]);
            }
            if (selectedTypeIndex3 > 0)
            {
                desc += $" + {optionalTypes[selectedTypeIndex3]}";
                typesToQuery.Add(optionalTypes[selectedTypeIndex3]);
            }

            if (DrawButton($"Highlight: {desc}", new Color(1f, 0.7f, 0.2f)))
            {
                QueryByMultipleTypes(typesToQuery);
            }
        });
    }

    // ═══════════════════════════════════════════════════════
    // QUERY BY STOREY
    // ═══════════════════════════════════════════════════════

    private void DrawQueryBox_Storey()
    {
        DrawBox("Query by Storey", () =>
        {
            if (cachedStoreys.Count == 0)
            {
                EditorGUILayout.LabelField("No storeys found.");
                return;
            }

            string[] storeyNames = GetNames(cachedStoreys);
            selectedStoreyIndex = EditorGUILayout.Popup("Storey", selectedStoreyIndex, storeyNames);

            EditorGUILayout.Space(5);
            EditorGUILayout.LabelField("AND (optional filter):", EditorStyles.miniLabel);

            List<string> typeOptions = new List<string> { "All" };
            typeOptions.AddRange(cachedIfcTypes);
            selectedStoreyElementTypeIndex = EditorGUILayout.Popup("Element Type", selectedStoreyElementTypeIndex, typeOptions.ToArray());

            EditorGUILayout.Space(8);

            string desc = storeyNames[selectedStoreyIndex];
            if (selectedStoreyElementTypeIndex > 0)
                desc += $" + {typeOptions[selectedStoreyElementTypeIndex]}";

            if (DrawButton($"Highlight: {desc}", new Color(1f, 0.7f, 0.2f)))
            {
                string elementType = selectedStoreyElementTypeIndex > 0 ? typeOptions[selectedStoreyElementTypeIndex] : null;
                QueryStorey(cachedStoreys[selectedStoreyIndex].GlobalId, elementType, null);
            }
        });
    }

    // ═══════════════════════════════════════════════════════
    // QUERY BY SPACE
    // ═══════════════════════════════════════════════════════

    private void DrawQueryBox_Space()
    {
        DrawBox("Query by Space", () =>
        {
            if (cachedSpaces.Count == 0)
            {
                EditorGUILayout.LabelField("No spaces found.");
                return;
            }

            string[] spaceNames = GetNames(cachedSpaces);
            selectedSpaceIndex = EditorGUILayout.Popup("Space", selectedSpaceIndex, spaceNames);

            EditorGUILayout.Space(5);
            EditorGUILayout.LabelField("Relationship:", EditorStyles.miniLabel);
            selectedSpaceRelationshipIndex = EditorGUILayout.Popup(selectedSpaceRelationshipIndex, spaceRelationshipLabels);

            bool showElementType = selectedSpaceRelationshipIndex <= 1 || selectedSpaceRelationshipIndex >= 4;

            if (showElementType)
            {
                EditorGUILayout.Space(3);
                EditorGUILayout.LabelField("AND (optional):", EditorStyles.miniLabel);

                List<string> typeOptions = new List<string> { "All" };
                typeOptions.AddRange(cachedIfcTypes);
                selectedSpaceElementTypeIndex = EditorGUILayout.Popup("Element Type", selectedSpaceElementTypeIndex, typeOptions.ToArray());
            }

            EditorGUILayout.Space(8);

            if (DrawButton($"Highlight", new Color(1f, 0.7f, 0.2f)))
            {
                string elementType = null;
                if (showElementType && selectedSpaceElementTypeIndex > 0)
                {
                    List<string> typeOptions = new List<string> { "All" };
                    typeOptions.AddRange(cachedIfcTypes);
                    elementType = typeOptions[selectedSpaceElementTypeIndex];
                }

                QuerySpace(
                    cachedSpaces[selectedSpaceIndex].GlobalId,
                    spaceRelationships[selectedSpaceRelationshipIndex],
                    elementType
                );
            }
        });
    }

    // ═══════════════════════════════════════════════════════
    // QUERY BY ELEMENT RELATIONSHIPS
    // ═══════════════════════════════════════════════════════

    private void DrawQueryBox_Relationships()
    {
        DrawBox("Query by Element Relationships", () =>
        {
            if (cachedIfcTypes.Count == 0)
            {
                EditorGUILayout.HelpBox("Load Model Metadata first.", MessageType.Info);
                return;
            }

            int newTypeIndex = EditorGUILayout.Popup("Element Type", selectedRelTypeIndex, cachedIfcTypes.ToArray());

            if (newTypeIndex != selectedRelTypeIndex || cachedElementsOfType.Count == 0)
            {
                selectedRelTypeIndex = newTypeIndex;
                selectedRelElementIndex = 0;
                LoadElementsOfType(cachedIfcTypes[selectedRelTypeIndex]);
            }

            string selectedGlobalId = null;
            string selectedType = null;

            if (cachedElementsOfType.Count > 0)
            {
                string[] elementNames = GetNames(cachedElementsOfType);
                selectedRelElementIndex = EditorGUILayout.Popup("Element", selectedRelElementIndex, elementNames);

                selectedGlobalId = cachedElementsOfType[selectedRelElementIndex].GlobalId;
                selectedType = cachedIfcTypes[selectedRelTypeIndex];
            }
            else
            {
                EditorGUILayout.LabelField("Element", "Loading...");
            }

            if (!string.IsNullOrEmpty(selectedGlobalId))
            {
                EditorGUILayout.Space(8);
                DrawRelationshipButtons(selectedGlobalId, selectedType ?? "");
            }
        });
    }

    private void LoadElementsOfType(string ifcType)
    {
        if (ifcType == lastRelTypeLoaded && cachedElementsOfType.Count > 0) return;
        lastRelTypeLoaded = ifcType;

        Neo4jClient client = GetClient();
        if (client == null) return;

        client.GetElementsOfType(ifcType, (success, elements) =>
        {
            if (success && elements != null)
            {
                cachedElementsOfType = elements;
                selectedRelElementIndex = 0;
                Debug.Log($"Loaded {elements.Count} {ifcType} elements");
            }
            Repaint();
        });
    }

    private void DrawRelationshipButtons(string globalId, string elementType)
    {
        if (elementType.Contains("Wall") || elementType.Contains("Slab") || elementType.Contains("Roof"))
        {
            EditorGUILayout.LabelField("This element can have:", EditorStyles.miniLabel);

            if (DrawButton("Show Openings (Voids)", new Color(0.6f, 0.8f, 1f)))
                QueryVoids(globalId);

            if (DrawButton("Show Doors/Windows (Fills)", new Color(0.6f, 0.8f, 1f)))
                QueryDoorsWindows(globalId);
        }

        if (elementType.Contains("Wall"))
        {
            EditorGUILayout.Space(3);
            if (DrawButton("Show Connected Walls", new Color(0.6f, 0.8f, 1f)))
                QueryConnectedElements(globalId);
        }

        if (elementType.Contains("Door") || elementType.Contains("Window"))
        {
            EditorGUILayout.LabelField("This element is hosted by:", EditorStyles.miniLabel);
            if (DrawButton("Show Host Element (Wall)", new Color(0.6f, 0.8f, 1f)))
                QueryHostElement(globalId);
        }

        if (elementType.Contains("Opening"))
        {
            EditorGUILayout.LabelField("This opening contains:", EditorStyles.miniLabel);
            if (DrawButton("Show Filling Element", new Color(0.6f, 0.8f, 1f)))
                QueryFills(globalId);
        }

        EditorGUILayout.Space(5);
        EditorGUILayout.LabelField("General queries:", EditorStyles.miniLabel);

        if (DrawButton("Show All Related Elements", new Color(0.5f, 0.7f, 0.9f)))
            QueryAllRelated(globalId);
    }

    // ═══════════════════════════════════════════════════════
    // CONNECTIVITY GRAPH
    // ═══════════════════════════════════════════════════════

    private void DrawQueryBox_Connectivity()
    {
        DrawBox("Connectivity Graph", () =>
        {
            if (cachedStoreys.Count == 0)
            {
                EditorGUILayout.HelpBox("Load Model Metadata first.", MessageType.Info);
                return;
            }

            string[] storeyNames = GetNames(cachedStoreys);
            selectedConnStoreyIndex = EditorGUILayout.Popup("Storey", selectedConnStoreyIndex, storeyNames);

            EditorGUILayout.Space(5);

            if (DrawButton("Generate Horizontal Connectivity", new Color(0.4f, 0.8f, 0.4f)))
                GenerateConnectivity(cachedStoreys[selectedConnStoreyIndex].GlobalId);

            if (connectivityLoaded)
            {
                EditorGUILayout.Space(5);
                EditorGUILayout.LabelField($"Connections: {cachedConnections.Count}", EditorStyles.boldLabel);
                EditorGUILayout.LabelField($"Spaces: {cachedConnSpaceIds.Count} | Doors: {cachedConnDoorIds.Count}", EditorStyles.miniLabel);

                if (cachedConnections.Count > 0)
                {
                    EditorGUILayout.Space(3);
                    EditorGUILayout.LabelField("Space ↔ Door ↔ Space:", EditorStyles.miniLabel);

                    connectivityScrollPos = EditorGUILayout.BeginScrollView(connectivityScrollPos, GUILayout.MaxHeight(120));
                    foreach (var conn in cachedConnections)
                    {
                        EditorGUILayout.LabelField($"  {conn.Space1Name} ↔ {conn.DoorName} ↔ {conn.Space2Name}", EditorStyles.miniLabel);
                    }
                    EditorGUILayout.EndScrollView();
                }

                EditorGUILayout.Space(5);

                EditorGUILayout.BeginHorizontal();

                if (DrawButton("Highlight Doors", new Color(1f, 0.7f, 0.2f), 0))
                    HighlightConnectivityDoors();

                if (DrawButton("Highlight Spaces", new Color(1f, 0.7f, 0.2f), 0))
                    HighlightConnectivitySpaces();

                EditorGUILayout.EndHorizontal();

                if (DrawButton("Highlight All (Doors + Spaces)", new Color(1f, 0.8f, 0.3f)))
                    HighlightAllConnectivity();
            }
        });
    }

    private void GenerateConnectivity(string storeyGlobalId)
    {
        Neo4jClient client = GetClient();
        if (client == null) return;

        connectivityLoaded = false;
        cachedConnections.Clear();
        cachedConnDoorIds.Clear();
        cachedConnSpaceIds.Clear();

        client.QueryHorizontalConnectivity(storeyGlobalId, (success, connections) =>
        {
            if (success && connections != null)
                cachedConnections = connections;

            client.QueryConnectivityElements(storeyGlobalId, (success2, doorIds, spaceIds) =>
            {
                if (success2)
                {
                    cachedConnDoorIds = doorIds ?? new List<string>();
                    cachedConnSpaceIds = spaceIds ?? new List<string>();
                }

                connectivityLoaded = true;

                if (cachedConnections.Count == 0)
                {
                    EditorUtility.DisplayDialog("Connectivity Result",
                        "No connections found for this storey.\n\n" +
                        "Possible reasons:\n" +
                        "- No IfcSpace elements in model\n" +
                        "- No IfcRelSpaceBoundary exported\n" +
                        "- No doors connecting spaces", "OK");
                }

                Repaint();
            });
        });
    }

    private void HighlightConnectivityDoors()
    {
        if (cachedConnDoorIds.Count == 0)
        {
            EditorUtility.DisplayDialog("No Doors", "No doors found in connectivity.", "OK");
            return;
        }

        int count = ElementHighlighter.HighlightElements(cachedConnDoorIds);
        EditorUtility.DisplayDialog("Highlighted", $"Highlighted {count} doors.", "OK");
    }

    private void HighlightConnectivitySpaces()
    {
        if (cachedConnSpaceIds.Count == 0)
        {
            EditorUtility.DisplayDialog("No Spaces", "No spaces found in connectivity.", "OK");
            return;
        }

        int count = ElementHighlighter.HighlightElements(cachedConnSpaceIds);
        EditorUtility.DisplayDialog("Highlighted", $"Highlighted {count} spaces.", "OK");
    }

    private void HighlightAllConnectivity()
    {
        if (cachedConnDoorIds.Count == 0 && cachedConnSpaceIds.Count == 0)
        {
            EditorUtility.DisplayDialog("No Elements", "No elements found in connectivity.", "OK");
            return;
        }

        var groups = new Dictionary<string, List<string>>();
        groups["Doors"] = cachedConnDoorIds;
        groups["Spaces"] = cachedConnSpaceIds;

        var transparentGroups = new Dictionary<string, bool>();
        transparentGroups["Doors"] = false;
        transparentGroups["Spaces"] = true;

        var counts = ElementHighlighter.HighlightGroups(groups, transparentGroups);

        string message = $"Doors: {counts["Doors"]} ({ElementHighlighter.GetColorName(0)}) - Solid\n";
        message += $"Spaces: {counts["Spaces"]} ({ElementHighlighter.GetColorName(1)}) - Transparent";

        EditorUtility.DisplayDialog("Highlighted", message, "OK");
    }

    // ═══════════════════════════════════════════════════════
    // QUERY BY PROPERTY
    // ═══════════════════════════════════════════════════════

    private void DrawQueryBox_Property()
    {
        DrawBox("Query by Property Value", () =>
        {
            if (cachedPsetNames.Count == 0)
            {
                EditorGUILayout.LabelField("No property sets found.");
                return;
            }

            int newPsetIndex = EditorGUILayout.Popup("1. Property Set", selectedPsetIndex, cachedPsetNames.ToArray());
            if (newPsetIndex != selectedPsetIndex)
            {
                selectedPsetIndex = newPsetIndex;
                LoadPropertiesForPset(cachedPsetNames[selectedPsetIndex]);
            }

            if (cachedPropertyNames.Count > 0)
                selectedPropertyIndex = EditorGUILayout.Popup("2. Property", selectedPropertyIndex, cachedPropertyNames.ToArray());
            else
                EditorGUILayout.LabelField("2. Property", "Loading...");

            propertyValueFilter = EditorGUILayout.TextField("3. Value", propertyValueFilter);

            EditorGUILayout.Space(5);

            EditorGUI.BeginDisabledGroup(cachedPropertyNames.Count == 0 || string.IsNullOrEmpty(propertyValueFilter));
            if (DrawButton("Find Matching Elements", new Color(1f, 0.7f, 0.2f)))
            {
                QueryByProperty(
                    cachedPsetNames[selectedPsetIndex],
                    cachedPropertyNames[selectedPropertyIndex],
                    propertyValueFilter
                );
            }
            EditorGUI.EndDisabledGroup();
        });
    }

    // ═══════════════════════════════════════════════════════
    // HIGHLIGHT CONTROLS
    // ═══════════════════════════════════════════════════════

    private void DrawQueryBox_Highlights()
    {
        DrawBox("Highlight Controls", () =>
        {
            int count = ElementHighlighter.HighlightCount();

            if (count > 0)
            {
                EditorGUILayout.LabelField($"Highlighted: {count} elements", EditorStyles.boldLabel);

                EditorGUILayout.Space(5);

                bool newXRay = EditorGUILayout.Toggle("Fade Non-Highlighted", ElementHighlighter.XRayModeEnabled);
                if (newXRay != ElementHighlighter.XRayModeEnabled)
                    ElementHighlighter.SetXRayMode(newXRay);

                if (ElementHighlighter.XRayModeEnabled)
                {
                    float newAlpha = EditorGUILayout.Slider("Fade Strength", ElementHighlighter.FadeAlpha, 0.05f, 0.5f);
                    if (newAlpha != ElementHighlighter.FadeAlpha)
                        ElementHighlighter.SetFadeAlpha(newAlpha);
                }

                EditorGUILayout.Space(5);

                EditorGUILayout.BeginHorizontal();

                if (GUILayout.Button("Select in Hierarchy"))
                    ElementHighlighter.SelectHighlightedObjects();

                if (GUILayout.Button("Focus Camera"))
                    ElementHighlighter.FocusOnHighlighted();

                EditorGUILayout.EndHorizontal();

                EditorGUILayout.Space(5);

                if (DrawButton("Clear Highlights", new Color(0.9f, 0.3f, 0.3f)))
                    ElementHighlighter.ClearHighlights();
            }
            else
            {
                EditorGUILayout.LabelField("No elements highlighted.");
            }
        });
    }

    // ═══════════════════════════════════════════════════════
    // QUERY EXECUTION METHODS
    // ═══════════════════════════════════════════════════════

    private void QueryByMultipleTypes(List<string> types)
    {
        Neo4jClient client = GetClient();
        if (client == null) return;

        Dictionary<string, List<string>> groupResults = new Dictionary<string, List<string>>();
        int completedQueries = 0;

        foreach (string type in types)
        {
            groupResults[type] = new List<string>();

            client.QueryByType(type, (success, ids) =>
            {
                if (success && ids != null)
                    groupResults[type] = ids;

                completedQueries++;

                if (completedQueries == types.Count)
                {
                    var highlightCounts = ElementHighlighter.HighlightGroups(groupResults);

                    string message = "Highlighted elements:\n\n";
                    foreach (var kv in highlightCounts)
                    {
                        string colorName = ElementHighlighter.GetColorName(new List<string>(groupResults.Keys).IndexOf(kv.Key));
                        message += $"• {kv.Key}: {kv.Value} ({colorName})\n";
                    }

                    EditorUtility.DisplayDialog("Query Result", message, "OK");
                    Repaint();
                }
            });
        }
    }

    private void QueryStorey(string storeyGlobalId, string elementType, string spaceId)
    {
        Neo4jClient client = GetClient();
        if (client == null) return;

        client.QueryElementsInStorey(storeyGlobalId, elementType, spaceId, (success, ids) =>
        {
            if (success)
            {
                ShowQueryResult("Storey Query", ids);
            }
            Repaint();
        });
    }

    private void QuerySpace(string spaceGlobalId, string relationship, string elementType)
    {
        Neo4jClient client = GetClient();
        if (client == null) return;

        client.QueryElementsInSpace(spaceGlobalId, relationship, elementType, (success, ids) =>
        {
            if (success)
            {
                ShowQueryResult("Space Query", ids);
            }
            Repaint();
        });
    }

    private void QueryByProperty(string psetName, string propertyName, string value)
    {
        Neo4jClient client = GetClient();
        if (client == null) return;

        client.QueryByPropertyValue(psetName, propertyName, value, (success, ids) =>
        {
            if (success)
            {
                ShowQueryResult($"Property Query: [{psetName}] {propertyName} = {value}", ids);
            }
            Repaint();
        });
    }

    private void QueryVoids(string globalId)
    {
        Neo4jClient client = GetClient();
        if (client == null) return;

        client.QueryVoids(globalId, (success, ids) =>
        {
            if (success)
            {
                ShowQueryResult("Voids / Openings", ids);
            }
            Repaint();
        });
    }

    private void QueryDoorsWindows(string globalId)
    {
        Neo4jClient client = GetClient();
        if (client == null) return;

        client.QueryDoorsWindowsInElement(globalId, (success, ids) =>
        {
            if (success)
            {
                ShowQueryResult("Doors / Windows", ids);
            }
            Repaint();
        });
    }

    private void QueryHostElement(string globalId)
    {
        Neo4jClient client = GetClient();
        if (client == null) return;

        client.QueryHostElement(globalId, (success, ids) =>
        {
            if (success)
            {
                ShowQueryResult("Host Element", ids);
            }
            Repaint();
        });
    }

    private void QueryFills(string globalId)
    {
        Neo4jClient client = GetClient();
        if (client == null) return;

        client.QueryFills(globalId, (success, ids) =>
        {
            if (success)
            {
                ShowQueryResult("Filling Element", ids);
            }
            Repaint();
        });
    }

    private void QueryConnectedElements(string globalId)
    {
        Neo4jClient client = GetClient();
        if (client == null) return;

        client.QueryConnectedPathElements(globalId, (success, ids) =>
        {
            if (success)
            {
                ShowQueryResult("Connected Path Elements", ids);
            }
            Repaint();
        });
    }

    private void QueryAllRelated(string globalId)
    {
        Neo4jClient client = GetClient();
        if (client == null) return;

        List<string> allResults = new List<string>();
        int completed = 0;

        System.Action checkComplete = () =>
        {
            completed++;
            if (completed == 4)
            {
                HashSet<string> uniqueIds = new HashSet<string>(allResults);
                uniqueIds.Remove(globalId);

                ShowQueryResult("All Related Elements", new List<string>(uniqueIds));
                Repaint();
            }
        };

        client.QueryVoids(globalId, (success, ids) =>
        {
            if (success && ids != null) allResults.AddRange(ids);
            checkComplete();
        });

        client.QueryDoorsWindowsInElement(globalId, (success, ids) =>
        {
            if (success && ids != null) allResults.AddRange(ids);
            checkComplete();
        });

        client.QueryHostElement(globalId, (success, ids) =>
        {
            if (success && ids != null) allResults.AddRange(ids);
            checkComplete();
        });

        client.QueryConnectedPathElements(globalId, (success, ids) =>
        {
            if (success && ids != null) allResults.AddRange(ids);
            checkComplete();
        });
    }

    private void ShowQueryResult(string queryName, List<string> ids)
    {
        int count = ids?.Count ?? 0;

        if (count == 0)
        {
            EditorUtility.DisplayDialog("Query Result", $"{queryName}\n\nNo elements found.", "OK");
            ElementHighlighter.ClearHighlights();
            return;
        }

        int highlighted = ElementHighlighter.HighlightElements(ids);

        EditorUtility.DisplayDialog("Query Result",
            $"{queryName}\n\n" +
            $"Found: {count} elements\n" +
            $"Successfully highlighted: {highlighted}", "OK");
    }

    // ═══════════════════════════════════════════════════════
    // METADATA LOADING
    // ═══════════════════════════════════════════════════════

    private void LoadModelMetadata()
    {
        Neo4jClient client = GetClient();
        if (client == null) return;

        client.GetAllIfcTypes((success, types) =>
        {
            if (success)
            {
                cachedIfcTypes = types;
                Debug.Log($"Loaded {types.Count} IFC types");
            }
            Repaint();
        });

        client.GetAllStoreys((success, storeys) =>
        {
            if (success)
            {
                cachedStoreys = storeys;
                Debug.Log($"Loaded {storeys.Count} storeys");
            }
            Repaint();
        });

        client.GetAllSpaces((success, spaces) =>
        {
            if (success)
            {
                cachedSpaces = spaces;
                Debug.Log($"Loaded {spaces.Count} spaces");
            }
            Repaint();
        });

        client.GetAllPsetNames((success, psetNames) =>
        {
            if (success)
            {
                cachedPsetNames = psetNames;
                metadataLoaded = true;
                Debug.Log($"Loaded {psetNames.Count} property sets");
            }
            Repaint();
        });
    }

    private void LoadPropertiesForPset(string psetName)
    {
        if (psetName == lastSelectedPset) return;
        lastSelectedPset = psetName;

        Neo4jClient client = GetClient();
        if (client == null) return;

        client.GetPropertiesInPset(psetName, (success, propNames) =>
        {
            if (success)
            {
                cachedPropertyNames = propNames;
                selectedPropertyIndex = 0;
                Debug.Log($"Loaded {propNames.Count} properties for {psetName}");
            }
            Repaint();
        });
    }

    // ═══════════════════════════════════════════════════════
    // HELPERS
    // ═══════════════════════════════════════════════════════

    private string[] GetNames(List<NamedElement> elements)
    {
        string[] names = new string[elements.Count];
        for (int i = 0; i < elements.Count; i++)
        {
            string name = !string.IsNullOrEmpty(elements[i].Name)
                ? elements[i].Name
                : elements[i].GlobalId;
            names[i] = name;
        }
        return names;
    }

    private Neo4jClient GetClient()
    {
        Neo4jClient client = Neo4jClient.Instance;

        if (client == null)
            client = FindObjectOfType<Neo4jClient>();

        if (client == null)
        {
            EditorGUILayout.HelpBox(
                "Neo4jClient not found in scene.\n\n" +
                "Open Window > BIM Tools > Setup Window and click 'Setup Neo4j Client'.",
                MessageType.Error);
        }

        return client;
    }

    private void DrawBox(string title, System.Action content)
    {
        EditorGUILayout.BeginVertical(EditorStyles.helpBox);
        EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
        EditorGUILayout.Space(3);
        content?.Invoke();
        EditorGUILayout.EndVertical();
    }

    private void DrawInfoRow(string label, string value)
    {
        EditorGUILayout.BeginHorizontal();
        EditorGUILayout.LabelField(label, GUILayout.Width(70));
        EditorGUILayout.SelectableLabel(value ?? "", EditorStyles.textField, GUILayout.Height(18));
        EditorGUILayout.EndHorizontal();
    }

    private bool DrawButton(string text, Color bgColor, float width = 0)
    {
        Color oldColor = GUI.backgroundColor;
        GUI.backgroundColor = bgColor;

        bool clicked;
        if (width > 0)
            clicked = GUILayout.Button(text, GUILayout.Width(width), GUILayout.Height(24));
        else
            clicked = GUILayout.Button(text, GUILayout.Height(24));

        GUI.backgroundColor = oldColor;
        return clicked;
    }
}