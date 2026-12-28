# Structural Engineering QA & Code Compliance Report

- **Model:** `Villa_Showcase_v2_Upgraded.EDB`
- **Audit Safety Mode:** `ReadOnly` | **Original Model Untouched:** `YES` | **Model Modified:** `NO` | **Model Saved:** `NO`
- **ETABS Version:** `ETABS 23.2.0`
- **Code Pack:** `Model-Native (No Code Pack Specified)` (`Unspecified`)
- **Active ETABS Design Codes:** Concrete=`ACI 318-14`, ShearWall=`ACI 318-14`, Steel=`AISC 360-16`
- **Generated (UTC):** `2026-12-28 15:52:06`
- **Analysis Status:** `INCOMPLETE`
- **Design Status:** `REVIEW REQUIRED / INCOMPLETE`
- **Overall Structural Verdict:** `INCOMPLETE / NOT FULLY VERIFIED`

## 1. Model Geometry, Stiffness & Continuity Integrity
| Metric | Value | Status |
|---|---:|---|
| Stories / Conc Cols / Conc Beams / Steel Frames / Slabs / Walls / Openings | 4 / 137 (137 tot) / 212 (212 tot) / 0 / 182 / 0 / 4 | INFO |
| Artificial `RIGID_ARM` Stubs | 0 | PASS |
| Micro-Beam Fragments (< 0.70 m) | 0 | PASS |
| Rigid Zone Over Columns | Enabled (Yes) | PASS |
| Frame Auto Mesh (AtIntJoints & AtIntersect) | Enabled (Yes) | PASS |
| Iterative P-Delta Analysis | Enabled (Yes) | PASS |
| End Length Offsets Rigid Zone Factor | 0.50 | PASS |
| ETABS Analysis Warnings / Errors | 0 | PASS |

## 3. Modal & Seismic Verification
- **Fundamental Periods:** `T1 = 0.000 s`, `T2 = 0.000 s`, `T3 = 0.000 s` (`0` modes)
- **Cumulative Mass Participation:** `SumUX = 0.00%`, `SumUY = 0.00%`, `SumRZ = 0.00%` (Limit `>= 90%` -> **NOT_EVALUATED**)
- **Base Shear Scaling (NOT_EVALUATED):** `Static-X = 0.00 kN` vs `RS-X = 0.00 kN` (SF=`0.0000`), `Static-Y = 0.00 kN` vs `RS-Y = 0.00 kN` (SF=`0.0000`)
  - *Note:* No seismic base reactions (static Quake or Response Spectrum) found in Base Reactions table.

## 5. Story Drifts (Inelastic = Elastic × Cd / Ie | Status: `NOT_EVALUATED`)
- **Factors Used:** `Cd = 2.50`, `Ie = 1.00` (Source: `ModelAutoSeismicTable`)
- *No matching seismic story drift rows found — check status: `NOT_EVALUATED`.*

## 9. Structural Design Summary (Concrete, Shear Walls, Steel & Punching)
| Discipline | Code | Evaluated / Expected | Passed | Failed | N/C | Status |
|---|---|---:|---:|---:|---:|---|
| Concrete Columns | `ACI 318-14` | 137 / 137 | 135 | 2 | 0 | **FAIL** |
| Concrete Beams | `ACI 318-14` | 212 / 212 | 149 | 63 | 0 | **FAIL** |
| Shear Wall Piers | `ACI 318-14` | 0 / 0 | 0 | 0 | 0 | **NOT_APPLICABLE** |
| Steel Frames | `AISC 360-16` | 0 / 0 | 0 | 0 | 0 | **NOT_APPLICABLE** |
| Punching Shear | Slab-Column | 188 | 0 | 0 | 188 | **NOT_CALCULATED** (max 0.00) |

### Concrete Columns Requiring Section Upgrade
| Story | Member | Section | Location | Combo | Message |
|---|---|---|---|---|---|
| `GROUND_ROOF` | `GROUND_ROOF_C15` | `C20x80` | (7.15,-9.72) | `ULS_E1M_XP` | Reinforcing required exceeds maximum allowed |
| `TIE_BEAMS` | `TIE_BEAMS_C22` | `C20x80` | (-6.60,-4.01) | `ULS_E2M_YP` | Reinforcing required exceeds maximum allowed |

