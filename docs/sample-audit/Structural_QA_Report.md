# Structural Engineering QA & Code Compliance Report

- **Model:** `Villa_Showcase_v2_Upgraded.EDB`
- **Audit Safety Mode:** `AnalyzeOnCopy` | **Original Model Untouched:** `YES` | **Model Modified:** `NO` | **Model Saved:** `NO`
- **ETABS Version:** `ETABS 23.2.0`
- **Code Pack:** `Saudi Building Code (SBC 301-18 Loading / SBC 304-18 Concrete)` (`Jeddah`)
- **Active ETABS Design Codes:** Concrete=`ACI 318-14`, ShearWall=`ACI 318-14`, Steel=`AISC 360-16`
- **Generated (UTC):** `2026-12-28 15:53:53`
- **Analysis Status:** `PASS`
- **Design Status:** `REVIEW REQUIRED / INCOMPLETE`
- **Overall Structural Verdict:** `ANALYSIS PASS / DESIGN REVIEW REQUIRED`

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
- **Fundamental Periods:** `T1 = 0.739 s`, `T2 = 0.660 s`, `T3 = 0.534 s` (`64` modes)
- **Cumulative Mass Participation:** `SumUX = 96.61%`, `SumUY = 95.13%`, `SumRZ = 94.09%` (Limit `>= 90%` -> **PASS**)
- **Base Shear Scaling (PASS):** `EQX = 857.07 kN` vs `RS_X = 857.07 kN` (SF=`5.1438`), `EQY = 765.40 kN` vs `RS_Y = 765.40 kN` (SF=`5.1203`)
  - *Note:* Verified dynamic base shear >= 100% of static (EQX->RS_X, EQY->RS_Y).

## 4. Base Reactions & Vertical Equilibrium
| Load Case / Combo | FX (kN) | FY (kN) | FZ (kN) |
|---|---:|---:|---:|
| `Dead` | 0.00 | 0.00 | 8186.98 |
| `Live` | 0.00 | 0.00 | 1100.73 |
| `Modal` | 1.32 | -1.51 | 0.00 |
| `SDL_FC` | 0.00 | 0.00 | 1469.68 |
| `SDL_PART` | 0.00 | 0.00 | 1100.73 |
| `SDL_WALL` | 0.00 | 0.00 | 2334.77 |
| `L_ROOF` | 0.00 | 0.00 | 184.48 |
| `EQX` | -857.07 | 0.00 | 0.00 |
| `EQY` | 0.00 | -765.40 | 0.00 |
| `WIND_X` | -164.71 | 0.00 | 0.00 |
| `WIND_Y` | 0.00 | -287.56 | 0.00 |
| `EQX_M` | -857.07 | 0.00 | 0.00 |
| `EQY_M` | 0.00 | -765.40 | 0.00 |
| `RS_X` | 857.07 | 463.43 | 0.00 |
| `RS_Y` | 461.31 | 765.40 | 0.00 |
| `ULS_1_DEAD` | 0.00 | 0.00 | 18329.02 |
| `ULS_2_GRAV` | 0.00 | 0.00 | 17563.99 |
| `ULS_3_ROOF` | 0.00 | 0.00 | 16556.11 |
| `ULS_W1_XP` | -164.71 | 0.00 | 16353.19 |
| `ULS_W1_XM` | 164.71 | 0.00 | 16353.19 |
| `ULS_W2_YP` | 0.00 | -287.56 | 16353.19 |
| `ULS_W2_YM` | 0.00 | 287.56 | 16353.19 |
| `ULS_W3_XP` | -164.71 | 0.00 | 11782.94 |
| `ULS_W3_XM` | 164.71 | 0.00 | 11782.94 |
| `ULS_W4_YP` | 0.00 | -287.56 | 11782.94 |
| `ULS_W4_YM` | 0.00 | 287.56 | 11782.94 |
| `ULS_E1_XP` | -857.07 | 0.00 | 16954.83 |
| `ULS_E3_XP` | -857.07 | 0.00 | 11089.06 |
| `ULS_E1_XM` | 857.07 | 0.00 | 16954.83 |
| `ULS_E3_XM` | 857.07 | 0.00 | 11089.06 |
| `ULS_E2_YP` | 0.00 | -765.40 | 16954.83 |
| `ULS_E4_YP` | 0.00 | -765.40 | 11089.06 |
| `ULS_E2_YM` | 0.00 | 765.40 | 16954.83 |
| `ULS_E4_YM` | 0.00 | 765.40 | 11089.06 |
| `ULS_E1M_XP` | -857.07 | 0.00 | 16954.83 |
| `ULS_E3M_XP` | -857.07 | 0.00 | 11089.06 |
| `ULS_E1M_XM` | 857.07 | 0.00 | 16954.83 |
| `ULS_E3M_XM` | 857.07 | 0.00 | 11089.06 |
| `ULS_E2M_YP` | 0.00 | -765.40 | 16954.83 |
| `ULS_E4M_YP` | 0.00 | -765.40 | 11089.06 |
| `ULS_E2M_YM` | 0.00 | 765.40 | 16954.83 |
| `ULS_E4M_YM` | 0.00 | 765.40 | 11089.06 |
| `ULS_RS1_X` | 995.46 | 693.05 | 16954.83 |
| `ULS_RS2_Y` | 718.43 | 904.43 | 16954.83 |
| `ULS_RS3_X` | 995.46 | 693.05 | 11089.06 |
| `ULS_RS4_Y` | 718.43 | 904.43 | 11089.06 |
| `SERV_D` | 0.00 | 0.00 | 13092.16 |
| `SERV_DL` | 0.00 | 0.00 | 14377.36 |
| `SERV_EX` | -599.95 | 0.00 | 13092.16 |
| `SERV_EY` | 0.00 | -535.78 | 13092.16 |
| `SERV_WX` | -74.12 | 0.00 | 14056.06 |
| `SERV_WY` | 0.00 | -129.40 | 14056.06 |
| `ENV_ULS` | 995.46 | 904.43 | 18329.02 |

