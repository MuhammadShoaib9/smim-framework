using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;
using Newtonsoft.Json.Linq;

namespace BIMViewer
{
    /// <summary>
    /// Neo4j HTTP REST API Client for Unity.
    /// Supports single element queries, multi-element queries, and AND logic filtering.
    /// </summary>
    public class Neo4jClient : MonoBehaviour
    {
        // ═══════════════════════════════════════════════════════
        // SINGLETON
        // ═══════════════════════════════════════════════════════

        public static Neo4jClient Instance { get; private set; }

        void Awake()
        {
            if (Instance == null)
            {
                Instance = this;
                DontDestroyOnLoad(gameObject);
            }
            else
            {
                Destroy(gameObject);
            }
        }

        // ═══════════════════════════════════════════════════════
        // SETTINGS
        // ═══════════════════════════════════════════════════════

        [Header("Neo4j Connection")]
        public string Neo4jUri = "http://localhost:7474";
        public string Database = "neo4j";
        public string Username = "neo4j";
        public string Password = "";

        private string TransactionUrl => $"{Neo4jUri}/db/{Database}/tx/commit";

        private string AuthHeader
        {
            get
            {
                string credentials = $"{Username}:{Password}";
                return "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(credentials));
            }
        }

        // ═══════════════════════════════════════════════════════
        // CONNECTION TEST
        // ═══════════════════════════════════════════════════════

        public void TestConnection(Action<bool, string> callback)
        {
            string query = "RETURN 'connected' AS status";
            StartCoroutine(ExecuteQuery(query, null, (success, data) =>
            {
                callback(success, success ? "Connected!" : "Failed: " + data);
            }));
        }

        // ═══════════════════════════════════════════════════════
        // SINGLE ELEMENT QUERIES
        // ═══════════════════════════════════════════════════════

        public void GetElementProperties(string globalId, Action<bool, List<PropertyData>> callback)
        {
            string query = @"
                MATCH (n {GlobalId: $globalId})
                RETURN properties(n) AS props";

            var parameters = new Dictionary<string, object> { { "globalId", globalId } };

            StartCoroutine(ExecuteQuery(query, parameters, (success, data) =>
            {
                if (!success) { callback(false, null); return; }

                List<PropertyData> properties = new List<PropertyData>();
                try
                {
                    JObject response = JObject.Parse(data);
                    JArray results = response["results"] as JArray;
                    if (results?.Count > 0)
                    {
                        JArray rows = results[0]["data"] as JArray;
                        if (rows?.Count > 0)
                        {
                            JObject props = rows[0]["row"][0] as JObject;
                            if (props != null)
                            {
                                foreach (var prop in props)
                                {
                                    if (prop.Key == "id") continue;
                                    properties.Add(new PropertyData { Key = prop.Key, Value = prop.Value?.ToString() ?? "null" });
                                }
                            }
                        }
                    }
                    callback(true, properties);
                }
                catch (Exception ex)
                {
                    Debug.LogError($"Error parsing properties: {ex.Message}");
                    callback(false, null);
                }
            }));
        }

        public void GetPsetProperties(string globalId, Action<bool, List<PropertyData>> callback)
        {
            string query = @"
                MATCH (n {GlobalId: $globalId})
                -[:IsDefinedBy]->(rel:IfcRelDefinesByProperties)
                -[:RelatingPropertyDefinition]->(pset:IfcPropertySet)
                -[:HasProperties]->(prop)
                -[:NominalValue]->(val)
                RETURN pset.Name AS psetName, prop.Name AS propName, val.wrappedValue AS propValue";

            var parameters = new Dictionary<string, object> { { "globalId", globalId } };

            StartCoroutine(ExecuteQuery(query, parameters, (success, data) =>
            {
                if (!success) { callback(false, null); return; }

                List<PropertyData> properties = new List<PropertyData>();
                try
                {
                    JObject response = JObject.Parse(data);
                    JArray results = response["results"] as JArray;
                    if (results?.Count > 0)
                    {
                        JArray rows = results[0]["data"] as JArray;
                        if (rows != null)
                        {
                            foreach (JToken row in rows)
                            {
                                JArray rowData = row["row"] as JArray;
                                if (rowData?.Count >= 3)
                                {
                                    properties.Add(new PropertyData
                                    {
                                        Key = $"[{rowData[0]}] {rowData[1]}",
                                        Value = rowData[2]?.ToString() ?? ""
                                    });
                                }
                            }
                        }
                    }
                    callback(true, properties);
                }
                catch (Exception ex)
                {
                    Debug.LogError($"Error parsing Pset properties: {ex.Message}");
                    callback(false, null);
                }
            }));
        }

        public void GetMaterial(string globalId, Action<bool, string> callback)
        {
            string query = @"
                MATCH (n {GlobalId: $globalId})
                -[:HasAssociations]->(rel:IfcRelAssociatesMaterial)
                -[:RelatingMaterial]->(mat)
                RETURN mat.Name AS materialName";

            var parameters = new Dictionary<string, object> { { "globalId", globalId } };

            StartCoroutine(ExecuteQuery(query, parameters, (success, data) =>
            {
                if (!success) { callback(false, null); return; }

                try
                {
                    JObject response = JObject.Parse(data);
                    JArray results = response["results"] as JArray;
                    if (results?.Count > 0)
                    {
                        JArray rows = results[0]["data"] as JArray;
                        if (rows?.Count > 0)
                        {
                            callback(true, rows[0]["row"][0]?.ToString() ?? "Unknown");
                            return;
                        }
                    }
                    callback(true, "No material");
                }
                catch (Exception ex)
                {
                    Debug.LogError($"Error parsing material: {ex.Message}");
                    callback(false, null);
                }
            }));
        }

        public void GetAllElementData(string globalId, Action<bool, List<PropertyData>, string> callback)
        {
            List<PropertyData> allProperties = new List<PropertyData>();

            GetElementProperties(globalId, (s1, nodeProps) =>
            {
                if (s1 && nodeProps != null) allProperties.AddRange(nodeProps);

                GetPsetProperties(globalId, (s2, psetProps) =>
                {
                    if (s2 && psetProps != null) allProperties.AddRange(psetProps);

                    GetMaterial(globalId, (s3, material) =>
                    {
                        callback(s1 || s2, allProperties, material ?? "Unknown");
                    });
                });
            });
        }

        // ═══════════════════════════════════════════════════════
        // GROUPED PROPERTY QUERIES
        // ═══════════════════════════════════════════════════════