### Concrete Beams Requiring Review (Top 25)
| Story | Member | Section | Location | Combo | Message |
|---|---|---|---|---|---|
| `UPPER_ROOF` | `UPPER_ROOF_B1` | `B20x60` | (-4.80,-9.72)->(0.25,-9.72) | `ULS_E1_XP` | Shear stress due to shear force and torsion together exceeds maximum allowed. |
| `UPPER_ROOF` | `UPPER_ROOF_B6` | `B20x60` | (-2.50,-2.65)->(2.55,-2.65) | `ULS_1_DEAD` | Shear stress due to shear force and torsion together exceeds maximum allowed. |
| `UPPER_ROOF` | `UPPER_ROOF_B22` | `B20x60` | (-2.50,-2.65)->(-2.50,2.65) | `ULS_E1_XP` | Shear stress due to shear force and torsion together exceeds maximum allowed. |
| `UPPER_ROOF` | `UPPER_ROOF_B31` | `B20x60` | (13.83,-2.65)->(13.83,-0.75) | `ULS_1_DEAD` | Shear stress due to shear force and torsion together exceeds maximum allowed. |
| `UPPER_ROOF` | `UPPER_ROOF_B33` | `B20x60` | (16.43,-3.98)->(16.43,2.65) | `ULS_1_DEAD` | Shear stress due to shear force and torsion together exceeds maximum allowed. |
| `UPPER_ROOF` | `UPPER_ROOF_B4` | `B20x60` | (-2.50,-5.52)->(7.15,-5.52) | `ULS_1_DEAD` | Shear stress due to shear force and torsion together exceeds maximum allowed. |
| `UPPER_ROOF` | `UPPER_ROOF_B24` | `B20x60` | (0.25,-9.72)->(0.25,-5.52) | `ULS_E1_XP` | Shear stress due to shear force and torsion together exceeds maximum allowed. |
| `UPPER_ROOF` | `UPPER_ROOF_B27` | `B20x60` | (7.15,-6.65)->(7.15,-2.65) | `ULS_E3_XP` | Shear stress due to shear force and torsion together exceeds maximum allowed. |
| `UPPER_ROOF` | `UPPER_ROOF_B29` | `B20x60` | (11.15,-6.65)->(11.15,2.65) | `ULS_E1_XP` | Shear stress due to shear force and torsion together exceeds maximum allowed. |
| `UPPER_ROOF` | `UPPER_ROOF_B30` | `B20x60` | (13.83,-6.65)->(13.83,-2.65) | `ULS_E4M_YM` | Shear stress due to shear force and torsion together exceeds maximum allowed. |
| `UPPER_ROOF` | `UPPER_ROOF_B32` | `B20x60` | (16.43,-6.65)->(16.43,-3.98) | `ULS_E4M_YM` | Shear stress due to shear force and torsion together exceeds maximum allowed. |
| `FIRST_ROOF` | `FIRST_ROOF_B4` | `B20x60` | (-4.80,-9.72)->(0.25,-9.72) | `ULS_E4M_YP` | Shear stress due to shear force and torsion together exceeds maximum allowed. |
| `FIRST_ROOF` | `FIRST_ROOF_B8` | `B20x60` | (-6.60,-5.52)->(-2.50,-5.52) | `ULS_RS1_X` | Shear stress due to shear force and torsion together exceeds maximum allowed. |
| `FIRST_ROOF` | `FIRST_ROOF_B11` | `B20x60` | (-2.50,-2.65)->(2.55,-2.65) | `ULS_W2_YM` | Shear stress due to shear force and torsion together exceeds maximum allowed. |
| `FIRST_ROOF` | `FIRST_ROOF_B22` | `B20x60` | (2.55,2.65)->(7.15,2.65) | `ULS_E3_XM` | Shear stress due to shear force and torsion together exceeds maximum allowed. |
| `FIRST_ROOF` | `FIRST_ROOF_B23` | `B20x60` | (7.15,2.65)->(11.15,2.65) | `ULS_E2M_YM` | Shear stress due to shear force and torsion together exceeds maximum allowed. |
| `FIRST_ROOF` | `FIRST_ROOF_B26` | `B20x60` | (-6.60,-4.01)->(-6.60,0.55) | `ULS_E2M_YM` | Shear stress due to shear force and torsion together exceeds maximum allowed. |
| `FIRST_ROOF` | `FIRST_ROOF_B27` | `B20x60` | (-4.80,-9.72)->(-4.80,-5.52) | `ULS_E4M_YM` | Shear stress due to shear force and torsion together exceeds maximum allowed. |
| `FIRST_ROOF` | `FIRST_ROOF_B29` | `B20x60` | (-2.50,-2.65)->(-2.50,2.65) | `ULS_1_DEAD` | Shear stress due to shear force and torsion together exceeds maximum allowed. |
| `FIRST_ROOF` | `FIRST_ROOF_B34` | `B20x60` | (2.55,-2.65)->(2.55,2.65) | `ULS_E1_XP` | Shear stress due to shear force and torsion together exceeds maximum allowed. |
| `FIRST_ROOF` | `FIRST_ROOF_B36` | `B20x60` | (7.15,-9.72)->(7.15,-2.65) | `ULS_E1_XP` | Shear stress due to shear force and torsion together exceeds maximum allowed. |
| `FIRST_ROOF` | `FIRST_ROOF_B38` | `B20x60` | (7.15,-0.75)->(7.15,2.65) | `ULS_E1_XP` | Shear stress due to shear force and torsion together exceeds maximum allowed. |
| `FIRST_ROOF` | `FIRST_ROOF_B3` | `B20x60` | (9.45,-11.14)->(16.43,-11.14) | `ULS_1_DEAD` | Shear stress due to shear force and torsion together exceeds maximum allowed. |
| `FIRST_ROOF` | `FIRST_ROOF_B6` | `HB80x40` | (7.15,-7.18)->(11.15,-7.18) | `ULS_RS1_X` | Shear stress due to shear force and torsion together exceeds maximum allowed. |
| `FIRST_ROOF` | `FIRST_ROOF_B7` | `B20x60` | (11.15,-7.18)->(16.43,-7.18) | `ULS_1_DEAD` | Shear stress due to shear force and torsion together exceeds maximum allowed. |

