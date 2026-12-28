---
name: etabs-structural-workflow
description: End-to-end structural engineering workflow for CSI ETABS 20-23 via the etabs-ai-studio MCP server (v2.1.0) — automatic DXF topology cleaning, Gate 0 verification, visual plan auditing, Rigid Zone Over Columns, Frame Auto Mesh, P-Delta, UAE/SBC/ACI/ECP code loading, read-only-safe zero-false-pass QA auditing (Concrete, Shear Walls, Steel, Punching N/C, dynamic seismic cases & model Cd/Ie), engineer-approved section upgrades, and live build-events/1 replay. Use whenever a user asks to build, fix, load, analyze, design, upgrade, or audit a CSI ETABS structural model.
---

# ETABS AI Studio (v2.1.0) — 4-Stage Structural Engineering Workflow

Whenever a user asks to build an ETABS model from CAD DXF files, fix broken beams/intersections, apply building-code loads, upgrade failed sections, or audit an existing `.edb` model, execute these 4 stages strictly in order using the 10 `etabs-ai-studio` MCP tools.

## Stage 1 — Environment & DXF Discovery
1. Call `etabs_status` to confirm CSI ETABS (`20/21/22/23`) is installed and inspect available code packs (`uae-adibc-asce-7`, `sbc-301-304`, `aci-318-19-asce-7-22`, `ecp-203-201`).
2. Call `dxf_inspect_layers` on every story DXF provided by the user.
3. Verify with the user (or confirm from prompt):
   - Story order (bottom to top), exact story heights (m), and any per-story live/SDL load overrides (`liveLoadKnM2`, `floorCoverKnM2`, `partitionsKnM2`),
   - Concrete cube/cylinder grade (`fcu` / `f'c`) and rebar grade (`fy`),
   - Building code pack & city hazard preset (e.g., `sbc-301-304` + `Jeddah` / `Riyadh` / `Madinah`, or `ecp-203-201` + `Cairo`),
   - Any non-standard DXF layer overrides or optional `eventLogPath` for live `build-events/1` replay recording.

## Stage 2 — Algorithmic Topology Cleaning, Gate 0 & Visual Inspection (BLOCKING)
1. Call `dxf_build_clean_spec` with all story inputs and options.
2. **Gate 0 is Mandatory & Blocking:** Verify `gate0Passed == true` (`totalErrors == 0`) across all 10 invariants:
   - `CHK01`: Vertical column plumbness (`<= 2 mm` across stories)
   - `CHK02`: Zero unconnected columns
   - `CHK03`: Every planted column seated dead-center on a transfer beam
   - `CHK04`: Zero unintended free beam ends
   - `CHK05`: Zero artificial `RIGID_ARM` stubs
   - `CHK06`: Zero micro-beam fragments (`< 0.80 m`)
   - `CHK07`: Zero overlapping parallel duplicate beams (`< 0.60 m`)
   - `CHK08`: Zero collinear beam-to-beam jogs (`0.01..0.42 m`)
   - `CHK09`: Zero mid-bay girder splits (every supporting girder stays **1 continuous span** from column-below to column-below — NEVER cut when carrying a secondary beam!)
   - `CHK10`: Slab boundaries aligned onto beam centerlines with area conservation
3. **Visual Verification:** Inspect EVERY rendered PNG in `renderedPlanImages` using your image-reading tool before calling `etabs_build_model`. Confirm clean straight axes, unbroken girders, planted column seating, and proper secondary T-joint `M33` release markers.

## Stage 3 — Clean ETABS Build & Building-Code Loading
1. Call `etabs_build_model` with the Gate-0-verified `specPath` and target `outputEdbPath` (and optional `eventLogPath`).
   - Automatically enables **`Include Automatic Rigid Zone Area Over Column` (`RigidZone = Yes`)** on concrete column sections,
   - Applies **`End Length Offsets` (`Auto = Yes, RigidZoneFactor = 0.50`)**,
   - Preserves CAD flush column faces via **`Insertion Point` (`NoTransform = Yes`)**,
   - Preserves continuous unbroken beams with explicit **`Frame Auto Mesh` (`AtIntJoints=Yes, AtIntersect=Yes`)** + `M33` pin releases ONLY at pure secondary-to-girder T-junctions,
   - Models explicit **Slab Openings (`Opening = True`)**, configurable ribbed/waffle geometry (`Ribs`), `Floor Auto Mesh (Auto Cookie Cut, 0.80 m)`, `Wall Auto Mesh (0.80 m)`, and fixed base restraints.
2. Call `etabs_apply_code_loads` to apply gravity slab loads (respecting per-story overrides), exact full/partial exterior wall & parapet line loads, Mass Source, **Iterative P-Delta**, dual `±Ecc` Auto Seismic (`EQX/EQX_M/EQY/EQY_M`), Response Spectrum (`RS_X/RS_Y`), Modal (`64` modes), Auto Wind (`WIND_X/WIND_Y`), Concrete Design Preferences, and authentic code-pack ULS/SLS/Envelope combinations (`SBC`, `ACI`, or `ECP 203`).

## Stage 4 — Safe Read-Only QA Audit, Opt-In Analysis on Copy, Approved Upgrades & Report
1. Call `etabs_run_and_audit` (works on BOTH newly built models AND any engineer's existing `.edb` model — **READ-ONLY safe by default!**):
   - **Read-Only Default (`readOnly=true`, `runAnalysisAndDesign=false`):** Never unlocks, modifies, or saves the original `.edb`.
   - **Safe Analysis Execution (`runAnalysisAndDesign=true`, `workOnCopy=true`):** Automatically copies the input `.edb` to `<name>_audit_copy.edb` (or `outputEdbPath`) so the engineer's original model remains 100% untouched. Opt-in `allowModelModifications=true` is strictly required before escalating Modal modes or scaling RS cases.
   - **Zero False-Pass Auditing:** Auto-discovers ANY static seismic (`Quake`) and `ResponseSpectrum` case names by ETABS type, reads `Cd` and `Ie` directly from the model's Auto Seismic table (or `cdOverride`/`ieOverride`), reads active Concrete / Steel / Shear Wall design codes directly from ETABS, tracks Punching Shear `N/C` separately from `Passed`, and NEVER marks empty tables as `PASS` (`OverallStatus = PASS | ANALYSIS PASS / DESIGN REVIEW REQUIRED | INCOMPLETE / NOT FULLY VERIFIED | FAIL`).
2. **Optional Engineer-Approved Section Upgrade (`etabs_update_sections`):**
   - If columns or beams fail design, present exact failed frame IDs, coordinates, governing combos, and proposed section upgrades to the engineer.
   - ONLY after engineer approval, call `etabs_update_sections` (saves safely to a new `.edb` if desired, auto-enables `RigidZone=Yes` + code modifiers, and logs `modified` events), then re-run `etabs_run_and_audit` to verify improvement.
3. Call `etabs_generate_report` to produce both `Structural_QA_Report.md` and printable `Structural_QA_Report.html` (with embedded verified floor plan wireframes and privacy-safe filenames).
4. Optional Editorial Replay Video: When `eventLogPath` was recorded, render a 1920x1080 data-driven multi-agent showcase film directly from the real `.events.jsonl` log using `replay/make_etabs_film.py`.
