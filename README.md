# SMIM: A Knowledge Graph–Driven Framework for Bidirectional Semantic BIM Interoperability with Immersive Environments

This repository contains the implementation accompanying the manuscript:

The code is organized to mirror the five-stage pipeline formally specified in Section 4 (Method) of the paper (Currently under review). Each folder corresponds to one stage and its associated algorithm(s).

## Repository structure

```
├── stage2_geometry_hierarchy/   # Stage 2 — Geometry and Spatial Hierarchy Extraction
│   ├── ifc_to_unity.py          # Algorithms A.1 (geometry) + A.2 (hierarchy): IFC → OBJ/MTL/hierarchy.json
│   └── unity_editor/
│       ├── BIMSetupWindow.cs        # Unified setup UI (Unity Editor window)
│       ├── HierarchyBuilderEditor.cs # Builds Unity scene graph from hierarchy.json (Algorithm A.3)
│       ├── ElementMapperEditor.cs    # Maps OBJ meshes to scene hierarchy via GlobalId
│       └── MaterialApplier.cs        # Applies MTL colors to scene objects
│
├── stage3_semantic_retrieval/   # Stage 3 — Runtime Semantic Retrieval (Algorithms A.4, A.5)
│   ├── Neo4jClient.cs            # HTTP REST client: Unity ↔ Neo4j (read + write-back)
│   ├── GlobalIdComponent.cs      # Semantic identity component (persistent GlobalId per scene object)
│   └── ElementHighlighter.cs     # Resolves query results (GlobalId set) to highlighted scene objects
│
├── stage4_write_back/           # Stage 4 — Runtime Semantic Update (Algorithm A.6)
│   └── GlobalIdComponentEditor.cs # Unity Inspector UI: load/edit/save properties, triggers write-back
│
├── stage5_ifc_export/           # Stage 5 — Standards-Compliant IFC Synchronization (Algorithm A.7)
│   └── neo4j_to_ifc.py           # Provenance-tagged export from Neo4j back to IFC-SPF
│
├── evaluation/                  # Comparative evaluation scripts (Section 6, Tables 9–10)
│   └── ifc_metadata_export.py    # File-based baseline: CSV export of Psets/QTOs (memory overhead comparison)
│
└── docs/
```

## Note on Stage 1

Stage 1 (IFC → Knowledge Graph construction) implements the **IFC-Graph method** of Zhu et al. ("*IFC-Graph for facilitating building information access and query*," *Automation in Construction*, 2023), following the entity classification and node/edge/property mapping rules. 

This repository does not redistribute Zhu et al.'s original implementation. Users wishing to reproduce Stage 1 should either:
1. Implement the mapping directly from the formal specification in Section 4.1 / Table 2 of this paper (entity classification into resource, bridging, and full entities; literal attributes → node properties; entity references → directed typed edges), or
2. Refer to the original IFC-Graph publication, titled (IFC-Graph for facilitating building information access and query) for the authors' own implementation and licensing terms.

## Requirements

- **Python 3.12**, [IfcOpenShell](https://ifcopenshell.org/) 0.7.0, `neo4j` Python driver
- **Unity 2022** (C# scripts target Unity's Editor and Runtime APIs)
- **Neo4j Desktop** (local instance; HTTP REST endpoint used by `Neo4jClient.cs`)

## Benchmark models

Evaluation was performed on two open benchmark IFC models from the KIT/IAI dataset:

Source: [KIT IFC Examples](https://www.ifcwiki.org/index.php?title=KIT_IFC_Examples)

## Citation

If you use this code, please cite the paper (full citation to be added upon publication).

## License

MIT License (see `LICENSE`).