- **Punching Shear N/C (Not Calculated) Joints (188):** `UPPER_ROOF/242, UPPER_ROOF/243, UPPER_ROOF/244, UPPER_ROOF/245, UPPER_ROOF/246, UPPER_ROOF/247, UPPER_ROOF/248, UPPER_ROOF/258, UPPER_ROOF/249, UPPER_ROOF/252, UPPER_ROOF/253, UPPER_ROOF/254, UPPER_ROOF/241, UPPER_ROOF/257, UPPER_ROOF/261, UPPER_ROOF/262, UPPER_ROOF/263, UPPER_ROOF/264, UPPER_ROOF/250, UPPER_ROOF/251`

## 10. Engineering Recommendations
- Audit executed in strict READ-ONLY mode (original .edb was never unlocked, modified, or saved).
- No codePackId/city was specified; audit used model-native settings with international fallback limits. Pass codePackId and city (e.g., uae-adibc-asce-7/AbuDhabi, sbc-301-304/Riyadh, ecp-203-201/Cairo) for jurisdiction-specific verification.
- Modal Participating Mass Ratios table is empty — analysis results are missing or cleared. Re-run with runAnalysisAndDesign=true (on a safe working copy) to populate analysis results.
- Seismic base shear scaling NOT EVALUATED: No seismic base reactions (static Quake or Response Spectrum) found in Base Reactions table.
- Story Drifts NOT EVALUATED: no seismic story drift rows matched discovered lateral cases.
- 2 concrete column(s) failed design; after engineer approval, upsize failed columns via etabs_update_sections.
- 63 concrete beam(s) show design failures/warnings (review flexure, shear, and compatibility vs equilibrium torsion).
- Punching Shear returned N/C (Not Calculated) on ALL 188 joint(s) — NEVER treated as PASS. Verify slab design settings or check punching in CSI SAFE.