## 5. Story Drifts (Inelastic = Elastic × Cd / Ie | Status: `PASS`)
- **Factors Used:** `Cd = 2.50`, `Ie = 1.00` (Source: `ModelAutoSeismicTable`)
| Story | Governing Case | Dir | Elastic Drift | Inelastic Drift | Limit | Status |
|---|---|---|---:|---:|---:|---|
| `UPPER_ROOF` | `RS_Y` | Y | 0.00094 | 0.00235 | 0.020 | PASS |
| `FIRST_ROOF` | `RS_Y` | Y | 0.00191 | 0.00478 | 0.020 | PASS |
| `GROUND_ROOF` | `RS_Y` | Y | 0.00331 | 0.00827 | 0.020 | PASS |
| `TIE_BEAMS` | `RS_Y` | Y | 0.00130 | 0.00324 | 0.020 | PASS |

## 6. Torsional Irregularity (Max / Avg Drift)
| Story | Case | Dir | Max Drift | Avg Drift | Ratio | Classification |
|---|---|---|---:|---:|---:|---|
| `UPPER_ROOF` | `EQX` | X | 0.00264 | 0.00132 | 2.00 | Extreme Irregular |
| `FIRST_ROOF` | `EQY_M` | Y | 0.00553 | 0.00394 | 1.41 | Extreme Irregular |
| `GROUND_ROOF` | `EQX` | Y | 0.00216 | 0.00057 | 3.81 | Extreme Irregular |
| `TIE_BEAMS` | `EQX_M` | Y | 0.00041 | 0.00006 | 7.21 | Extreme Irregular |

## 7. Peak Serviceability Vertical Deflections
| Story | Joint | X (m) | Y (m) | Uz (mm) |
|---|---|---:|---:|---:|
| `UPPER_ROOF` | `274` | 11.15 | -6.65 | -17.49 |
| `UPPER_ROOF` | `274` | 11.15 | -6.65 | -17.06 |
| `UPPER_ROOF` | `274` | 11.15 | -6.65 | -16.91 |
| `UPPER_ROOF` | `275` | 13.83 | -6.65 | -16.56 |
| `UPPER_ROOF` | `275` | 13.83 | -6.65 | -16.14 |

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
- Analysis/design ran on a safe working copy ('Villa_Showcase_v2_Upgraded_audit_copy.EDB'); original model remained untouched.
- Torsional irregularity detected (Max/Avg drift > 1.20) on one or more stories — verify torsional amplification factor Ax per code.
- 2 concrete column(s) failed design; after engineer approval, upsize failed columns via etabs_update_sections.
- 63 concrete beam(s) show design failures/warnings (review flexure, shear, and compatibility vs equilibrium torsion).
- Punching Shear returned N/C (Not Calculated) on ALL 188 joint(s) — NEVER treated as PASS. Verify slab design settings or check punching in CSI SAFE.
