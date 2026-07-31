"""
neo4j_to_ifc.py
===============
Export Neo4j graph changes back to IFC file.

Handles:
1. Modified property values (ModifiedBy tag)
2. New properties added to existing Psets (CreatedBy tag)
3. New Psets with properties (CreatedBy tag)
4. Unity annotations

Usage:
    1. Edit INPUT_FILE and OUTPUT_FILE paths below
    2. Edit NEO4J_PASSWORD
    3. Run: python neo4j_to_ifc.py

Requirements:
    pip install ifcopenshell neo4j
"""

import ifcopenshell
import ifcopenshell.guid
from neo4j import GraphDatabase
from datetime import datetime


# ═══════════════════════════════════════════════════════════════════════════════
# CONFIGURATION - EDIT THESE
# ═══════════════════════════════════════════════════════════════════════════════

# Input IFC file (original)
INPUT_FILE = "path/to/your_model.ifc"

# Output IFC file (with changes)
OUTPUT_FILE = "path/to/output_model.ifc"

# Neo4j connection
NEO4J_URI = "bolt://localhost:7687"
NEO4J_USER = "neo4j"
NEO4J_PASSWORD = "your_password_here"  # Change this — do not commit real credentials

# Tag used to identify Unity changes
UNITY_TAG = "Unity_VR"


# ═══════════════════════════════════════════════════════════════════════════════
# NEO4J CONNECTION
# ═══════════════════════════════════════════════════════════════════════════════

class Neo4jConnection:
    def __init__(self, uri, user, password):
        self.driver = GraphDatabase.driver(uri, auth=(user, password))
    
    def close(self):
        self.driver.close()
    
    def query(self, cypher, parameters=None):
        with self.driver.session() as session:
            result = session.run(cypher, parameters or {})
            return [record.data() for record in result]


# ═══════════════════════════════════════════════════════════════════════════════
# QUERY FUNCTIONS - FIND ALL CHANGES BY TAG
# ═══════════════════════════════════════════════════════════════════════════════

def get_modified_property_values(neo4j_conn, tag):
    """Find all modified property values in EXISTING Psets."""
    query = """
        MATCH (element)-[:IsDefinedBy]->(:IfcRelDefinesByProperties)
        -[:RelatingPropertyDefinition]->(pset:IfcPropertySet)
        -[:HasProperties]->(prop:IfcPropertySingleValue)
        -[:NominalValue]->(val:IfcValue)
        WHERE val.ModifiedBy = $tag AND pset.CreatedBy IS NULL
        RETURN element.GlobalId AS elementGlobalId,
               pset.GlobalId AS psetGlobalId,
               pset.Name AS psetName,
               prop.Name AS propName,
               val.wrappedValue AS newValue
    """
    return neo4j_conn.query(query, {"tag": tag})


def get_new_properties_in_existing_psets(neo4j_conn, tag):
    """Find new properties added to existing Psets."""
    query = """
        MATCH (element)-[:IsDefinedBy]->(:IfcRelDefinesByProperties)
        -[:RelatingPropertyDefinition]->(pset:IfcPropertySet)
        -[:HasProperties]->(prop:IfcPropertySingleValue)
        -[:NominalValue]->(val)
        WHERE prop.CreatedBy = $tag AND pset.CreatedBy IS NULL
        RETURN element.GlobalId AS elementGlobalId,
               pset.GlobalId AS psetGlobalId,
               pset.Name AS psetName,
               prop.Name AS propName,
               val.wrappedValue AS propValue
    """
    return neo4j_conn.query(query, {"tag": tag})


def get_new_psets_with_properties(neo4j_conn, tag):
    """Find new Psets created from Unity."""
    query = """
        MATCH (element)-[:IsDefinedBy]->(rel:IfcRelDefinesByProperties)
        -[:RelatingPropertyDefinition]->(pset:IfcPropertySet)
        -[:HasProperties]->(prop:IfcPropertySingleValue)
        -[:NominalValue]->(val)
        WHERE pset.CreatedBy = $tag
        RETURN element.GlobalId AS elementGlobalId,
               rel.GlobalId AS relGlobalId,
               pset.GlobalId AS psetGlobalId,
               pset.Name AS psetName,
               collect({name: prop.Name, value: val.wrappedValue}) AS properties
    """
    return neo4j_conn.query(query, {"tag": tag})


