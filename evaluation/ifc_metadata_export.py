"""
IFC Metadata CSV Export Script
================================
Exports all literal attributes, Psets, and QTOs from an IFC file to CSV.
Used to estimate memory overhead of traditional file-based approach vs
the proposed on-demand KG-based framework.

Usage:
    python ifc_metadata_export.py

Output:
    <model_name>_metadata.csv  — one row per property
    <model_name>_summary.txt   — file size and row count summary
"""
# -*- coding: utf-8 -*-
import csv
import os
import ifcopenshell

# ============================================================
# CONFIGURATION
# ============================================================

IFC_FILE_PATH = r"path/to/your_model.ifc"       # Change for Model B
MODEL_NAME    = "Model_B"                           # Change for Model B
OUTPUT_DIR    = r"path\to\output_dir"                   # Output directory

# ============================================================
# HELPER FUNCTIONS
# ============================================================

def get_literal_attributes(element):
    """Extract direct literal attributes from an IFC entity."""
    rows = []
    skip = {"OwnerHistory", "Representation", "ObjectPlacement"}

    info = element.get_info()
    for attr_name, attr_value in info.items():
        if attr_name in skip:
            continue
        if attr_value is None or attr_value == "":
            continue
        if isinstance(attr_value, (str, int, float, bool)):
            rows.append({
                "GlobalId":     element.GlobalId if hasattr(element, "GlobalId") else "",
                "ElementType":  element.is_a(),
                "ElementName":  getattr(element, "Name", "") or "",
                "Category":     "LiteralAttribute",
                "SetName":      "DirectAttribute",
                "PropertyName": attr_name,
                "Value":        str(attr_value),
                "Unit":         ""
            })
    return rows


def get_psets(ifc, element):
    """Extract all Psets and PropertySingleValues for an element."""
    rows = []
    global_id = element.GlobalId if hasattr(element, "GlobalId") else ""
    element_name = getattr(element, "Name", "") or ""
    element_type = element.is_a()

    for rel in ifc.by_type("IfcRelDefinesByProperties"):
        if element not in rel.RelatedObjects:
            continue
        definition = rel.RelatingPropertyDefinition
        if not definition.is_a("IfcPropertySet"):
            continue

        pset_name = definition.Name or ""
        for prop in definition.HasProperties:
            if not prop.is_a("IfcPropertySingleValue"):
                continue
            value = ""
            unit  = ""
            if prop.NominalValue:
                value = str(prop.NominalValue.wrappedValue)
                unit  = str(prop.Unit) if prop.Unit else ""
            rows.append({
                "GlobalId":     global_id,
                "ElementType":  element_type,
                "ElementName":  element_name,
                "Category":     "Pset",
                "SetName":      pset_name,
                "PropertyName": prop.Name or "",
                "Value":        value,
                "Unit":         unit
            })
    return rows


def get_qtos(ifc, element):
    """Extract all QTOs and quantities for an element."""
    rows = []
    global_id    = element.GlobalId if hasattr(element, "GlobalId") else ""
    element_name = getattr(element, "Name", "") or ""
    element_type = element.is_a()

    for rel in ifc.by_type("IfcRelDefinesByProperties"):
        if element not in rel.RelatedObjects:
            continue
        definition = rel.RelatingPropertyDefinition
        if not definition.is_a("IfcElementQuantity"):
            continue

        qto_name = definition.Name or ""
        for qty in definition.Quantities:
            value = ""
            unit  = ""
            for attr in ["LengthValue", "AreaValue", "VolumeValue",
                         "WeightValue", "CountValue", "TimeValue"]:
                if hasattr(qty, attr) and getattr(qty, attr) is not None:
                    value = str(getattr(qty, attr))
                    break
            rows.append({
                "GlobalId":     global_id,
                "ElementType":  element_type,
                "ElementName":  element_name,
                "Category":     "QTO",
                "SetName":      qto_name,
                "PropertyName": qty.Name or "",
                "Value":        value,
                "Unit":         unit
            })
    return rows


# ============================================================
# MAIN
# ============================================================

def main():
    print(f"\n{'='*60}")
    print(f"IFC Metadata Export — {MODEL_NAME}")
    print(f"{'='*60}")
    print(f"Reading: {IFC_FILE_PATH}")

    ifc = ifcopenshell.open(IFC_FILE_PATH)

    # Collect all elements — IfcElement + IfcAnnotation + spatial
    all_elements = (
        ifc.by_type("IfcElement") +
        ifc.by_type("IfcAnnotation") +
        ifc.by_type("IfcSpatialStructureElement") +
        ifc.by_type("IfcProject")
    )

    # Remove duplicates
    seen = set()
    unique_elements = []
    for e in all_elements:
        eid = e.id()
        if eid not in seen:
            seen.add(eid)
            unique_elements.append(e)

    print(f"Total elements to process: {len(unique_elements)}")

    all_rows = []
    for i, element in enumerate(unique_elements):
        if i % 100 == 0:
            print(f"  Processing element {i+1}/{len(unique_elements)}...")

        all_rows.extend(get_literal_attributes(element))
        all_rows.extend(get_psets(ifc, element))
        all_rows.extend(get_qtos(ifc, element))

    # Write CSV
    output_csv = os.path.join(OUTPUT_DIR, f"{MODEL_NAME}_metadata.csv")
    fieldnames = ["GlobalId", "ElementType", "ElementName",
                  "Category", "SetName", "PropertyName", "Value", "Unit"]

    with open(output_csv, "w", newline="", encoding="utf-8") as f:
        writer = csv.DictWriter(f, fieldnames=fieldnames)
        writer.writeheader()
        writer.writerows(all_rows)

    # File size
    file_size_bytes = os.path.getsize(output_csv)
    file_size_kb    = file_size_bytes / 1024
    file_size_mb    = file_size_kb / 1024

    # Summary
    literal_count = sum(1 for r in all_rows if r["Category"] == "LiteralAttribute")
    pset_count    = sum(1 for r in all_rows if r["Category"] == "Pset")
    qto_count     = sum(1 for r in all_rows if r["Category"] == "QTO")

    summary_path = os.path.join(OUTPUT_DIR, f"{MODEL_NAME}_summary.txt")
    with open(summary_path, "w") as f:
        f.write(f"Model: {MODEL_NAME}\n")
        f.write(f"IFC File: {IFC_FILE_PATH}\n")
        f.write(f"Total elements processed: {len(unique_elements)}\n")
        f.write(f"Total rows exported: {len(all_rows)}\n")
        f.write(f"  Literal attributes: {literal_count}\n")
        f.write(f"  Pset properties:    {pset_count}\n")
        f.write(f"  QTO quantities:     {qto_count}\n")
        f.write(f"CSV file size: {file_size_bytes} bytes "
                f"({file_size_kb:.2f} KB / {file_size_mb:.2f} MB)\n")

    print(f"\n{'='*60}")
    print(f"EXPORT COMPLETE — {MODEL_NAME}")
    print(f"{'='*60}")
    print(f"  Total rows:          {len(all_rows)}")
    print(f"  Literal attributes:  {literal_count}")
    print(f"  Pset properties:     {pset_count}")
    print(f"  QTO quantities:      {qto_count}")
    print(f"  CSV size:            {file_size_mb:.2f} MB")
    print(f"  Output:              {output_csv}")
    print(f"  Summary:             {summary_path}\n")


if __name__ == "__main__":
    main()
