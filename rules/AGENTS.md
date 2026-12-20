# ETABS AI Studio — Always-On Structural Engineering Rules

Whenever working on a CSI ETABS structural model via `etabs-ai-studio`:

1. **NEVER Split Supporting Girders Mid-Bay:**
   - Every girder spanning from Column-Below to Column-Below MUST remain ONE continuous unbroken frame object.
   - NEVER chop a supporting girder at a secondary T-beam junction, X-crossing, slab corner, or planted column above. Rely on ETABS `Frame Auto Mesh (AtIntJoints=Yes, AtIntersect=Yes)` and apply `M33` pin release ONLY on the secondary beam's girder-supported end (never on column joints or cantilever roots).

2. **ZERO Artificial `RIGID_ARM` Stubs & Always Enable `Rigid Zone Over Columns`:**
   - Unify flush-face beam/column drafting offsets onto canonical structural axes, keep columns 100% vertically plumb with non-transforming `Insertion Points` (`NoTransform = Yes`), enable `Include Automatic Rigid Zone Area Over Column` (`RigidZone = Yes`) on concrete column sections, and set `End Length Offsets` (`Auto = Yes, RZ = 0.50`).

3. **Gate 0 Is Mandatory & Blocking:**
   - NEVER call `etabs_build_model` before `dxf_build_clean_spec` / `spec_validate_gate0` passes ALL 10 invariants (`gate0Passed == true`, `totalErrors == 0`) and you visually inspect the rendered PNG floor plans.

4. **ACI 318 / SBC 304 Beam Torsion Modifier Rule:**
   - Keep Beam Torsional Modifier `J = 1.0` per ACI 318 / SBC 304 Table 6.6.3.1.1(a) (setting `J < 1.0` in ETABS forces cracking torsion `T_cr` checks on every beam). Flag compatibility-torsion warnings transparently for the structural engineer rather than silently ignoring torsion.

5. **Protect User Models & Report Verified Facts Only:**
   - NEVER overwrite a user's open `.edb` without explicit permission; save to a new output path when in doubt.
   - NEVER claim analysis or design results you did not directly read from `etabs_run_and_audit`. Engineering sign-off always remains with the licensed structural engineer.