def get_annotations(neo4j_conn):
    """Find Unity annotations."""
    query = """
        MATCH (element)-[:HAS_ANNOTATION]->(ann:UnityAnnotation)
        RETURN element.GlobalId AS elementGlobalId,
               ann.Id AS annotationId,
               ann.Text AS text,
               ann.Category AS category,
               ann.Author AS author,
               ann.CreatedAt AS createdAt
    """
    return neo4j_conn.query(query, {})


# ═══════════════════════════════════════════════════════════════════════════════
# IFC HELPER FUNCTIONS
# ═══════════════════════════════════════════════════════════════════════════════

def find_element_by_globalid(ifc_file, global_id):
    """Find IFC element by GlobalId."""
    try:
        return ifc_file.by_guid(global_id)
    except:
        return None


def find_pset_by_globalid(ifc_file, global_id):
    """Find PropertySet by GlobalId."""
    try:
        return ifc_file.by_guid(global_id)
    except:
        return None


def find_pset_by_name_for_element(ifc_file, element, pset_name):
    """Find PropertySet by name for a specific element."""
    if not hasattr(element, 'IsDefinedBy'):
        return None
    
    for rel in element.IsDefinedBy:
        if rel.is_a('IfcRelDefinesByProperties'):
            pset = rel.RelatingPropertyDefinition
            if pset.is_a('IfcPropertySet') and pset.Name == pset_name:
                return pset
    return None


def find_property_in_pset(pset, prop_name):
    """Find property by name in a PropertySet."""
    if not hasattr(pset, 'HasProperties'):
        return None
    
    for prop in pset.HasProperties:
        if prop.Name == prop_name:
            return prop
    return None


def create_ifc_value(ifc_file, value):
    """Create appropriate IfcValue based on value type."""
    if value is None:
        return None
    
    str_value = str(value)
    
    # Boolean
    if str_value.lower() in ['true', 'false']:
        return ifc_file.create_entity('IfcBoolean', str_value.lower() == 'true')
    
    # Integer
    try:
        int_val = int(str_value)
        if str(int_val) == str_value:
            return ifc_file.create_entity('IfcInteger', int_val)
    except:
        pass
    
    # Float
    try:
        float_val = float(str_value)
        return ifc_file.create_entity('IfcReal', float_val)
    except:
        pass
    
    # Default to text
    return ifc_file.create_entity('IfcText', str_value)


def get_owner_history(ifc_file):
    """Get existing or create new OwnerHistory."""
    owner_histories = ifc_file.by_type('IfcOwnerHistory')
    if owner_histories:
        return owner_histories[0]
    
    # Create minimal owner history
    person = ifc_file.create_entity('IfcPerson', FamilyName='Unity', GivenName='VR')
    org = ifc_file.create_entity('IfcOrganization', Name='Unity_VR')
    person_org = ifc_file.create_entity('IfcPersonAndOrganization', ThePerson=person, TheOrganization=org)
    app = ifc_file.create_entity('IfcApplication', 
        ApplicationDeveloper=org, 
        Version='1.0', 
        ApplicationFullName='Unity VR BIM', 
        ApplicationIdentifier='Unity_VR')
    
    return ifc_file.create_entity('IfcOwnerHistory',
        OwningUser=person_org,
        OwningApplication=app,
        ChangeAction='ADDED',
        CreationDate=int(datetime.now().timestamp()))


# ═══════════════════════════════════════════════════════════════════════════════
# UPDATE FUNCTIONS
# ═══════════════════════════════════════════════════════════════════════════════

def update_modified_properties(ifc_file, modified_props):
    """Update existing property values in IFC."""
    count = 0
    
    for item in modified_props:
        element_gid = item['elementGlobalId']
        pset_gid = item['psetGlobalId']
        pset_name = item['psetName']
        prop_name = item['propName']
        new_value = item['newValue']
        
        element = find_element_by_globalid(ifc_file, element_gid)
        if not element:
            print(f"  [SKIP] Element not found: {element_gid}")
            continue
        
        pset = find_pset_by_globalid(ifc_file, pset_gid) if pset_gid else None
        if not pset:
            pset = find_pset_by_name_for_element(ifc_file, element, pset_name)
        
        if not pset:
            print(f"  [SKIP] Pset not found: {pset_name}")
            continue
        
        prop = find_property_in_pset(pset, prop_name)
        if not prop:
            print(f"  [SKIP] Property not found: {prop_name}")
            continue
        
        new_ifc_value = create_ifc_value(ifc_file, new_value)
        prop.NominalValue = new_ifc_value
        
        print(f"  [UPDATED] {pset_name}.{prop_name} = {new_value}")
        count += 1
    
    return count


