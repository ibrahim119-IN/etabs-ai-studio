# Changelog

All notable changes to **ETABS AI Studio** (**XMindWorks Open-Source Release #02**) are documented in this file.

## [2.0.0] — XMindWorks Open-Source Release #02

### Structural Engineering & ETABS Engine Upgrades
- **Strict Split QA Verdict (`AnalysisPassed` vs `DesignPassed` + `OverallStatus`):** `etabs_run_and_audit` and `QaReportGenerator` now strictly separate analysis stability from concrete design pass status (`PASS` | `ANALYSIS PASS / DESIGN REVIEW REQUIRED` | `FAIL`) so models with failed columns, beams, or punching shear NEVER print a misleading `PASS`.
- **New MCP Tool #10 — `etabs_update_sections` (`EtabsSectionUpdater`):** Enables engineer-approved concrete column and beam section upgrades directly in CSI ETABS (auto-creates new rectangular/circular sections with `RigidZone=Yes` over columns and code-pack cracked stiffness modifiers, reassigns target frame IDs or bulk old-section groups, saves safely to a new `.edb`, and logs live `modified` events).
- **Explicit Frame Auto Mesh, Wall Auto Mesh, Openings & Configurable Ribbed/Waffle Slabs:**
  - `EtabsModelBuilder` explicitly configures `Frame Assignments - Frame Auto Mesh Options` (`AutoMesh=Yes`, `AtIntJoints=Yes`, `AtIntersect=Yes`) on every continuous unbroken girder so secondary T-beams and planted columns transfer forces accurately without chopping girders.
  - Models explicit slab `Openings` (`AreaObj.SetOpening(..., true)`), `Wall Auto Mesh` (`Auto Rectangular, 0.80 m`), and configurable `RibbedSlabParams` (`ToppingM`, `RibWidthTopM`, `RibWidthBotM`, `RibSpacingM`, `RibSpacing2M`).
- **Authentic Code-Pack Load Combinations, Per-Story Gravity Overrides, Iterative P-Delta & Dual `±Ecc` Seismic:**
  - Added `LoadComboFactors` (`pack.Combos`) so **`ecp-203-201`** applies authentic Egyptian Code combinations (`1.40D + 1.60L`, `1.12D + 0.25L ± E`) while **`sbc-301-304`** and **`aci-318-19-asce-7-22`** apply `1.20D + 1.60L` and `(1.20 + 0.20*Sds)D + 0.50L ± E`.
  - Added per-story `LiveLoadKnM2`, `FloorCoverKnM2`, and `PartitionsKnM2` overrides on `StorySpec` & `dxf_build_clean_spec`.
  - Added Iterative `P-Delta` (`Options - P-Delta`, `Based on Loads`) and dual `±Ecc` static seismic (`EQX/EQX_M/EQY/EQY_M`).
- **Enhanced 10-Point QA Audit & Reporting:**
  - Accurate inelastic story drifts: `InelasticDrift = ElasticDrift * Cd / Ie`.
  - Added `OpeningCount`, `FrameAutoMeshEnabled`, `PDeltaEnabled`, `PunchingShear`, and `PlantedColumns` axial load transfer audits.
  - Added Torsional Irregularity, Punching Shear, Planted Columns, and Top-25 Beams Requiring Review tables to both `.md` and `.html` reports, and stripped private local user folder paths from report headers.

### Live Event Logging & Editorial Replay Film Engine (`XMindWorks`)
- Added crash-safe C# `EventLogWriter` (`schema: build-events/1`) wired via optional `eventLogPath` across `dxf_build_clean_spec`, `spec_validate_gate0`, `etabs_build_model`, `etabs_apply_code_loads`, `etabs_update_sections`, and `etabs_run_and_audit`.
- Added universal Python 1920x1080 @ 30fps editorial replay engine (`replay/make_etabs_film.py`) rendering multi-agent workflows (`DXF-CLEAN`, `GATE-0`, `ETABS-API`, `CODE-ENG`, `QA-AUDIT`) strictly from real logged `.events.jsonl` and ETABS audit JSONs.

### Licensing & Plugin Hygiene
- **Switched License to GNU AGPLv3 (`AGPL-3.0`)** to keep ETABS AI Studio free and open for every structural engineer and prevent closed-source SaaS exploitation.
- Cleaned Antigravity `plugin.json` manifest (valid Antigravity fields only + crisp `assets/logo.svg` emblem), removed tracked binary release zips and local test artifacts from Git, and removed hardcoded local machine paths from tests.

## [1.0.0] — Initial Release
- Universal C# (.NET 8) MCP server with 9 tools, `AutoTopologyEngine`, blocking Gate 0 (10 invariants), SkiaSharp visual floor plans, CSI ETABS 20–23 dynamic `ETABSv1.dll` binding, SBC/ACI/ECP code packs, 10-point QA auditor, and zero-dependency `Setup-ETABS-AI.bat` installer.
