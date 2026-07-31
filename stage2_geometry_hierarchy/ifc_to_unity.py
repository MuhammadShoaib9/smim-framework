# ifc_to_unity.py
# ============================================================
# IFC preprocessing script for Unity BIM-VR pipeline
#
# Workflow:
#   Step 1 — IfcConvert.exe  → OBJ + MTL  (geometry, as-is)
#   Step 2 — Python          → hierarchy.json (spatial structure)
#
# No post-processing of OBJ — mesh names stay as IfcConvert
# produces them (product-{uuid}-body). ElementMapperEditor.cs
# in Unity handles the UUID → GlobalId conversion directly in C#.
#
# Outputs:
#   <model>.obj              — geometry from IfcConvert
#   <model>.mtl              — materials from IfcConvert
#   <model>_hierarchy.json   — spatial structure for Unity
#
# Requirements: pip install ifcopenshell  (tested: 0.8.4.post1)
# Usage:        set paths in CONFIG below, then run
# ============================================================

import ifcopenshell
import os
import json
import subprocess
import sys
import time
import multiprocessing

# ── CONFIG ───────────────────────────────────────────────────────────────────
IFC_PATH       = r"path\to\your_model.ifc"
OUTPUT_DIR     = r"path\to\output_dir"
IFCCONVERT_EXE = r"path\to\IfcConvert.exe"
# ─────────────────────────────────────────────────────────────────────────────


def get_base_name(ifc_path):
    """Return filename without extension — e.g. '2_House'."""
    return os.path.splitext(os.path.basename(ifc_path))[0]


# ─────────────────────────────────────────────────────────────────────────────
# STEP 1 — RUN IFCCONVERT → OBJ + MTL
# ─────────────────────────────────────────────────────────────────────────────

def run_ifcconvert(ifc_path, output_dir, base_name):
    """
    Call IfcConvert.exe to produce OBJ + MTL directly into output folder.
    Mesh names are left as IfcConvert produces them (product-{uuid}-body).
    ElementMapperEditor.cs in Unity converts UUID → GlobalId at setup time.
    """
    print("  Running IfcConvert...")
    t0    = time.time()
    cores = multiprocessing.cpu_count()

    obj_path = os.path.join(output_dir, f"{base_name}.obj")

    cmd = [
        IFCCONVERT_EXE,
        ifc_path,
        obj_path,
        "--use-world-coords",           # bake placements into vertices
        "--use-material-names",         # readable material names in MTL
        "--exclude", "entities",        # override default excludes —
        "IfcVirtualElement",            # only exclude IfcVirtualElement (no geometry)
                                        # IfcSpace + IfcOpeningElement now included
        "-j", str(cores),               # multicore processing
        "-v",                           # verbose output
    ]

    result = subprocess.run(
        cmd,
        stdout=subprocess.PIPE,
        stderr=subprocess.STDOUT,
        text=True
    )

    elapsed = round(time.time() - t0, 2)

    if result.returncode != 0:
        print(f"  [Error] IfcConvert failed (exit code {result.returncode})")
        print("  Last 20 lines of output:")
        for line in result.stdout.splitlines()[-20:]:
            print(f"    {line}")
        return False

    # Count meshes
    mesh_count = 0
    if os.path.exists(obj_path):
        with open(obj_path, "r", encoding="utf-8", errors="ignore") as f:
            for line in f:
                if line.startswith("g "):
                    mesh_count += 1

    mtl_path = obj_path.replace(".obj", ".mtl")
    print(f"  Done. {mesh_count} meshes  ({elapsed}s)")
    print(f"  OBJ : {obj_path}")
    print(f"  MTL : {mtl_path}")
    return True


# ─────────────────────────────────────────────────────────────────────────────
# STEP 2 — EXTRACT HIERARCHY → hierarchy.json
# ─────────────────────────────────────────────────────────────────────────────