def add_properties_to_existing_psets(ifc_file, new_props):
    """Add new properties to existing Psets in IFC."""
    count = 0
    
    for item in new_props:
        element_gid = item['elementGlobalId']
        pset_gid = item['psetGlobalId']
        pset_name = item['psetName']
        prop_name = item['propName']
        prop_value = item['propValue']
        
        element = find_element_by_globalid(ifc_file, element_gid)
        if not element:
            print(f"  [SKIP] Element not found: {element_gid}")
            continue
        
        pset = find_pset_by_globalid(ifc_file, pset_gid) if pset_gid else None
        if not pset:
            pset = find_pset_by_name_for_element(ifc_file, element, pset_name)
        
        if not pset:
            print(f"  [SKIP] Pset not found: {pset_name}")
            continue
        
        existing_prop = find_property_in_pset(pset, prop_name)
        if existing_prop:
            print(f"  [SKIP] Property already exists: {prop_name}")
            continue
        
        ifc_value = create_ifc_value(ifc_file, prop_value)
        new_prop = ifc_file.create_entity('IfcPropertySingleValue',
            Name=prop_name,
            NominalValue=ifc_value)
        
        existing_props = list(pset.HasProperties) if pset.HasProperties else []
        existing_props.append(new_prop)
        pset.HasProperties = existing_props
        
        print(f"  [ADDED] {pset_name}.{prop_name} = {prop_value}")
        count += 1
    
    return count


def create_new_psets(ifc_file, new_psets):
    """Create new Psets with properties in IFC."""
    count = 0
    owner_history = get_owner_history(ifc_file)
    
    # Group by element and pset
    pset_groups = {}
    for item in new_psets:
        key = (item['elementGlobalId'], item['psetGlobalId'], item['psetName'])
        if key not in pset_groups:
            pset_groups[key] = {
                'elementGlobalId': item['elementGlobalId'],
                'relGlobalId': item['relGlobalId'],
                'psetGlobalId': item['psetGlobalId'],
                'psetName': item['psetName'],
                'properties': []
            }
        pset_groups[key]['properties'].extend(item['properties'])
    
    for key, group in pset_groups.items():
        element_gid = group['elementGlobalId']
        rel_gid = group['relGlobalId']
        pset_gid = group['psetGlobalId']
        pset_name = group['psetName']
        properties = group['properties']
        
        element = find_element_by_globalid(ifc_file, element_gid)
        if not element:
            print(f"  [SKIP] Element not found: {element_gid}")
            continue
        
        existing_pset = find_pset_by_name_for_element(ifc_file, element, pset_name)
        if existing_pset:
            print(f"  [SKIP] Pset already exists: {pset_name}")
            continue
        
        # Create properties
        ifc_properties = []
        for prop in properties:
            ifc_value = create_ifc_value(ifc_file, prop['value'])
            ifc_prop = ifc_file.create_entity('IfcPropertySingleValue',
                Name=prop['name'],
                NominalValue=ifc_value)
            ifc_properties.append(ifc_prop)
        
        # Create PropertySet
        new_pset = ifc_file.create_entity('IfcPropertySet',
            GlobalId=pset_gid if pset_gid else ifcopenshell.guid.new(),
            OwnerHistory=owner_history,
            Name=pset_name,
            HasProperties=ifc_properties)
        
        # Create relationship
        ifc_file.create_entity('IfcRelDefinesByProperties',
            GlobalId=rel_gid if rel_gid else ifcopenshell.guid.new(),
            OwnerHistory=owner_history,
            RelatedObjects=[element],
            RelatingPropertyDefinition=new_pset)
        
        print(f"  [CREATED] Pset '{pset_name}' with {len(properties)} properties")
        count += 1
    
    return count


