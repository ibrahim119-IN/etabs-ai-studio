# Changelog

All notable changes to **ETABS AI Studio** (**XMindWorks Open-Source Release #02**) are documented in this file.

## [2.1.0] — Read-Only Safe Auditing, Zero False-Pass Engine, Shear Wall & Steel Design, UAE/Abu Dhabi Code Pack & CI Verification

### Why (Direct Response to Senior Structural Engineer Code Audit)
A thorough peer code audit of `v2.0.0` identified 10 critical safety and reliability gaps when auditing existing engineer `.edb` models (in-place saves without backup, unsolicited modal/RS mutations, hardcoded `EQX/RS_X` case names causing empty drift/scaling checks to pass, empty design tables evaluating to `PASS`, Punching Shear `N/C` counted as `PASS`, fixed code-pack `Cd` instead of model `Cd`, missing Shear Wall / Steel Frame design checks, missing Abu Dhabi / ASCE 7-22 alignment, and missing CI/checksum verification). **`v2.1.0` resolves all 10 findings end-to-end.**

### 1. Read-Only Safety by Default & Zero Unsolicited Mutations (Fixes #1, #2, #3)
- **Strict Read-Only Default (`AuditOptions`):** `etabs_run_and_audit` and CLI `audit-edb` now default to `readOnly=true`, `runAnalysisAndDesign=false`, `allowModelModifications=false`, `saveChanges=false` — **NEVER unlocking, modifying, or saving the engineer's original `.edb`**.
- **Safe Working Copy & Automatic Backups:** When `runAnalysisAndDesign=true`, `PrepareSafeAuditPath` defaults to `workOnCopy=true` (analyzing `<name>_audit_copy.edb` or explicit `outputEdbPath`). Any in-place save in `EtabsQaAuditor` or `EtabsSectionUpdater` creates an automatic timestamped `.backup_yyyyMMdd_HHmmss.edb` first.
- **Transparent Safety Proof in Reports:** Both JSON and Markdown/HTML reports explicitly log `AuditMode`, `OriginalModelUntouched`, `ModelModified`, `ModelSaved`, and `BackupPath`.

### 2. Zero False-Pass Evaluation Engine (`QaAuditEvaluator` — Fixes #4, #5, #6, #7)
- **Dynamic Seismic Case Discovery (Zero Hardcoded Names):** Queries ETABS `LoadCases.GetTypeOAPI_1` and `LoadPatterns.GetLoadType` to discover ALL `Quake` static seismic cases and ALL `ResponseSpectrum` cases regardless of naming (`EX/EY`, `SPECX/SPECY`, `QX/QY`, etc.), classifying X vs Y directly from Base Reactions (`FX`/`FY`). Empty drift or missing seismic tables return `NOT_EVALUATED` (never `PASS`).
- **Model-Native `Cd` & `Ie` Resolution:** Reads `Cd` and `Ie` directly from the model's `Load Pattern Definitions - Auto Seismic - *` table first (priority: `ParameterOverride` > `ModelAutoSeismicTable` > `CodePackFallback` with explicit verification warning).
- **Active Design Code Auto-Detection & Empty-Table Protection:** Reads active Concrete/Steel design codes via `DesignConcrete.GetCode` / `DesignSteel.GetCode` and `DatabaseTables.GetAvailableTables`. If structural elements exist in the model (`ConcreteColumnCount > 0`, etc.) and their design summary table is empty, marks the check **`NOT_EVALUATED`** and sets **`OverallStatus = "INCOMPLETE / NOT FULLY VERIFIED"`** (never `PASS`).
- **Honest Punching Shear `N/C` Accounting:** Separates `NotCalculated` (`N/C`) from `Passed` (`Passed`, `Failed`, `NotCalculated`, `NotCalculatedPoints`), flagging `NOT_CALCULATED` / `WARNING` / `NOT_EVALUATED` transparently.

### 3. Shear Wall Pier & Steel Frame Design Audits (Fix #9)
- Distinguishes Concrete vs Steel frames via `PropFrame.GetMaterial` + `PropMaterial.GetTypeOAPI` (`ConcreteColumnCount`, `ConcreteBeamCount`, `SteelFrameCount`, `WallCount`).
- Audits **Shear Wall Pier Design** (`Shear Wall Pier Design Summary - *`) whenever `WallCount > 0`, and **Steel Frame Design** (`Steel Frame Design Summary - *`) whenever `SteelFrameCount > 0`.

### 4. UAE / Abu Dhabi Code Pack, ASCE 7-22 Alignment & Neutral Audit Default (Fix #8)
- Added dedicated UAE code pack **`codes/uae-adibc-asce-7.json`** (`AbuDhabi`, `Dubai`, `Sharjah`, `AlAin`, `RasAlKhaimah`, `Fujairah`).
- Updated `codes/aci-318-19-asce-7-22.json` to target `ASCE 7-22` (with automatic graceful fallback to `ASCE 7-16` in `EtabsCodeApplier` on older ETABS versions) and added `AbuDhabi` / `Sharjah` presets.
- Removed silent `sbc-301-304 / Jeddah` default when auditing an external `.edb` without specifying `codePackId` (now defaults to transparent `auto-detected` model-native auditing).

### 5. Reproducible Verification, Unit Tests, CI & Real-Model Audit Sample (Fix #10)
- Extracted pure zero-COM `QaAuditEvaluator` into `EtabsAiStudio.Core` with comprehensive xUnit tests (`QaAuditEvaluatorTests.cs`) covering all 10 regression scenarios (empty tables, custom seismic names, `N/C` punching, model `Cd`, shear walls, steel frames, read-only defaults, UAE pack).
- Added **GitHub Actions CI (`.github/workflows/ci.yml`)** running `EtabsAiStudio.Core` build & pure QA unit tests on every push/PR, **`SHA256SUMS.txt`** checksum generation in `install.ps1`, and a published real ETABS 23 read-only sample audit in `docs/sample-audit/`.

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