def extract_hierarchy(ifc_file, output_dir, base_name):
    """
    Build full IFC spatial hierarchy and element containment map.

    Reads:
      IfcRelAggregates                    → spatial tree
      IfcRelContainedInSpatialStructure   → element containment
      IfcRelVoidsElement                  → openings inherit host container
      IfcSpace                            → flagged is_spatial=True
      IfcSite                             → flagged is_spatial=True

    Output format matches HierarchyBuilderEditor.cs and ElementMapperEditor.cs.
    """
    print("  Extracting hierarchy...")
    t0 = time.time()

    spatial_tree = {}
    root_node    = None

    # ── Spatial tree from IfcRelAggregates ────────────────────────────────
    for rel in ifc_file.by_type("IfcRelAggregates"):
        try:
            parent   = rel.RelatingObject
            children = rel.RelatedObjects
            if not hasattr(parent, "GlobalId"):
                continue
            p_gid = parent.GlobalId
            if p_gid not in spatial_tree:
                spatial_tree[p_gid] = []
            for child in children:
                if not hasattr(child, "GlobalId"):
                    continue
                spatial_tree[p_gid].append({
                    "GlobalId" : child.GlobalId,
                    "type"     : child.is_a(),
                    "name"     : getattr(child, "Name", "") or "",
                })
            if parent.is_a("IfcProject"):
                root_node = {
                    "GlobalId" : p_gid,
                    "type"     : parent.is_a(),
                    "name"     : getattr(parent, "Name", "") or "",
                }
        except Exception:
            continue

    # ── Element containment map ───────────────────────────────────────────
    containment_map = {}

    for rel in ifc_file.by_type("IfcRelContainedInSpatialStructure"):
        try:
            container_gid = getattr(rel.RelatingStructure, "GlobalId", None)
            if not container_gid:
                continue
            for elem in rel.RelatedElements:
                gid = getattr(elem, "GlobalId", None)
                if not gid:
                    continue
                containment_map[gid] = {
                    "container"  : container_gid,
                    "ifc_type"   : elem.is_a(),
                    "name"       : getattr(elem, "Name", "") or "",
                    "is_spatial" : False,
                }
        except Exception:
            continue

    # ── Opening elements via IfcRelVoidsElement ───────────────────────────
    for rel in ifc_file.by_type("IfcRelVoidsElement"):
        try:
            host_gid    = getattr(rel.RelatingBuildingElement, "GlobalId", None)
            opening_gid = getattr(rel.RelatedOpeningElement,   "GlobalId", None)
            if not host_gid or not opening_gid:
                continue
            if host_gid not in containment_map:
                continue
            containment_map[opening_gid] = {
                "container"  : containment_map[host_gid]["container"],
                "ifc_type"   : rel.RelatedOpeningElement.is_a(),
                "name"       : getattr(rel.RelatedOpeningElement, "Name", "") or "",
                "is_spatial" : False,
            }
        except Exception:
            continue

    # ── IfcSpace ──────────────────────────────────────────────────────────
    for space in ifc_file.by_type("IfcSpace"):
        try:
            gid = getattr(space, "GlobalId", None)
            if not gid:
                continue
            if gid not in containment_map:
                containment_map[gid] = {
                    "container"  : _find_aggregate_parent(space, ifc_file),
                    "ifc_type"   : "IfcSpace",
                    "name"       : getattr(space, "Name", "") or "",
                    "is_spatial" : True,
                }
            else:
                containment_map[gid]["is_spatial"] = True
        except Exception:
            continue

    # ── IfcSite ───────────────────────────────────────────────────────────
    for site in ifc_file.by_type("IfcSite"):
        try:
            gid = getattr(site, "GlobalId", None)
            if not gid or gid in containment_map:
                continue
            containment_map[gid] = {
                "container"  : None,
                "ifc_type"   : "IfcSite",
                "name"       : getattr(site, "Name", "") or "",
                "is_spatial" : True,
            }
        except Exception:
            continue

    # ── Write JSON ────────────────────────────────────────────────────────
    hierarchy = {
        "root"            : root_node,
        "spatial_tree"    : spatial_tree,
        "containment_map" : containment_map,
    }

    json_path = os.path.join(output_dir, f"{base_name}_hierarchy.json")
    with open(json_path, "w", encoding="utf-8") as f:
        json.dump(hierarchy, f, indent=2, ensure_ascii=False)

    elapsed = round(time.time() - t0, 2)
    print(f"  Done. {len(containment_map)} elements, "
          f"{len(spatial_tree)} spatial nodes  ({elapsed}s)")
    return len(containment_map)