def create_annotation_psets(ifc_file, annotations):
    """Create Psets for Unity annotations in IFC."""
    count = 0
    owner_history = get_owner_history(ifc_file)
    
    # Group by element
    element_annotations = {}
    for ann in annotations:
        element_gid = ann['elementGlobalId']
        if element_gid not in element_annotations:
            element_annotations[element_gid] = []
        element_annotations[element_gid].append(ann)
    
    for element_gid, anns in element_annotations.items():
        element = find_element_by_globalid(ifc_file, element_gid)
        if not element:
            print(f"  [SKIP] Element not found: {element_gid}")
            continue
        
        ifc_properties = []
        for i, ann in enumerate(anns):
            ann_text = f"[{ann['category']}] {ann['text']} (by {ann['author']})"
            ifc_value = ifc_file.create_entity('IfcText', ann_text)
            ifc_prop = ifc_file.create_entity('IfcPropertySingleValue',
                Name=f"Annotation_{i+1}",
                NominalValue=ifc_value)
            ifc_properties.append(ifc_prop)
        
        if not ifc_properties:
            continue
        
        existing_pset = find_pset_by_name_for_element(ifc_file, element, 'Unity_Annotations')
        
        if existing_pset:
            existing_props = list(existing_pset.HasProperties) if existing_pset.HasProperties else []
            existing_props.extend(ifc_properties)
            existing_pset.HasProperties = existing_props
            print(f"  [UPDATED] Unity_Annotations for {element_gid}")
        else:
            new_pset = ifc_file.create_entity('IfcPropertySet',
                GlobalId=ifcopenshell.guid.new(),
                OwnerHistory=owner_history,
                Name='Unity_Annotations',
                HasProperties=ifc_properties)
            
            ifc_file.create_entity('IfcRelDefinesByProperties',
                GlobalId=ifcopenshell.guid.new(),
                OwnerHistory=owner_history,
                RelatedObjects=[element],
                RelatingPropertyDefinition=new_pset)
            
            print(f"  [CREATED] Unity_Annotations for {element_gid}")
        
        count += 1
    
    return count


# ═══════════════════════════════════════════════════════════════════════════════
# MAIN
# ═══════════════════════════════════════════════════════════════════════════════

def main():
    print("=" * 60)
    print("NEO4J TO IFC EXPORTER")
    print("=" * 60)
    print(f"Input:  {INPUT_FILE}")
    print(f"Output: {OUTPUT_FILE}")
    print(f"Tag:    {UNITY_TAG}")
    print()
    
    # Connect to Neo4j
    print("[1/6] Connecting to Neo4j...")
    neo4j_conn = Neo4jConnection(NEO4J_URI, NEO4J_USER, NEO4J_PASSWORD)
    
    # Load IFC file
    print("[2/6] Loading IFC file...")
    ifc_file = ifcopenshell.open(INPUT_FILE)
    print(f"       Loaded {len(ifc_file.by_type('IfcProduct'))} products")
    
    # Query changes
    print("[3/6] Querying changes from Neo4j...")
    
    modified_props = get_modified_property_values(neo4j_conn, UNITY_TAG)
    print(f"       Found {len(modified_props)} modified properties")
    
    new_props = get_new_properties_in_existing_psets(neo4j_conn, UNITY_TAG)
    print(f"       Found {len(new_props)} new properties in existing Psets")
    
    new_psets = get_new_psets_with_properties(neo4j_conn, UNITY_TAG)
    print(f"       Found {len(new_psets)} new Psets")
    
    annotations = get_annotations(neo4j_conn)
    print(f"       Found {len(annotations)} annotations")
    
    # Apply changes
    print("[4/6] Updating modified properties...")
    count1 = update_modified_properties(ifc_file, modified_props)
    
    print("[5/6] Adding new properties and Psets...")
    count2 = add_properties_to_existing_psets(ifc_file, new_props)
    count3 = create_new_psets(ifc_file, new_psets)
    count4 = create_annotation_psets(ifc_file, annotations)
    
    # Save IFC file
    print("[6/6] Saving IFC file...")
    ifc_file.write(OUTPUT_FILE)
    
    # Summary
    print()
    print("=" * 60)
    print("SUMMARY")
    print("=" * 60)
    print(f"Modified properties:     {count1}")
    print(f"New properties added:    {count2}")
    print(f"New Psets created:       {count3}")
    print(f"Annotation Psets:        {count4}")
    print(f"Total changes:           {count1 + count2 + count3 + count4}")
    print()
    print(f"Output saved to: {OUTPUT_FILE}")
    print("=" * 60)
    
    neo4j_conn.close()


if __name__ == "__main__":
    main()