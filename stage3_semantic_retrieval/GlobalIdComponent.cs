using UnityEngine;
using System;
using System.Collections.Generic;

namespace BIMViewer
{
    [Serializable]
    public class PropertyData
    {
        public string Key;
        public string Value;
        public bool IsModified = false;
    }

    [Serializable]
    public class PsetData
    {
        public string PsetName;
        public string PsetGlobalId;
        public List<PropertyData> Properties = new List<PropertyData>();
        public bool IsExpanded = true;

        public PsetData()
        {
            PsetName = "";
            PsetGlobalId = "";
            Properties = new List<PropertyData>();
        }

        public PsetData(string name, string globalId = "")
        {
            PsetName = name;
            PsetGlobalId = globalId;
            Properties = new List<PropertyData>();
        }

        public void AddProperty(string key, string value)
        {
            Properties.Add(new PropertyData { Key = key, Value = value, IsModified = false });
        }
    }

    [Serializable]
    public class QuantityData
    {
        public string QtoName;
        public string QtoGlobalId;
        public List<QuantityItem> Quantities = new List<QuantityItem>();
        public bool IsExpanded = true;

        public QuantityData()
        {
            QtoName = "";
            QtoGlobalId = "";
            Quantities = new List<QuantityItem>();
        }

        public QuantityData(string name, string globalId = "")
        {
            QtoName = name;
            QtoGlobalId = globalId;
            Quantities = new List<QuantityItem>();
        }

        public void AddQuantity(string name, string value, string unit, string quantityType)
        {
            Quantities.Add(new QuantityItem
            {
                Name = name,
                Value = value,
                Unit = unit,
                QuantityType = quantityType
            });
        }
    }

    [Serializable]
    public class QuantityItem
    {
        public string Name;
        public string Value;
        public string Unit;
        public string QuantityType;
    }

    [Serializable]
    public class AnnotationData
    {
        public string Id;
        public string Text;
        public string Category;
        public string Author;
        public string CreatedAt;
        public string Source;

        public AnnotationData()
        {
            Id = "";
            Text = "";
            Category = "Note";
            Author = "";
            CreatedAt = "";
            Source = "Unity";
        }
    }

    public class GlobalIdComponent : MonoBehaviour
    {
        [Header("IFC Identity")]
        public string GlobalId = "";
        public string ElementType = "";
        public string ElementName = "";
        public string RevitId = "";

        [Header("Spatial Location")]
        public string ContainingSpace = "";
        public string ContainingStorey = "";
        public string ContainingBuilding = "";

        [Header("Material Information")]
        public string MaterialName = "";

        [Header("Properties - Grouped by Pset")]
        public PsetData ElementAttributes = new PsetData("Element Attributes");
        public List<PsetData> PropertySets = new List<PsetData>();

        [Header("Quantities - Grouped by Qto")]
        public List<QuantityData> QuantitySets = new List<QuantityData>();

        [Header("Annotations")]
        public List<AnnotationData> Annotations = new List<AnnotationData>();

        [Header("Legacy - Flat List (for compatibility)")]
        public List<PropertyData> Properties = new List<PropertyData>();

        [Header("Loading Status")]
        public bool IsDataLoaded = false;
        public string LoadStatus = "Not loaded";

        public void AddProperty(string key, string value)
        {
            Properties.Add(new PropertyData { Key = key, Value = value, IsModified = false });
        }

        public void ClearProperties()
        {
            Properties.Clear();
            PropertySets.Clear();
            QuantitySets.Clear();
            Annotations.Clear();
            ElementAttributes = new PsetData("Element Attributes");
            IsDataLoaded = false;
            LoadStatus = "Not loaded";
            MaterialName = "";
        }

        public string GetProperty(string key)
        {
            var prop = ElementAttributes.Properties.Find(p => p.Key == key);
            if (prop != null) return prop.Value;

            foreach (var pset in PropertySets)
            {
                prop = pset.Properties.Find(p => p.Key == key);
                if (prop != null) return prop.Value;
            }

            prop = Properties.Find(p => p.Key == key);
            return prop != null ? prop.Value : null;
        }

        public PsetData GetOrCreatePset(string psetName, string psetGlobalId = "")
        {
            var existing = PropertySets.Find(p => p.PsetName == psetName);
            if (existing != null) return existing;

            var newPset = new PsetData(psetName, psetGlobalId);
            PropertySets.Add(newPset);
            return newPset;
        }

        public int TotalPropertyCount()
        {
            int count = ElementAttributes.Properties.Count;
            foreach (var pset in PropertySets)
            {
                count += pset.Properties.Count;
            }
            return count;
        }

        public int TotalQuantityCount()
        {
            int count = 0;
            foreach (var qto in QuantitySets)
            {
                count += qto.Quantities.Count;
            }
            return count;
        }

        public bool HasModifiedProperties()
        {
            if (ElementAttributes != null && ElementAttributes.Properties != null)
            {
                foreach (var prop in ElementAttributes.Properties)
                {
                    if (prop.IsModified) return true;
                }
            }

            if (PropertySets != null)
            {
                foreach (var pset in PropertySets)
                {
                    if (pset.Properties != null)
                    {
                        foreach (var prop in pset.Properties)
                        {
                            if (prop.IsModified) return true;
                        }
                    }
                }
            }

            return false;
        }

        public void ResetModifiedFlags()
        {
            if (ElementAttributes != null && ElementAttributes.Properties != null)
            {
                foreach (var prop in ElementAttributes.Properties)
                {
                    prop.IsModified = false;
                }
            }

            if (PropertySets != null)
            {
                foreach (var pset in PropertySets)
                {
                    if (pset.Properties != null)
                    {
                        foreach (var prop in pset.Properties)
                        {
                            prop.IsModified = false;
                        }
                    }
                }
            }
        }
    }
}