def _find_aggregate_parent(elem, ifc_file):
    """Find GlobalId of parent via IfcRelAggregates."""
    elem_gid = getattr(elem, "GlobalId", None)
    if not elem_gid:
        return None
    for rel in ifc_file.by_type("IfcRelAggregates"):
        try:
            for child in rel.RelatedObjects:
                if getattr(child, "GlobalId", None) == elem_gid:
                    return getattr(rel.RelatingObject, "GlobalId", None)
        except Exception:
            continue
    return None


# ─────────────────────────────────────────────────────────────────────────────
# MAIN
# ─────────────────────────────────────────────────────────────────────────────

def main():
    total_start = time.time()

    # ── Validate ──────────────────────────────────────────────────────────
    if not os.path.isfile(IFCCONVERT_EXE):
        print(f"[Error] IfcConvert.exe not found:\n        {IFCCONVERT_EXE}")
        sys.exit(1)

    if not os.path.isfile(IFC_PATH):
        print(f"[Error] IFC file not found:\n        {IFC_PATH}")
        sys.exit(1)

    os.makedirs(OUTPUT_DIR, exist_ok=True)
    base_name = get_base_name(IFC_PATH)

    print("=" * 62)
    print("  ifc_to_unity.py")
    print("=" * 62)
    print(f"  IFC        : {IFC_PATH}")
    print(f"  Output     : {OUTPUT_DIR}")
    print(f"  Model      : {base_name}")
    print(f"  IfcConvert : {IFCCONVERT_EXE}")
    print()

    # ── Step 1: Geometry ──────────────────────────────────────────────────
    print("Step 1 — Geometry (IfcConvert):")
    if not run_ifcconvert(IFC_PATH, OUTPUT_DIR, base_name):
        print("[Error] IfcConvert failed. Stopping.")
        sys.exit(1)
    print()

    # ── Step 2: Hierarchy ─────────────────────────────────────────────────
    print("Step 2 — Hierarchy (IfcOpenShell):")
    print("  Loading IFC...")
    t = time.time()
    ifc_file = ifcopenshell.open(IFC_PATH)
    print(f"  Done  ({round(time.time() - t, 2)}s)")
    hier_count = extract_hierarchy(ifc_file, OUTPUT_DIR, base_name)
    print()

    # ── Summary ───────────────────────────────────────────────────────────
    total_time = round(time.time() - total_start, 2)

    obj_path  = os.path.join(OUTPUT_DIR, f"{base_name}.obj")
    mtl_path  = os.path.join(OUTPUT_DIR, f"{base_name}.mtl")
    json_path = os.path.join(OUTPUT_DIR, f"{base_name}_hierarchy.json")

    def kb(p):
        return round(os.path.getsize(p) / 1024, 1) if os.path.exists(p) else 0

    print("=" * 62)
    print("  COMPLETE")
    print(f"  Total time         : {total_time}s")
    print(f"  Elements in JSON   : {hier_count}")
    print()
    print(f"  {base_name}.obj              ({kb(obj_path)} KB)")
    print(f"  {base_name}.mtl              ({kb(mtl_path)} KB)")
    print(f"  {base_name}_hierarchy.json   ({kb(json_path)} KB)")
    print()
    print("  Mesh names : product-{uuid}-body  (IfcConvert native)")
    print("  GlobalId   : resolved in Unity by ElementMapperEditor.cs")
    print("  In Unity   : set IFC_Hierarchy root rotation to (-90, 0, 0)")
    print("=" * 62)


if __name__ == "__main__":
    main()