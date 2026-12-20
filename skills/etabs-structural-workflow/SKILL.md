---
name: etabs-structural-workflow
description: End-to-end structural engineering workflow for CSI ETABS 20-23 via the etabs-ai-studio MCP server — automatic DXF topology cleaning, Gate 0 verification, visual plan auditing, Rigid Zone Over Columns, SBC/ACI/ECP code loading, seismic scaling, and 10-point QA reporting. Use whenever a user asks to build, fix, load, analyze, design, or audit a CSI ETABS structural model.
---

# ETABS AI Studio — 4-Stage Structural Engineering Workflow

Whenever a user asks to build an ETABS model from CAD DXF files, fix broken beams/intersections, apply building-code loads, or audit an existing `.edb` model, execute these 4 stages strictly in order using the `etabs-ai-studio` MCP tools.

## Stage 1 — Environment & DXF Discovery
1. Call `etabs_status` to confirm CSI ETABS (`20/21/22/23`) is installed and inspect available code packs (`sbc-301-304`, `aci-318-19-asce-7-22`, `ecp-203-201`).
2. Call `dxf_inspect_layers` on every story DXF provided by the user.
3. Verify with the user (or confirm from prompt):
   - Story order (bottom to top) and exact story heights (m),
   - Concrete cube/cylinder grade (`fcu` / `f'c`) and rebar grade (`fy`),
   - Building code pack & city hazard preset (e.g., `sbc-301-304` + `Jeddah` / `Riyadh` / `Madinah`),
   - Any non-standard DXF layer overrides.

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
1. Call `etabs_build_model` with the Gate-0-verified `specPath` and target `outputEdbPath`.
   - Automatically enables **`Include Automatic Rigid Zone Area Over Column` (`RigidZone = Yes`)** on concrete column sections,
   - Applies **`End Length Offsets` (`Auto = Yes, RigidZoneFactor = 0.50`)**,
   - Preserves CAD flush column faces via **`Insertion Point` (`NoTransform = Yes`)**,
   - Preserves continuous unbroken beams with `Frame Auto Mesh (AtIntJoints=Yes, AtIntersect=Yes)` + `M33` pin releases ONLY at pure secondary-to-girder T-junctions,
   - Applies `Floor Auto Mesh (Auto Cookie Cut, 0.80 m)` and fixed base restraints.
2. Call `etabs_apply_code_loads` to apply gravity slab loads, exact full/partial exterior wall & parapet line loads, Mass Source, Auto Seismic (`EQX/EQY`), Response Spectrum (`RS_X/RS_Y`), Modal (`64` modes), Auto Wind (`WIND_X/WIND_Y`), Concrete Design Preferences, and full ULS/SLS/Envelope combinations.

## Stage 4 — Analysis, Auto-Scaling, 10-Point QA Audit & Deliverable Report
1. Call `etabs_run_and_audit` (works on BOTH newly built models AND any engineer's existing `.edb` model!).
   - Automatically escalates Modal modes up to `96` if cumulative mass participation `< 90%`,
   - Automatically scales `RS_X` & `RS_Y` to `100%` of static base shear (`EQX/EQY`) per SBC 301 / ASCE 7,
   - Runs Final Analysis + Concrete Frame Design (`ACI 318-14 / 318-19`),
   - Audits all 10 criteria: geometry integrity, analysis warnings/errors, modal participation, vertical equilibrium, seismic scaling, story drifts, torsional irregularity, peak service deflections, and beam/column design pass rates.
2. Call `etabs_generate_report` to produce both `Structural_QA_Report.md` and printable `Structural_QA_Report.html` (with embedded verified floor plan wireframes).
3. Present exact verified numbers to the user with clickable file links, highlight any unsafe columns/beams with exact coordinates and recommended section upgrades, and NEVER modify sections without user approval.
