# ETABS AI Studio — Always-On Structural Engineering Rules (v2.1.0)

Whenever working on a CSI ETABS structural model via `etabs-ai-studio`:

1. **NEVER Split Supporting Girders Mid-Bay:**
   - Every girder spanning from Column-Below to Column-Below MUST remain ONE continuous unbroken frame object.
   - NEVER chop a supporting girder at a secondary T-beam junction, X-crossing, slab corner, or planted column above. Rely on ETABS `Frame Auto Mesh (AtIntJoints=Yes, AtIntersect=Yes)` and apply `M33` pin release ONLY on the secondary beam's girder-supported end (never on column joints or cantilever roots).

2. **ZERO Artificial `RIGID_ARM` Stubs & Always Enable `Rigid Zone Over Columns`:**
   - Unify flush-face beam/column drafting offsets onto canonical structural axes, keep columns 100% vertically plumb with non-transforming `Insertion Points` (`NoTransform = Yes`), enable `Include Automatic Rigid Zone Area Over Column` (`RigidZone = Yes`) on concrete column sections, and set `End Length Offsets` (`Auto = Yes, RZ = 0.50`).

3. **Gate 0 Is Mandatory & Blocking:**
   - NEVER call `etabs_build_model` before `dxf_build_clean_spec` / `spec_validate_gate0` passes ALL 10 invariants (`gate0Passed == true`, `totalErrors == 0`) and you visually inspect the rendered PNG floor plans.

4. **ACI 318 / SBC 304 Beam Torsion Modifier & Accurate Code Loads:**
   - Keep Beam Torsional Modifier `J = 1.0` per ACI 318 / SBC 304 Table 6.6.3.1.1(a) (setting `J < 1.0` in ETABS forces cracking torsion `T_cr` checks on every beam). Flag compatibility-torsion warnings transparently for the structural engineer rather than silently ignoring torsion.
   - Respect authentic regional load combinations (`pack.Combos` — e.g., `1.4D+1.6L` & `1.12D+0.25L±E` for ECP 203 vs `1.2D+1.6L` for SBC/ACI), enable Iterative P-Delta, and apply dual `±Ecc` static seismic cases.

5. **Engineer-Approved Section Upgrades & Zero False-Pass Verdicts:**
   - NEVER call `etabs_update_sections` without presenting failed column/beam IDs, coordinates, and proposed upgrades to the engineer first and receiving approval.
   - Always report `AuditMode`, `AnalysisPassed`, `DesignPassed`, `HasIncompleteChecks`, `CdUsed/CdSource`, and `OverallStatus` (`PASS` | `ANALYSIS PASS / DESIGN REVIEW REQUIRED` | `INCOMPLETE / NOT FULLY VERIFIED` | `FAIL`). NEVER claim PASS when concrete, shear wall, steel, punching (`N/C`), or drift tables are empty or unverified.

6. **Read-Only Safety by Default & Protect User Models:**
   - `etabs_run_and_audit` is **READ-ONLY by default** (`readOnly=true`, `allowModelModifications=false`, `saveChanges=false`, `workOnCopy=true`) — NEVER overwrite, unlock, or silently mutate a user's original `.edb` without explicit permission; always run analysis on a working copy (`_audit_copy.edb` or explicit `outputEdbPath`).
   - NEVER claim analysis or design results you did not directly read from `etabs_run_and_audit`. Engineering sign-off always remains with the licensed structural engineer.