        public void GetPropertiesGroupedByPset(string globalId, Action<bool, PsetData, List<PsetData>> callback)
        {
            string query1 = @"
                MATCH (n {GlobalId: $globalId})
                RETURN properties(n) AS props";

            string query2 = @"
                MATCH (n {GlobalId: $globalId})
                -[:IsDefinedBy]->(:IfcRelDefinesByProperties)
                -[:RelatingPropertyDefinition]->(pset:IfcPropertySet)
                -[:HasProperties]->(prop)
                -[:NominalValue]->(val)
                RETURN pset.Name AS psetName, 
                       pset.GlobalId AS psetGlobalId,
                       prop.Name AS propName, 
                       val.wrappedValue AS propValue
                ORDER BY psetName, propName";

            var parameters = new Dictionary<string, object> { { "globalId", globalId } };

            PsetData elementAttrs = new PsetData("Element Attributes");
            List<PsetData> psets = new List<PsetData>();

            StartCoroutine(ExecuteQuery(query1, parameters, (success1, data1) =>
            {
                if (success1)
                {
                    try
                    {
                        JObject response = JObject.Parse(data1);
                        JArray results = response["results"] as JArray;
                        if (results?.Count > 0)
                        {
                            JArray rows = results[0]["data"] as JArray;
                            if (rows?.Count > 0)
                            {
                                JObject props = rows[0]["row"][0] as JObject;
                                if (props != null)
                                {
                                    foreach (var prop in props)
                                    {
                                        if (prop.Key == "id" || prop.Key == "GlobalId") continue;
                                        elementAttrs.AddProperty(prop.Key, prop.Value?.ToString() ?? "");
                                    }
                                }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Debug.LogError($"Error parsing element attributes: {ex.Message}");
                    }
                }

                StartCoroutine(ExecuteQuery(query2, parameters, (success2, data2) =>
                {
                    if (success2)
                    {
                        try
                        {
                            JObject response = JObject.Parse(data2);
                            JArray results = response["results"] as JArray;
                            if (results?.Count > 0)
                            {
                                JArray rows = results[0]["data"] as JArray;
                                if (rows != null)
                                {
                                    string currentPset = "";
                                    PsetData currentPsetData = null;

                                    foreach (JToken row in rows)
                                    {
                                        JArray rowData = row["row"] as JArray;
                                        if (rowData?.Count >= 4)
                                        {
                                            string psetName = rowData[0]?.ToString() ?? "Unknown";
                                            string psetGlobalId = rowData[1]?.ToString() ?? "";
                                            string propName = rowData[2]?.ToString() ?? "";
                                            string propValue = rowData[3]?.ToString() ?? "";

                                            if (psetName != currentPset)
                                            {
                                                currentPset = psetName;
                                                currentPsetData = new PsetData(psetName, psetGlobalId);
                                                psets.Add(currentPsetData);
                                            }

                                            currentPsetData?.AddProperty(propName, propValue);
                                        }
                                    }
                                }
                            }

                            Debug.Log($"GetPropertiesGroupedByPset: {elementAttrs.Properties.Count} element attrs, {psets.Count} Psets");
                            callback(true, elementAttrs, psets);
                        }
                        catch (Exception ex)
                        {
                            Debug.LogError($"Error parsing Pset properties: {ex.Message}");
                            callback(false, null, null);
                        }
                    }
                    else
                    {
                        callback(false, null, null);
                    }
                }));
            }));
        }

        // ═══════════════════════════════════════════════════════
        // QUANTITY SET QUERIES
        // ═══════════════════════════════════════════════════════

        public void GetQuantitySets(string globalId, Action<bool, List<QuantityData>> callback)
        {
            string query = @"
                MATCH (n {GlobalId: $globalId})
                -[:IsDefinedBy]->(:IfcRelDefinesByProperties)
                -[:RelatingPropertyDefinition]->(qto:IfcElementQuantity)
                -[:Quantities]->(qty)
                RETURN qto.Name AS qtoName,
                       qto.GlobalId AS qtoGlobalId,
                       qty.Name AS qtyName,
                       labels(qty) AS qtyLabels,
                       qty.LengthValue AS lengthVal,
                       qty.AreaValue AS areaVal,
                       qty.VolumeValue AS volumeVal,
                       qty.CountValue AS countVal,
                       qty.WeightValue AS weightVal
                ORDER BY qtoName, qtyName";

            var parameters = new Dictionary<string, object> { { "globalId", globalId } };

            StartCoroutine(ExecuteQuery(query, parameters, (success, data) =>
            {
                if (!success) { callback(false, null); return; }

                List<QuantityData> qtoList = new List<QuantityData>();

                try
                {
                    JObject response = JObject.Parse(data);
                    JArray results = response["results"] as JArray;

                    if (results?.Count > 0)
                    {
                        JArray rows = results[0]["data"] as JArray;
                        if (rows != null)
                        {
                            string currentQto = "";
                            QuantityData currentQtoData = null;

                            foreach (JToken row in rows)
                            {
                                JArray rowData = row["row"] as JArray;
                                if (rowData?.Count >= 9)
                                {
                                    string qtoName = rowData[0]?.ToString() ?? "Unknown";
                                    string qtoGlobalId = rowData[1]?.ToString() ?? "";
                                    string qtyName = rowData[2]?.ToString() ?? "";
                                    JArray labels = rowData[3] as JArray;

                                    // Determine quantity type and value
                                    string qtyType = "";
                                    string qtyValue = "";
                                    string unit = "";

                                    if (labels != null)
                                    {
                                        foreach (var label in labels)
                                        {
                                            string lbl = label.ToString();
                                            if (lbl.Contains("QuantityLength"))
                                            {
                                                qtyType = "Length";
                                                qtyValue = rowData[4]?.ToString() ?? "";
                                                unit = "m";
                                                break;
                                            }
                                            else if (lbl.Contains("QuantityArea"))
                                            {
                                                qtyType = "Area";
                                                qtyValue = rowData[5]?.ToString() ?? "";
                                                unit = "m²";
                                                break;
                                            }
                                            else if (lbl.Contains("QuantityVolume"))
                                            {
                                                qtyType = "Volume";
                                                qtyValue = rowData[6]?.ToString() ?? "";
                                                unit = "m³";
                                                break;
                                            }
                                            else if (lbl.Contains("QuantityCount"))
                                            {
                                                qtyType = "Count";
                                                qtyValue = rowData[7]?.ToString() ?? "";
                                                unit = "";
                                                break;
                                            }
                                            else if (lbl.Contains("QuantityWeight"))
                                            {
                                                qtyType = "Weight";
                                                qtyValue = rowData[8]?.ToString() ?? "";
                                                unit = "kg";
                                                break;
                                            }
                                        }
                                    }

                                    if (qtoName != currentQto)
                                    {
                                        currentQto = qtoName;
                                        currentQtoData = new QuantityData(qtoName, qtoGlobalId);
                                        qtoList.Add(currentQtoData);
                                    }

                                    currentQtoData?.AddQuantity(qtyName, qtyValue, unit, qtyType);
                                }
                            }
                        }
                    }

                    Debug.Log($"GetQuantitySets: {qtoList.Count} Qto sets found");
                    callback(true, qtoList);
                }
                catch (Exception ex)
                {
                    Debug.LogError($"Error parsing Quantity Sets: {ex.Message}");
                    callback(false, null);
                }
            }));
        }

        // ═══════════════════════════════════════════════════════
        // ANNOTATION QUERIES
        // ═══════════════════════════════════════════════════════

        public void GetAnnotations(string globalId, Action<bool, List<AnnotationData>> callback)
        {
            string query = @"
                MATCH (element {GlobalId: $globalId})-[:HAS_ANNOTATION]->(ann:UnityAnnotation)
                RETURN ann.Id AS id,
                       ann.Text AS text,
                       ann.Category AS category,
                       ann.Author AS author,
                       ann.CreatedAt AS createdAt,
                       ann.Source AS source
                ORDER BY ann.CreatedAt DESC";

            var parameters = new Dictionary<string, object> { { "globalId", globalId } };

            StartCoroutine(ExecuteQuery(query, parameters, (success, data) =>
            {
                if (!success) { callback(false, null); return; }

                List<AnnotationData> annotations = new List<AnnotationData>();

                try
                {
                    JObject response = JObject.Parse(data);
                    JArray results = response["results"] as JArray;

                    if (results?.Count > 0)
                    {
                        JArray rows = results[0]["data"] as JArray;
                        if (rows != null)
                        {
                            foreach (JToken row in rows)
                            {
                                JArray rowData = row["row"] as JArray;
                                if (rowData?.Count >= 6)
                                {
                                    annotations.Add(new AnnotationData
                                    {
                                        Id = rowData[0]?.ToString() ?? "",
                                        Text = rowData[1]?.ToString() ?? "",
                                        Category = rowData[2]?.ToString() ?? "Note",
                                        Author = rowData[3]?.ToString() ?? "",
                                        CreatedAt = rowData[4]?.ToString() ?? "",
                                        Source = rowData[5]?.ToString() ?? "Unity"
                                    });
                                }
                            }
                        }
                    }

                    Debug.Log($"GetAnnotations: {annotations.Count} annotations found");
                    callback(true, annotations);
                }
                catch (Exception ex)
                {
                    Debug.LogError($"Error parsing annotations: {ex.Message}");
                    callback(false, null);
                }
            }));
        }

        public void AddAnnotation(string globalId, string text, string category, string author, Action<bool, string> callback)
        {
            string annId = GenerateIfcGlobalId();
            string query = @"
                MATCH (element {GlobalId: $globalId})
                CREATE (ann:UnityAnnotation {
                    Id: $annId,
                    Text: $text,
                    Category: $category,
                    Author: $author,
                    CreatedAt: datetime(),
                    Source: 'Unity_VR'
                })
                SET ann.CreatedBy = 'Unity_VR'
                CREATE (element)-[:HAS_ANNOTATION]->(ann)
                RETURN ann.Id AS id";

            var parameters = new Dictionary<string, object>
            {
                { "globalId", globalId },
                { "text", text },
                { "category", category },
                { "author", author },
                { "annId", annId }
            };

            StartCoroutine(ExecuteQuery(query, parameters, (success, data) =>
            {
                if (success)
                {
                    try
                    {
                        JObject response = JObject.Parse(data);
                        JArray results = response["results"] as JArray;
                        if (results?.Count > 0)
                        {
                            JArray rows = results[0]["data"] as JArray;
                            if (rows?.Count > 0)
                            {
                                string newId = rows[0]["row"][0]?.ToString() ?? "";
                                callback(true, $"Annotation added: {newId}");
                                return;
                            }
                        }
                        callback(true, "Annotation added");
                    }
                    catch
                    {
                        callback(true, "Annotation added");
                    }
                }
                else
                {
                    callback(false, "Failed to add annotation");
                }
            }));
        }

        public void DeleteAnnotation(string annotationId, Action<bool, string> callback)
        {
            string query = @"
                MATCH (ann:UnityAnnotation {Id: $annotationId})
                DETACH DELETE ann
                RETURN count(*) AS deleted";

            var parameters = new Dictionary<string, object> { { "annotationId", annotationId } };

            StartCoroutine(ExecuteQuery(query, parameters, (success, data) =>
            {
                callback(success, success ? "Annotation deleted" : "Failed to delete");
            }));
        }

        // ═══════════════════════════════════════════════════════
        // METADATA QUERIES (for dropdowns)
        // ═══════════════════════════════════════════════════════

        public void GetAllIfcTypes(Action<bool, List<string>> callback)
        {
            string query = @"
                MATCH (n)
                WHERE any(label IN labels(n) WHERE label STARTS WITH 'Ifc')
                  AND n.GlobalId IS NOT NULL
                WITH labels(n) AS lbls
                UNWIND lbls AS lbl
                WITH lbl WHERE lbl STARTS WITH 'Ifc'
                RETURN DISTINCT lbl AS ifcType
                ORDER BY lbl";

            StartCoroutine(ExecuteQuery(query, null, (success, data) =>
            {
                if (!success) { callback(false, null); return; }
                callback(true, ParseStringList(data));
            }));
        }

        public void GetAllStoreys(Action<bool, List<NamedElement>> callback)
        {
            string query = @"
                MATCH (n:IfcBuildingStorey)
                WHERE n.GlobalId IS NOT NULL
                RETURN n.GlobalId AS globalId, n.Name AS name
                ORDER BY n.Name";

            StartCoroutine(ExecuteQuery(query, null, (success, data) =>
            {
                if (!success) { callback(false, null); return; }
                callback(true, ParseNamedElements(data));
            }));
        }

        public void GetAllSpaces(Action<bool, List<NamedElement>> callback)
        {
            string query = @"
                MATCH (n:IfcSpace)
                WHERE n.GlobalId IS NOT NULL
                RETURN n.GlobalId AS globalId, n.Name AS name
                ORDER BY n.Name";

            StartCoroutine(ExecuteQuery(query, null, (success, data) =>
            {
                if (!success) { callback(false, null); return; }
                callback(true, ParseNamedElements(data));
            }));
        }

        public void GetSpacesInStorey(string storeyGlobalId, Action<bool, List<NamedElement>> callback)
        {
            string query = @"
                MATCH (storey {GlobalId: $storeyGlobalId})
                <-[:RelatingStructure]-(rel:IfcRelContainedInSpatialStructure)
                -[:RelatedElements]->(space:IfcSpace)
                WHERE space.GlobalId IS NOT NULL
                RETURN space.GlobalId AS globalId, space.Name AS name
                ORDER BY space.Name";

            var parameters = new Dictionary<string, object> { { "storeyGlobalId", storeyGlobalId } };

            StartCoroutine(ExecuteQuery(query, parameters, (success, data) =>
            {
                if (!success) { callback(false, null); return; }
                callback(true, ParseNamedElements(data));
            }));
        }

        public void GetAllPsetNames(Action<bool, List<string>> callback)
        {
            string query = @"
                MATCH (pset:IfcPropertySet)
                WHERE pset.Name IS NOT NULL
                RETURN DISTINCT pset.Name AS psetName
                ORDER BY psetName";

            StartCoroutine(ExecuteQuery(query, null, (success, data) =>
            {
                if (!success) { callback(false, null); return; }
                callback(true, ParseStringList(data));
            }));
        }

        public void GetPropertiesInPset(string psetName, Action<bool, List<string>> callback)
        {
            string query = @"
                MATCH (pset:IfcPropertySet {Name: $psetName})
                -[:HasProperties]->(prop)
                WHERE prop.Name IS NOT NULL
                RETURN DISTINCT prop.Name AS propName
                ORDER BY propName";

            var parameters = new Dictionary<string, object> { { "psetName", psetName } };

            StartCoroutine(ExecuteQuery(query, parameters, (success, data) =>
            {
                if (!success) { callback(false, null); return; }
                callback(true, ParseStringList(data));
            }));
        }

        public void GetElementsOfType(string ifcType, Action<bool, List<NamedElement>> callback)
        {
            string query = $@"
                MATCH (n:{ifcType})
                WHERE n.GlobalId IS NOT NULL
                RETURN n.GlobalId AS globalId, COALESCE(n.Name, 'Unnamed') AS name
                ORDER BY name";

            StartCoroutine(ExecuteQuery(query, null, (success, data) =>
            {
                if (!success) { callback(false, null); return; }
                callback(true, ParseNamedElements(data));
            }));
        }

        // ═══════════════════════════════════════════════════════
        // STOREY QUERIES (with AND logic)
        // ═══════════════════════════════════════════════════════

        public void QueryElementsInStorey(
            string storeyGlobalId,
            string elementType,
            string spaceGlobalId,
            Action<bool, List<string>> callback)
        {
            string query;
            var parameters = new Dictionary<string, object> { { "storeyGlobalId", storeyGlobalId } };

            bool filterByType = !string.IsNullOrEmpty(elementType) && elementType != "All";
            bool filterBySpace = !string.IsNullOrEmpty(spaceGlobalId) && spaceGlobalId != "All";

            if (filterBySpace)
            {
                parameters["spaceGlobalId"] = spaceGlobalId;

                if (filterByType)
                {
                    parameters["elementType"] = elementType;
                    query = $@"
                        MATCH (space {{GlobalId: $spaceGlobalId}})
                        <-[:RelatingSpace]-(boundary:IfcRelSpaceBoundary)
                        -[:RelatedBuildingElement]->(element:{elementType})
                        WHERE element.GlobalId IS NOT NULL
                        RETURN DISTINCT element.GlobalId AS globalId";
                }
                else
                {
                    query = @"
                        MATCH (space {GlobalId: $spaceGlobalId})
                        <-[:RelatingSpace]-(boundary:IfcRelSpaceBoundary)
                        -[:RelatedBuildingElement]->(element)
                        WHERE element.GlobalId IS NOT NULL
                        RETURN DISTINCT element.GlobalId AS globalId";
                }
            }
            else
            {
                if (filterByType)
                {
                    parameters["elementType"] = elementType;
                    query = $@"
                        MATCH (storey {{GlobalId: $storeyGlobalId}})
                        <-[:RelatingStructure]-(rel:IfcRelContainedInSpatialStructure)
                        -[:RelatedElements]->(element:{elementType})
                        WHERE element.GlobalId IS NOT NULL
                        RETURN DISTINCT element.GlobalId AS globalId";
                }
                else
                {
                    query = @"
                        MATCH (storey {GlobalId: $storeyGlobalId})
                        <-[:RelatingStructure]-(rel:IfcRelContainedInSpatialStructure)
                        -[:RelatedElements]->(element)
                        WHERE element.GlobalId IS NOT NULL
                        RETURN DISTINCT element.GlobalId AS globalId";
                }
            }

            StartCoroutine(ExecuteQuery(query, parameters, (success, data) =>
            {
                if (!success) { callback(false, null); return; }
                List<string> ids = ParseGlobalIdList(data);
                Debug.Log($"QueryElementsInStorey: {ids.Count} elements found");
                callback(true, ids);
            }));
        }

        // ═══════════════════════════════════════════════════════
        // SPACE QUERIES (with AND logic)
        // ═══════════════════════════════════════════════════════

        public void QueryElementsInSpace(
            string spaceGlobalId,
            string relationshipType,
            string elementType,
            Action<bool, List<string>> callback)
        {
            var parameters = new Dictionary<string, object> { { "spaceGlobalId", spaceGlobalId } };
            bool filterByType = !string.IsNullOrEmpty(elementType) && elementType != "All";

            string query = "";

            switch (relationshipType)
            {
                case "Bounding":
                    query = filterByType
                        ? $@"MATCH (space {{GlobalId: $spaceGlobalId}})
                            <-[:RelatingSpace]-(b:IfcRelSpaceBoundary)
                            -[:RelatedBuildingElement]->(e:{elementType})
                            WHERE e.GlobalId IS NOT NULL
                            RETURN DISTINCT e.GlobalId AS globalId"
                        : @"MATCH (space {GlobalId: $spaceGlobalId})
                            <-[:RelatingSpace]-(b:IfcRelSpaceBoundary)
                            -[:RelatedBuildingElement]->(e)
                            WHERE e.GlobalId IS NOT NULL
                            RETURN DISTINCT e.GlobalId AS globalId";
                    break;

                case "Contained":
                    query = filterByType
                        ? $@"MATCH (space {{GlobalId: $spaceGlobalId}})
                            <-[:RelatingStructure]-(rel:IfcRelContainedInSpatialStructure)
                            -[:RelatedElements]->(e:{elementType})
                            WHERE e.GlobalId IS NOT NULL
                            RETURN DISTINCT e.GlobalId AS globalId"
                        : @"MATCH (space {GlobalId: $spaceGlobalId})
                            <-[:RelatingStructure]-(rel:IfcRelContainedInSpatialStructure)
                            -[:RelatedElements]->(e)
                            WHERE e.GlobalId IS NOT NULL
                            RETURN DISTINCT e.GlobalId AS globalId";
                    break;

                case "Adjacent":
                    query = @"
                        MATCH (space1 {GlobalId: $spaceGlobalId})
                        <-[:RelatingSpace]-(b1:IfcRelSpaceBoundary)
                        -[:RelatedBuildingElement]->(element)
                        <-[:RelatedBuildingElement]-(b2:IfcRelSpaceBoundary)
                        -[:RelatingSpace]->(space2:IfcSpace)
                        WHERE space2.GlobalId <> $spaceGlobalId
                          AND space2.GlobalId IS NOT NULL
                        RETURN DISTINCT space2.GlobalId AS globalId";
                    break;

                case "ConnectedViaDoor":
                    query = @"
                        MATCH (space1 {GlobalId: $spaceGlobalId})
                        <-[:RelatingSpace]-(b1:IfcRelSpaceBoundary)
                        -[:RelatedBuildingElement]->(door:IfcDoor)
                        <-[:RelatedBuildingElement]-(b2:IfcRelSpaceBoundary)
                        -[:RelatingSpace]->(space2:IfcSpace)
                        WHERE space2.GlobalId <> $spaceGlobalId
                          AND space2.GlobalId IS NOT NULL
                        RETURN DISTINCT space2.GlobalId AS globalId";
                    break;

                case "InternalBoundary":
                    query = filterByType
                        ? $@"MATCH (space {{GlobalId: $spaceGlobalId}})
                            <-[:RelatingSpace]-(b:IfcRelSpaceBoundary)
                            -[:RelatedBuildingElement]->(e:{elementType})
                            WHERE b.InternalOrExternalBoundary = 'INTERNAL'
                              AND e.GlobalId IS NOT NULL
                            RETURN DISTINCT e.GlobalId AS globalId"
                        : @"MATCH (space {GlobalId: $spaceGlobalId})
                            <-[:RelatingSpace]-(b:IfcRelSpaceBoundary)
                            -[:RelatedBuildingElement]->(e)
                            WHERE b.InternalOrExternalBoundary = 'INTERNAL'
                              AND e.GlobalId IS NOT NULL
                            RETURN DISTINCT e.GlobalId AS globalId";
                    break;

                case "ExternalBoundary":
                    query = filterByType
                        ? $@"MATCH (space {{GlobalId: $spaceGlobalId}})
                            <-[:RelatingSpace]-(b:IfcRelSpaceBoundary)
                            -[:RelatedBuildingElement]->(e:{elementType})
                            WHERE b.InternalOrExternalBoundary = 'EXTERNAL'
                              AND e.GlobalId IS NOT NULL
                            RETURN DISTINCT e.GlobalId AS globalId"
                        : @"MATCH (space {GlobalId: $spaceGlobalId})
                            <-[:RelatingSpace]-(b:IfcRelSpaceBoundary)
                            -[:RelatedBuildingElement]->(e)
                            WHERE b.InternalOrExternalBoundary = 'EXTERNAL'
                              AND e.GlobalId IS NOT NULL
                            RETURN DISTINCT e.GlobalId AS globalId";
                    break;

                case "VirtualBoundary":
                    query = @"
                        MATCH (space {GlobalId: $spaceGlobalId})
                        <-[:RelatingSpace]-(b:IfcRelSpaceBoundary)
                        WHERE b.PhysicalOrVirtualBoundary = 'VIRTUAL'
                        RETURN DISTINCT b.GlobalId AS globalId";
                    break;

                default:
                    callback(false, null);
                    return;
            }

            StartCoroutine(ExecuteQuery(query, parameters, (success, data) =>
            {
                if (!success) { callback(false, null); return; }
                List<string> ids = ParseGlobalIdList(data);
                Debug.Log($"QueryElementsInSpace ({relationshipType}): {ids.Count} found");
                callback(true, ids);
            }));
        }

        // ═══════════════════════════════════════════════════════
        // SIMPLE QUERIES (backward compatibility)
        // ═══════════════════════════════════════════════════════

        public void QueryByType(string ifcType, Action<bool, List<string>> callback)
        {
            string query = $@"
                MATCH (n:{ifcType})
                WHERE n.GlobalId IS NOT NULL
                RETURN n.GlobalId AS globalId";

            StartCoroutine(ExecuteQuery(query, null, (success, data) =>
            {
                if (!success) { callback(false, null); return; }
                callback(true, ParseGlobalIdList(data));
            }));
        }

        public void QueryByPropertyValue(string psetName, string propName, string propValue, Action<bool, List<string>> callback)
        {
            string query = @"
                MATCH (element)
                -[:IsDefinedBy]->(rel:IfcRelDefinesByProperties)
                -[:RelatingPropertyDefinition]->(pset:IfcPropertySet {Name: $psetName})
                -[:HasProperties]->(prop {Name: $propName})
                -[:NominalValue]->(val {wrappedValue: $propValue})
                WHERE element.GlobalId IS NOT NULL
                RETURN DISTINCT element.GlobalId AS globalId";

            var parameters = new Dictionary<string, object>
            {
                { "psetName", psetName },
                { "propName", propName },
                { "propValue", propValue }
            };

            StartCoroutine(ExecuteQuery(query, parameters, (success, data) =>
            {
                if (!success) { callback(false, null); return; }
                callback(true, ParseGlobalIdList(data));
            }));
        }

        // ═══════════════════════════════════════════════════════
        // ELEMENT RELATIONSHIP QUERIES
        // ═══════════════════════════════════════════════════════

        public void QueryVoids(string globalId, Action<bool, List<string>> callback)
        {
            string query = @"
                MATCH (element {GlobalId: $globalId})
                <-[:RelatingBuildingElement]-(rel:IfcRelVoidsElement)
                -[:RelatedOpeningElement]->(opening)
                WHERE opening.GlobalId IS NOT NULL
                RETURN DISTINCT opening.GlobalId AS globalId";

            var parameters = new Dictionary<string, object> { { "globalId", globalId } };

            StartCoroutine(ExecuteQuery(query, parameters, (success, data) =>
            {
                if (!success) { callback(false, null); return; }
                List<string> ids = ParseGlobalIdList(data);
                Debug.Log($"QueryVoids({globalId}): {ids.Count} openings found");
                callback(true, ids);
            }));
        }

        public void QueryFills(string globalId, Action<bool, List<string>> callback)
        {
            string query = @"
                MATCH (opening {GlobalId: $globalId})
                <-[:RelatingOpeningElement]-(rel:IfcRelFillsElement)
                -[:RelatedBuildingElement]->(filling)
                WHERE filling.GlobalId IS NOT NULL
                RETURN DISTINCT filling.GlobalId AS globalId";

            var parameters = new Dictionary<string, object> { { "globalId", globalId } };

            StartCoroutine(ExecuteQuery(query, parameters, (success, data) =>
            {
                if (!success) { callback(false, null); return; }
                List<string> ids = ParseGlobalIdList(data);
                Debug.Log($"QueryFills({globalId}): {ids.Count} fills found");
                callback(true, ids);
            }));
        }

        public void QueryDoorsWindowsInElement(string globalId, Action<bool, List<string>> callback)
        {
            string query = @"
                MATCH (element {GlobalId: $globalId})
                <-[:RelatingBuildingElement]-(:IfcRelVoidsElement)
                -[:RelatedOpeningElement]->(opening)
                <-[:RelatingOpeningElement]-(:IfcRelFillsElement)
                -[:RelatedBuildingElement]->(filling)
                WHERE filling.GlobalId IS NOT NULL
                RETURN DISTINCT filling.GlobalId AS globalId";

            var parameters = new Dictionary<string, object> { { "globalId", globalId } };

            StartCoroutine(ExecuteQuery(query, parameters, (success, data) =>
            {
                if (!success) { callback(false, null); return; }
                List<string> ids = ParseGlobalIdList(data);
                Debug.Log($"QueryDoorsWindowsInElement({globalId}): {ids.Count} found");
                callback(true, ids);
            }));
        }

        public void QueryHostElement(string globalId, Action<bool, List<string>> callback)
        {
            string query = @"
                MATCH (filling {GlobalId: $globalId})
                <-[:RelatedBuildingElement]-(:IfcRelFillsElement)
                -[:RelatingOpeningElement]->(opening)
                <-[:RelatedOpeningElement]-(:IfcRelVoidsElement)
                -[:RelatingBuildingElement]->(host)
                WHERE host.GlobalId IS NOT NULL
                RETURN DISTINCT host.GlobalId AS globalId";

            var parameters = new Dictionary<string, object> { { "globalId", globalId } };

            StartCoroutine(ExecuteQuery(query, parameters, (success, data) =>
            {
                if (!success) { callback(false, null); return; }
                List<string> ids = ParseGlobalIdList(data);
                Debug.Log($"QueryHostElement({globalId}): {ids.Count} hosts found");
                callback(true, ids);
            }));
        }

        public void QueryConnectedPathElements(string globalId, Action<bool, List<string>> callback)
        {
            string query = @"
                MATCH (element {GlobalId: $globalId})
                <-[:RelatingElement|RelatedElement]-(rel:IfcRelConnectsPathElements)
                -[:RelatingElement|RelatedElement]->(connected)
                WHERE connected.GlobalId IS NOT NULL
                  AND connected.GlobalId <> $globalId
                RETURN DISTINCT connected.GlobalId AS globalId";

            var parameters = new Dictionary<string, object> { { "globalId", globalId } };

            StartCoroutine(ExecuteQuery(query, parameters, (success, data) =>
            {
                if (!success) { callback(false, null); return; }
                List<string> ids = ParseGlobalIdList(data);
                Debug.Log($"QueryConnectedPathElements({globalId}): {ids.Count} connected");
                callback(true, ids);
            }));
        }

        // ═══════════════════════════════════════════════════════
        // CONNECTIVITY GRAPH QUERIES
        // ═══════════════════════════════════════════════════════

        public void QueryHorizontalConnectivity(string storeyGlobalId, Action<bool, List<ConnectivityData>> callback)
        {
            string query = @"
                MATCH (storey:IfcBuildingStorey {GlobalId: $storeyGlobalId})
                OPTIONAL MATCH (storey)<-[:RelatingObject]-(:IfcRelAggregates)<-[:Decomposes]-(s1:IfcSpace)
                OPTIONAL MATCH (storey)<-[:RelatingStructure]-(:IfcRelContainedInSpatialStructure)-[:RelatedElements]->(s2:IfcSpace)
                WITH collect(DISTINCT s1) + collect(DISTINCT s2) AS spaces
                MATCH (sp1:IfcSpace)--(b1:IfcRelSpaceBoundary)--(door)--(b2:IfcRelSpaceBoundary)--(sp2:IfcSpace)
                WHERE sp1 IN spaces AND sp2 IN spaces
                  AND any(label IN labels(door) WHERE label IN ['IfcDoor', 'IfcVirtualElement'])
                  AND sp1.GlobalId < sp2.GlobalId
                RETURN sp1.GlobalId AS space1Id, sp1.Name AS space1Name,
                       door.GlobalId AS doorId, door.Name AS doorName,
                       sp2.GlobalId AS space2Id, sp2.Name AS space2Name,
                       labels(door) AS doorType";

            var parameters = new Dictionary<string, object> { { "storeyGlobalId", storeyGlobalId } };

            StartCoroutine(ExecuteQuery(query, parameters, (success, data) =>
            {
                if (!success) { callback(false, null); return; }

                List<ConnectivityData> connections = new List<ConnectivityData>();
                try
                {
                    JObject response = JObject.Parse(data);
                    JArray results = response["results"] as JArray;

                    if (results?.Count > 0)
                    {
                        JArray rows = results[0]["data"] as JArray;
                        if (rows != null)
                        {
                            foreach (JToken row in rows)
                            {
                                JArray rowData = row["row"] as JArray;
                                if (rowData?.Count >= 7)
                                {
                                    connections.Add(new ConnectivityData
                                    {
                                        Space1GlobalId = rowData[0]?.ToString() ?? "",
                                        Space1Name = rowData[1]?.ToString() ?? "Unnamed",
                                        DoorGlobalId = rowData[2]?.ToString() ?? "",
                                        DoorName = rowData[3]?.ToString() ?? "Unnamed",
                                        Space2GlobalId = rowData[4]?.ToString() ?? "",
                                        Space2Name = rowData[5]?.ToString() ?? "Unnamed",
                                        DoorType = rowData[6]?.ToString() ?? ""
                                    });
                                }
                            }
                        }
                    }
                    Debug.Log($"QueryHorizontalConnectivity: {connections.Count} connections found");
                    callback(true, connections);
                }
                catch (Exception ex)
                {
                    Debug.LogError($"Error parsing connectivity: {ex.Message}");
                    callback(false, null);
                }
            }));
        }

        public void QueryConnectivityElements(string storeyGlobalId, Action<bool, List<string>, List<string>> callback)
        {
            string query = @"
                MATCH (storey:IfcBuildingStorey {GlobalId: $storeyGlobalId})
                OPTIONAL MATCH (storey)<-[:RelatingObject]-(:IfcRelAggregates)<-[:Decomposes]-(s1:IfcSpace)
                OPTIONAL MATCH (storey)<-[:RelatingStructure]-(:IfcRelContainedInSpatialStructure)-[:RelatedElements]->(s2:IfcSpace)
                WITH collect(DISTINCT s1) + collect(DISTINCT s2) AS spaces
                MATCH (sp1:IfcSpace)--(b1:IfcRelSpaceBoundary)--(door)--(b2:IfcRelSpaceBoundary)--(sp2:IfcSpace)
                WHERE sp1 IN spaces AND sp2 IN spaces
                  AND any(label IN labels(door) WHERE label IN ['IfcDoor', 'IfcVirtualElement'])
                  AND sp1.GlobalId < sp2.GlobalId
                WITH collect(DISTINCT door.GlobalId) AS doorIds,
                     collect(DISTINCT sp1.GlobalId) + collect(DISTINCT sp2.GlobalId) AS spaceIds
                RETURN doorIds, spaceIds";

            var parameters = new Dictionary<string, object> { { "storeyGlobalId", storeyGlobalId } };

            StartCoroutine(ExecuteQuery(query, parameters, (success, data) =>
            {
                if (!success) { callback(false, null, null); return; }

                List<string> doorIds = new List<string>();
                List<string> spaceIds = new List<string>();

                try
                {
                    JObject response = JObject.Parse(data);
                    JArray results = response["results"] as JArray;

                    if (results?.Count > 0)
                    {
                        JArray rows = results[0]["data"] as JArray;
                        if (rows?.Count > 0)
                        {
                            JArray rowData = rows[0]["row"] as JArray;
                            if (rowData?.Count >= 2)
                            {
                                JArray doors = rowData[0] as JArray;
                                JArray spaces = rowData[1] as JArray;

                                if (doors != null)
                                    foreach (var d in doors)
                                        if (d != null) doorIds.Add(d.ToString());

                                if (spaces != null)
                                    foreach (var s in spaces)
                                        if (s != null) spaceIds.Add(s.ToString());
                            }
                        }
                    }

                    spaceIds = new List<string>(new HashSet<string>(spaceIds));

                    Debug.Log($"QueryConnectivityElements: {doorIds.Count} doors, {spaceIds.Count} spaces");
                    callback(true, doorIds, spaceIds);
                }
                catch (Exception ex)
                {
                    Debug.LogError($"Error parsing connectivity elements: {ex.Message}");
                    callback(false, null, null);
                }
            }));
        }

        // ═══════════════════════════════════════════════════════
        // WRITE-BACK
        // ═══════════════════════════════════════════════════════

        private static readonly HashSet<string> ReadOnlyProperties = new HashSet<string>
        {
            "GlobalId", "id", "name"
        };

        public void SavePropertiesToNeo4j(string globalId, List<PropertyData> properties, Action<bool, string> callback)
        {
            int total = properties.Count;
            int completed = 0;
            int successCount = 0;
            int skippedCount = 0;

            if (total == 0) { callback(true, "No properties to save."); return; }

            foreach (var prop in properties)
            {
                if (ReadOnlyProperties.Contains(prop.Key))
                {
                    skippedCount++;
                    completed++;
                    if (completed == total)
                        callback(true, $"Saved {successCount}, skipped {skippedCount}");
                    continue;
                }

                if (prop.Key.StartsWith("["))
                {
                    ParsePsetKey(prop.Key, out string psetName, out string propName);
                    UpdatePsetProperty(globalId, psetName, propName, prop.Value, (s, m) =>
                    {
                        if (s) successCount++;
                        completed++;
                        if (completed == total)
                            callback(true, $"Saved {successCount}, skipped {skippedCount}");
                    });
                }
                else
                {
                    UpdateNodeProperty(globalId, prop.Key, prop.Value, (s, m) =>
                    {
                        if (s) successCount++;
                        completed++;
                        if (completed == total)
                            callback(true, $"Saved {successCount}, skipped {skippedCount}");
                    });
                }
            }
        }

        private void UpdateNodeProperty(string globalId, string key, string value, Action<bool, string> callback)
        {
            string query = @"
                MATCH (n {GlobalId: $globalId})
                SET n[$key] = $value,
                    n.ModifiedBy = 'Unity_VR',
                    n.ModifiedAt = datetime()
                RETURN n";

            var parameters = new Dictionary<string, object>
            {
                { "globalId", globalId },
                { "key", key },
                { "value", value }
            };

            StartCoroutine(ExecuteQuery(query, parameters, callback));
        }

        private void UpdatePsetProperty(string globalId, string psetName, string propName, string value, Action<bool, string> callback)
        {
            string query = @"
                MATCH (n {GlobalId: $globalId})
                -[:IsDefinedBy]->(rel:IfcRelDefinesByProperties)
                -[:RelatingPropertyDefinition]->(pset:IfcPropertySet {Name: $psetName})
                -[:HasProperties]->(prop {Name: $propName})
                -[:NominalValue]->(val) 
                SET val.wrappedValue = $value,
                    val.ModifiedBy = 'Unity_VR',
                    val.ModifiedAt = datetime()
                RETURN val";

            var parameters = new Dictionary<string, object>
            {
                { "globalId", globalId },
                { "psetName", psetName },
                { "propName", propName },
                { "value", value }
            };

            StartCoroutine(ExecuteQuery(query, parameters, callback));
        }

        private void ParsePsetKey(string key, out string psetName, out string propName)
        {
            int start = key.IndexOf('[') + 1;
            int end = key.IndexOf(']');
            if (start > 0 && end > start)
            {
                psetName = key.Substring(start, end - start).Trim();
                propName = key.Substring(end + 1).Trim();
            }
            else
            {
                psetName = "";
                propName = key;
            }
        }

        // ═══════════════════════════════════════════════════════
        // PARSERS
        // ═══════════════════════════════════════════════════════

        private List<string> ParseGlobalIdList(string data)
        {
            List<string> ids = new List<string>();
            try
            {
                JObject response = JObject.Parse(data);
                JArray results = response["results"] as JArray;
                if (results?.Count > 0)
                {
                    JArray rows = results[0]["data"] as JArray;
                    if (rows != null)
                    {
                        foreach (JToken row in rows)
                        {
                            string gid = row["row"]?[0]?.ToString();
                            if (!string.IsNullOrEmpty(gid)) ids.Add(gid);
                        }
                    }
                }
            }
            catch (Exception ex) { Debug.LogError($"Parse error: {ex.Message}"); }
            return ids;
        }

        private List<string> ParseStringList(string data)
        {
            List<string> items = new List<string>();
            try
            {
                JObject response = JObject.Parse(data);
                JArray results = response["results"] as JArray;
                if (results?.Count > 0)
                {
                    JArray rows = results[0]["data"] as JArray;
                    if (rows != null)
                    {
                        foreach (JToken row in rows)
                        {
                            string item = row["row"]?[0]?.ToString();
                            if (!string.IsNullOrEmpty(item)) items.Add(item);
                        }
                    }
                }
            }
            catch (Exception ex) { Debug.LogError($"Parse error: {ex.Message}"); }
            return items;
        }

        private List<NamedElement> ParseNamedElements(string data)
        {
            List<NamedElement> elements = new List<NamedElement>();
            try
            {
                JObject response = JObject.Parse(data);
                JArray results = response["results"] as JArray;
                if (results?.Count > 0)
                {
                    JArray rows = results[0]["data"] as JArray;
                    if (rows != null)
                    {
                        foreach (JToken row in rows)
                        {
                            JArray rowData = row["row"] as JArray;
                            if (rowData?.Count >= 2)
                            {
                                elements.Add(new NamedElement
                                {
                                    GlobalId = rowData[0]?.ToString() ?? "",
                                    Name = rowData[1]?.ToString() ?? ""
                                });
                            }
                        }
                    }
                }
            }
            catch (Exception ex) { Debug.LogError($"Parse error: {ex.Message}"); }
            return elements;
        }

        // ═══════════════════════════════════════════════════════
        // HTTP REQUEST
        // ═══════════════════════════════════════════════════════

        private IEnumerator ExecuteQuery(string cypher, Dictionary<string, object> parameters, Action<bool, string> callback)
        {
            var statement = new JObject
            {
                ["statement"] = cypher,
                ["parameters"] = parameters != null ? JObject.FromObject(parameters) : new JObject()
            };

            var body = new JObject { ["statements"] = new JArray { statement } };
            byte[] bodyBytes = Encoding.UTF8.GetBytes(body.ToString());

            using (UnityWebRequest request = new UnityWebRequest(TransactionUrl, "POST"))
            {
                request.uploadHandler = new UploadHandlerRaw(bodyBytes);
                request.downloadHandler = new DownloadHandlerBuffer();
                request.SetRequestHeader("Content-Type", "application/json");
                request.SetRequestHeader("Accept", "application/json");
                request.SetRequestHeader("Authorization", AuthHeader);

                yield return request.SendWebRequest();

                if (request.result == UnityWebRequest.Result.Success)
                {
                    string responseText = request.downloadHandler.text;
                    JObject response = JObject.Parse(responseText);
                    JArray errors = response["errors"] as JArray;

                    if (errors?.Count > 0)
                    {
                        string errorMsg = errors[0]["message"]?.ToString() ?? "Unknown error";
                        Debug.LogError($"Neo4j error: {errorMsg}");
                        callback(false, errorMsg);
                    }
                    else
                    {
                        callback(true, responseText);
                    }
                }
                else
                {
                    string error = $"HTTP {request.responseCode}: {request.error}";
                    Debug.LogError($"Request failed: {error}");
                    callback(false, error);
                }
            }
        }

        // ═══════════════════════════════════════════════════════
        // STAGE 1 WRITE-BACK: MODIFIED EXISTING PROPERTIES ONLY
        // ═══════════════════════════════════════════════════════

        public void UpdateElementAttribute(string globalId, string attributeName, string newValue, Action<bool, string> callback)
        {
            string query = $@"
                MATCH (n {{GlobalId: $globalId}})
                SET n.`{attributeName}` = $newValue
                    , n.ModifiedBy = 'Unity_VR'
                    , n.ModifiedAt = datetime()
                RETURN n.GlobalId";

            var parameters = new Dictionary<string, object>
            {
                { "globalId", globalId },
                { "newValue", newValue }
            };

            StartCoroutine(ExecuteQuery(query, parameters, (success, data) =>
            {
                if (!success)
                {
                    callback?.Invoke(false, data);
                    return;
                }

                callback?.Invoke(true, $"Updated attribute: {attributeName}");
            }));
        }

        public void UpdatePropertyValue(string globalId, string psetGlobalId, string psetName, string propertyName, string newValue, Action<bool, string> callback)
        {
            string query = @"
                MATCH (n {GlobalId: $globalId})
                -[:IsDefinedBy]->(:IfcRelDefinesByProperties)
                -[:RelatingPropertyDefinition]->(pset:IfcPropertySet)
                -[:HasProperties]->(prop:IfcPropertySingleValue {Name: $propName})
                -[:NominalValue]->(val)
                WHERE ($psetGlobalId <> '' AND pset.GlobalId = $psetGlobalId)
                   OR ($psetGlobalId = '' AND pset.Name = $psetName)
                SET val.wrappedValue = $newValue,
                    val.ModifiedBy = 'Unity_VR',
                    val.ModifiedAt = datetime()   
                RETURN prop.Name";

            var parameters = new Dictionary<string, object>
            {
                { "globalId", globalId },
                { "psetGlobalId", psetGlobalId ?? "" },
                { "psetName", psetName ?? "" },
                { "propName", propertyName },
                { "newValue", newValue }
            };

            StartCoroutine(ExecuteQuery(query, parameters, (success, data) =>
            {
                if (!success)
                {
                    callback?.Invoke(false, data);
                    return;
                }

                callback?.Invoke(true, $"Updated property: [{psetName}] {propertyName}");
            }));
        }

        public void WriteBackModifiedProperties(string globalId, PsetData elementAttrs, List<PsetData> psets, Action<bool, int, int> callback)
        {
            int totalUpdates = 0;
            int successfulUpdates = 0;
            int pendingCallbacks = 0;

            if (elementAttrs != null && elementAttrs.Properties != null)
            {
                foreach (var prop in elementAttrs.Properties)
                {
                    if (prop.IsModified) totalUpdates++;
                }
            }

            if (psets != null)
            {
                foreach (var pset in psets)
                {
                    if (pset.Properties == null) continue;
                    foreach (var prop in pset.Properties)
                    {
                        if (prop.IsModified) totalUpdates++;
                    }
                }
            }

            if (totalUpdates == 0)
            {
                callback?.Invoke(true, 0, 0);
                return;
            }

            pendingCallbacks = totalUpdates;

            if (elementAttrs != null && elementAttrs.Properties != null)
            {
                foreach (var prop in elementAttrs.Properties)
                {
                    if (!prop.IsModified) continue;

                    UpdateElementAttribute(globalId, prop.Key, prop.Value, (success, msg) =>
                    {
                        if (success)
                        {
                            successfulUpdates++;
                            prop.IsModified = false;
                        }

                        pendingCallbacks--;
                        if (pendingCallbacks == 0)
                        {
                            callback?.Invoke(successfulUpdates == totalUpdates, successfulUpdates, totalUpdates);
                        }
                    });
                }
            }

            if (psets != null)
            {
                foreach (var pset in psets)
                {
                    if (pset.Properties == null) continue;

                    foreach (var prop in pset.Properties)
                    {
                        if (!prop.IsModified) continue;

                        UpdatePropertyValue(globalId, pset.PsetGlobalId, pset.PsetName, prop.Key, prop.Value, (success, msg) =>
                        {
                            if (success)
                            {
                                successfulUpdates++;
                                prop.IsModified = false;
                            }

                            pendingCallbacks--;
                            if (pendingCallbacks == 0)
                            {
                                callback?.Invoke(successfulUpdates == totalUpdates, successfulUpdates, totalUpdates);
                            }
                        });
                    }
                }
            }
        }

        // ═══════════════════════════════════════════════════════
        // STAGE 2 WRITE-BACK: ADD NEW PROPERTIES & PSETS
        // ═══════════════════════════════════════════════════════
        private string GenerateIfcGlobalId()
        {
            System.Guid guid = System.Guid.NewGuid();
            byte[] bytes = guid.ToByteArray();
            string base64 = Convert.ToBase64String(bytes);
            return base64.Replace("+", "_").Replace("/", "$").Substring(0, 22);
        }
        public void AddPropertyToExistingPset(string globalId, string psetGlobalId, string psetName, string propertyName, string propertyValue, Action<bool, string> callback)
        {
            string propGlobalId = GenerateIfcGlobalId();
            string query = @"
                MATCH (element {GlobalId: $globalId})
                -[:IsDefinedBy]->(:IfcRelDefinesByProperties)
                -[:RelatingPropertyDefinition]->(pset:IfcPropertySet)
                WHERE ($psetGlobalId <> '' AND pset.GlobalId = $psetGlobalId)
                    OR ($psetGlobalId = '' AND pset.Name = $psetName)
                CREATE (prop:IfcPropertySingleValue {
                    Name: $propName,
                    GlobalId: $propGlobalId,
                    CreatedBy: 'Unity_VR',
                    CreatedAt: datetime()
                })
                CREATE (val:IfcValue {
                    wrappedValue: $propValue,
                    ModifiedBy: 'Unity_VR',
                    ModifiedAt: datetime()
                })
                CREATE (pset)-[:HasProperties]->(prop)
                CREATE (prop)-[:NominalValue]->(val)
                RETURN prop.GlobalId AS propId";

            var parameters = new Dictionary<string, object>
            {
                { "globalId", globalId },
                { "psetGlobalId", psetGlobalId ?? "" },
                { "psetName", psetName ?? "" },
                { "propName", propertyName },
                { "propValue", propertyValue },
                { "propGlobalId", propGlobalId }
            };

            StartCoroutine(ExecuteQuery(query, parameters, (success, data) =>
            {
                callback?.Invoke(success, success ? $"Added property: {propertyName}" : data);
            }));
        }
        public void CreateNewPsetWithProperty(string globalId, string psetName, string propertyName, string propertyValue, Action<bool, string> callback)
        {
            string relGlobalId = GenerateIfcGlobalId();
            string psetGlobalId = GenerateIfcGlobalId();

            string query = @"
                MATCH (element {GlobalId: $globalId})
                MERGE (pset:IfcPropertySet {Name: $psetName, CreatedBy: 'Unity_VR'})
                ON CREATE SET
                    pset.GlobalId = $psetGlobalId,
                    pset.CreatedAt = datetime()
                MERGE (element)-[:IsDefinedBy]->(rel:IfcRelDefinesByProperties {CreatedBy: 'Unity_VR'})-[:RelatingPropertyDefinition]->(pset)
                ON CREATE SET
                    rel.GlobalId = $relGlobalId,
                    rel.CreatedAt = datetime()
                CREATE (prop:IfcPropertySingleValue {
                    Name: $propName,
                    CreatedBy: 'Unity_VR',
                    CreatedAt: datetime()
                })
                CREATE (val:IfcValue {
                    wrappedValue: $propValue,
                    ModifiedBy: 'Unity_VR',
                    ModifiedAt: datetime()
                })
                CREATE (pset)-[:HasProperties]->(prop)  
                CREATE (prop)-[:NominalValue]->(val)
                RETURN pset.GlobalId AS psetId";
            var parameters = new Dictionary<string, object>
            {
                { "globalId", globalId },
                { "relGlobalId", relGlobalId },
                { "psetGlobalId", psetGlobalId },
                { "psetName", psetName },
                { "propName", propertyName },
                { "propValue", propertyValue }
            };

            StartCoroutine(ExecuteQuery(query, parameters, (success, data) =>
            {
                callback?.Invoke(success, success ? $"Created Pset: {psetName}" : data);
            }));
        }

    }

    // ═══════════════════════════════════════════════════════
    // DATA CLASSES
    // ═══════════════════════════════════════════════════════

    [System.Serializable]
    public class NamedElement
    {
        public string GlobalId;
        public string Name;
        public override string ToString() => string.IsNullOrEmpty(Name) ? GlobalId : Name;
    }

    [System.Serializable]
    public class RelationshipData
    {
        public string RelationshipType;
        public string RelatedGlobalId;
        public string RelatedType;
    }

    [System.Serializable]
    public class ConnectivityData
    {
        public string Space1GlobalId;
        public string Space1Name;
        public string DoorGlobalId;
        public string DoorName;
        public string Space2GlobalId;
        public string Space2Name;
        public string DoorType;

        public override string ToString()
        {
            return $"{Space1Name} ↔ {DoorName} ↔ {Space2Name}";
        }
    }
}
