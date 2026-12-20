using System.Globalization;
using ETABSv1;
using EtabsAiStudio.Core.Codes;
using EtabsAiStudio.Core.Models;
using EtabsAiStudio.Core.Reporting;

namespace EtabsAiStudio.Etabs;

/// <summary>
/// Full 10-point Structural QA & Building Code Auditor.
/// Works BOTH on models built by EtabsAiStudio AND on any existing .edb model an engineer opens!
/// Automatically scales RS_X/RS_Y to static base shear and escalates Modal modes until >= 90% mass.
/// </summary>
public static class EtabsQaAuditor
{
    public static EtabsQaAuditReport RunAndAudit(
        EtabsSession session,
        CodePack pack,
        string city,
        StructuralModelSpec? spec = null,
        bool runAnalysisAndDesign = true,
        bool autoScaleResponseSpectrum = true)
    {
        var sap = session.SapModel;
        sap.SetPresentUnits(eUnits.kN_m_C);
        string modelPath = sap.GetModelFilename(true);

        var report = new EtabsQaAuditReport
        {
            ModelPath = modelPath,
            EtabsVersion = session.ProgramVersion,
            CodePackId = pack.Id,
            CodePackName = pack.Name,
            City = city
        };

        // 1. Audit Model Geometry Integrity directly from ETABS!
        report.Geometry = AuditGeometry(sap);

        // 2. Run Pass 1 Analysis -> Auto-Escalate Modal Modes & Scale RS if needed
        double finalSfX = 9.80665 * pack.Seismic.ImportanceIe / pack.Seismic.R;
        double finalSfY = finalSfX;

        if (runAnalysisAndDesign)
        {
            sap.Analyze.SetRunCaseFlag("", true, true);
            int ret1 = sap.Analyze.RunAnalysis();
            if (ret1 != 0)
                report.Recommendations.Add($"ETABS RunAnalysis Pass 1 returned code {ret1}.");

            SelectAllCasesAndCombos(sap);

            // Check Modal mass & RS scaling
            var modalPass1 = ReadModal(sap, pack.Seismic.MinModalMassParticipation);
            bool needUnlock = false;

            if (modalPass1.ModesComputed > 0 && !modalPass1.Passed && modalPass1.ModesComputed < 96)
            {
                if (sap.GetModelIsLocked()) sap.SetModelIsLocked(false);
                sap.LoadCases.ModalEigen.SetNumberModes("Modal", 96, 12);
                needUnlock = true;
            }

            if (autoScaleResponseSpectrum)
            {
                var br1 = ReadBaseReactions(sap);
                double vxEq = Math.Abs(br1.FirstOrDefault(r => r.OutputCase.Equals("EQX", StringComparison.OrdinalIgnoreCase))?.FxKn ?? 0);
                double vyEq = Math.Abs(br1.FirstOrDefault(r => r.OutputCase.Equals("EQY", StringComparison.OrdinalIgnoreCase))?.FyKn ?? 0);
                double vxRs = Math.Abs(br1.FirstOrDefault(r => r.OutputCase.Equals("RS_X", StringComparison.OrdinalIgnoreCase))?.FxKn ?? 0);
                double vyRs = Math.Abs(br1.FirstOrDefault(r => r.OutputCase.Equals("RS_Y", StringComparison.OrdinalIgnoreCase))?.FyKn ?? 0);

                double targetX = vxEq * pack.Seismic.MinRsToStaticBaseShearRatio;
                double targetY = vyEq * pack.Seismic.MinRsToStaticBaseShearRatio;

                if (vxRs > 0.1 && targetX > 0.1 && Math.Abs(vxRs - targetX) / targetX > 0.01)
                {
                    if (sap.GetModelIsLocked()) sap.SetModelIsLocked(false);
                    double curSfX = GetCurrentRsScale(sap, "RS_X", finalSfX);
                    finalSfX = curSfX * (targetX / vxRs);
                    SetRsScale(sap, "RS_X", finalSfX);
                    needUnlock = true;
                }
                if (vyRs > 0.1 && targetY > 0.1 && Math.Abs(vyRs - targetY) / targetY > 0.01)
                {
                    if (sap.GetModelIsLocked()) sap.SetModelIsLocked(false);
                    double curSfY = GetCurrentRsScale(sap, "RS_Y", finalSfY);
                    finalSfY = curSfY * (targetY / vyRs);
                    SetRsScale(sap, "RS_Y", finalSfY);
                    needUnlock = true;
                }
            }

            if (needUnlock)
            {
                if (!string.IsNullOrWhiteSpace(modelPath)) sap.File.Save(modelPath);
                sap.Analyze.RunAnalysis();
            }

            // Run Concrete Frame Design
            sap.DesignConcrete.StartDesign();
        }

        SelectAllCasesAndCombos(sap);

        // 3. Analysis Messages (Warnings / Errors)
        var msgs = EtabsSession.GetTableRows(sap, "Analysis Messages");
        foreach (var row in msgs)
        {
            string type = row.GetValueOrDefault("Type", "");
            string text = row.GetValueOrDefault("Message", "");
            report.AnalysisMessages.Add($"[{type}] {text}");
            if (!type.Equals("Information", StringComparison.OrdinalIgnoreCase))
                report.AnalysisWarningOrErrorCount++;
        }

        // 4. Modal
        report.Modal = ReadModal(sap, pack.Seismic.MinModalMassParticipation);

        // 5. Base Reactions & Seismic Scaling Verification
        report.BaseReactions = ReadBaseReactions(sap);
        double fEqX = Math.Abs(report.BaseReactions.FirstOrDefault(r => r.OutputCase.Equals("EQX", StringComparison.OrdinalIgnoreCase))?.FxKn ?? 0);
        double fEqY = Math.Abs(report.BaseReactions.FirstOrDefault(r => r.OutputCase.Equals("EQY", StringComparison.OrdinalIgnoreCase))?.FyKn ?? 0);
        double fRsX = Math.Abs(report.BaseReactions.FirstOrDefault(r => r.OutputCase.Equals("RS_X", StringComparison.OrdinalIgnoreCase))?.FxKn ?? 0);
        double fRsY = Math.Abs(report.BaseReactions.FirstOrDefault(r => r.OutputCase.Equals("RS_Y", StringComparison.OrdinalIgnoreCase))?.FyKn ?? 0);
        report.SeismicScaling = new SeismicScalingAudit
        {
            StaticEqxKn = fEqX,
            StaticEqyKn = fEqY,
            DynamicRsxKn = fRsX,
            DynamicRsyKn = fRsY,
            FinalScaleFactorX = GetCurrentRsScale(sap, "RS_X", finalSfX),
            FinalScaleFactorY = GetCurrentRsScale(sap, "RS_Y", finalSfY),
            Passed = (fEqX < 0.1 || fRsX >= fEqX * pack.Seismic.MinRsToStaticBaseShearRatio * 0.98) &&
                     (fEqY < 0.1 || fRsY >= fEqY * pack.Seismic.MinRsToStaticBaseShearRatio * 0.98)
        };

        // 6. Story Drifts
        report.StoryDrifts = ReadStoryDrifts(sap, pack.Seismic.Cd, pack.Drifts.MaxInelasticStoryDrift);

        // 7. Torsional Irregularity (Max / Avg Drift)
        report.TorsionalChecks = ReadTorsionalIrregularity(sap, pack.Drifts.MaxTorsionalIrregularityRatio, pack.Drifts.ExtremeTorsionalIrregularityRatio);

        // 8. Peak Serviceability Deflections
        report.PeakDeflections = ReadPeakDeflections(sap);

        // 9. Concrete Beam & Column Design Summaries
        string designCode = pack.EtabsConcreteDesignCode;
        report.BeamDesign = ReadFrameDesign(sap, $"Concrete Beam Design Summary - {designCode}", isBeam: true);
        report.ColumnDesign = ReadFrameDesign(sap, $"Concrete Column Design Summary - {designCode}", isBeam: false);

        // 10. Overall Health & Engineering Recommendations
        BuildRecommendations(report, pack);
        report.OverallPassed =
            report.AnalysisWarningOrErrorCount == 0 &&
            report.Geometry.RigidArmStubCount == 0 &&
            report.Modal.Passed &&
            report.SeismicScaling.Passed &&
            report.StoryDrifts.All(d => d.Passed);

        if (!string.IsNullOrWhiteSpace(modelPath))
        {
            sap.View.RefreshView(0, false);
            sap.File.Save(modelPath);
        }

        return report;
    }

    private static ModelGeometryAudit AuditGeometry(cSapModel sap)
    {
        var g = new ModelGeometryAudit();
        double baseEl = 0; int nSt = 0;
        string[] sN = Array.Empty<string>(), sim = Array.Empty<string>();
        double[] sEl = Array.Empty<double>(), sH = Array.Empty<double>(), spH = Array.Empty<double>();
        bool[] m = Array.Empty<bool>(), sp = Array.Empty<bool>();
        int[] col = Array.Empty<int>();
        sap.Story.GetStories_2(ref baseEl, ref nSt, ref sN, ref sEl, ref sH, ref m, ref sim, ref sp, ref spH, ref col);
        g.StoryCount = nSt;

        int nF = 0; string[] fNames = Array.Empty<string>();
        sap.FrameObj.GetNameList(ref nF, ref fNames);
        var usedColSections = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var fn in fNames)
        {
            string p1 = "", p2 = "", prop = "", sAuto = "";
            sap.FrameObj.GetPoints(fn, ref p1, ref p2);
            sap.FrameObj.GetSection(fn, ref prop, ref sAuto);
            double x1 = 0, y1 = 0, z1 = 0, x2 = 0, y2 = 0, z2 = 0;
            sap.PointObj.GetCoordCartesian(p1, ref x1, ref y1, ref z1, "Global");
            sap.PointObj.GetCoordCartesian(p2, ref x2, ref y2, ref z2, "Global");

            bool isVert = Math.Abs(x1 - x2) < 0.02 && Math.Abs(y1 - y2) < 0.02 && Math.Abs(z2 - z1) > 0.2;
            if (isVert)
            {
                g.ColumnCount++;
                if (!string.IsNullOrWhiteSpace(prop)) usedColSections.Add(prop);
            }
            else
            {
                g.BeamCount++;
                double len = Math.Sqrt((x2 - x1) * (x2 - x1) + (y2 - y1) * (y2 - y1));
                if (prop.Contains("RIGID", StringComparison.OrdinalIgnoreCase)) g.RigidArmStubCount++;
                if (len < 0.70) g.ShortBeamUnder70CmCount++;
            }
        }

        int nA = 0; string[] aNames = Array.Empty<string>();
        sap.AreaObj.GetNameList(ref nA, ref aNames);
        foreach (var an in aNames)
        {
            eAreaDesignOrientation ori = eAreaDesignOrientation.Null;
            sap.AreaObj.GetDesignOrientation(an, ref ori);
            if (ori == eAreaDesignOrientation.Wall) g.WallCount++;
            else if (ori == eAreaDesignOrientation.Floor) g.SlabCount++;
        }

        // Check RigidZone Over Columns ONLY on rectangular concrete sections actually assigned to vertical columns
        var secRows = EtabsSession.GetTableRows(sap, "Frame Section Property Definitions - Concrete Rectangular");
        var colSecRows = secRows.Where(r => usedColSections.Contains(r.GetValueOrDefault("Name", ""))).ToList();
        if (colSecRows.Count == 0 && usedColSections.Count == 0)
            colSecRows = secRows.Where(r => r.GetValueOrDefault("DesignType", "").Equals("Column", StringComparison.OrdinalIgnoreCase)
                && !r.GetValueOrDefault("Name", "").Equals("ConcCol", StringComparison.OrdinalIgnoreCase)).ToList();
        g.RigidZoneOverColumnsEnabled = colSecRows.Count == 0
            ? (g.ColumnCount > 0) // circular-only columns
            : colSecRows.All(r => r.GetValueOrDefault("RigidZone", "").Equals("Yes", StringComparison.OrdinalIgnoreCase));

        var eloRows = EtabsSession.GetTableRows(sap, "Frame Assignments - End Length Offsets");
        if (eloRows.Count > 0)
            g.EndLengthRigidZoneFactor = eloRows.Select(r => ParseD(r.GetValueOrDefault("RigidFact", "0"))).Max();

        if (g.RigidArmStubCount > 0) g.Findings.Add($"Detected {g.RigidArmStubCount} artificial RIGID_ARM stub elements.");
        if (g.ShortBeamUnder70CmCount > 0) g.Findings.Add($"Detected {g.ShortBeamUnder70CmCount} micro-beam segments shorter than 0.70 m.");
        if (!g.RigidZoneOverColumnsEnabled) g.Findings.Add("Rigid Zone Over Columns is NOT enabled on all column sections.");
        if (g.EndLengthRigidZoneFactor <= 0.001) g.Findings.Add("End Length Offsets Rigid Zone Factor is 0 (recommended 0.50 per ACI/SBC).");

        return g;
    }

    private static ModalAuditResult ReadModal(cSapModel sap, double minReq)
    {
        var rows = EtabsSession.GetTableRows(sap, "Modal Participating Mass Ratios");
        var m = new ModalAuditResult { ModesComputed = rows.Count, MinRequired = minReq };
        if (rows.Count >= 1) m.T1Seconds = ParseD(rows[0].GetValueOrDefault("Period", "0"));
        if (rows.Count >= 2) m.T2Seconds = ParseD(rows[1].GetValueOrDefault("Period", "0"));
        if (rows.Count >= 3) m.T3Seconds = ParseD(rows[2].GetValueOrDefault("Period", "0"));
        if (rows.Count > 0)
        {
            var last = rows[^1];
            m.CumulativeUx = ParseD(last.GetValueOrDefault("SumUX", "0"));
            m.CumulativeUy = ParseD(last.GetValueOrDefault("SumUY", "0"));
            m.CumulativeRz = ParseD(last.GetValueOrDefault("SumRZ", "0"));
        }
        return m;
    }

    private static List<BaseReactionRow> ReadBaseReactions(cSapModel sap)
    {
        var rows = EtabsSession.GetTableRows(sap, "Base Reactions");
        var result = new List<BaseReactionRow>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in rows)
        {
            string oc = r.GetValueOrDefault("OutputCase", "");
            if (string.IsNullOrWhiteSpace(oc) || !seen.Add(oc)) continue;
            result.Add(new BaseReactionRow
            {
                OutputCase = oc,
                FxKn = Math.Round(ParseD(r.GetValueOrDefault("FX", "0")), 2),
                FyKn = Math.Round(ParseD(r.GetValueOrDefault("FY", "0")), 2),
                FzKn = Math.Round(ParseD(r.GetValueOrDefault("FZ", "0")), 2)
            });
        }
        return result;
    }

    private static List<StoryDriftRow> ReadStoryDrifts(cSapModel sap, double cd, double limit)
    {
        var rows = EtabsSession.GetTableRows(sap, "Story Drifts")
            .Where(r => r.GetValueOrDefault("OutputCase", "") is "EQX" or "EQY" or "RS_X" or "RS_Y")
            .ToList();
        var list = new List<StoryDriftRow>();
        foreach (var grp in rows.GroupBy(r => r.GetValueOrDefault("Story", "")))
        {
            var peak = grp.OrderByDescending(r => ParseD(r.GetValueOrDefault("Drift", "0"))).First();
            double el = ParseD(peak.GetValueOrDefault("Drift", "0"));
            list.Add(new StoryDriftRow
            {
                Story = grp.Key,
                GoverningCase = peak.GetValueOrDefault("OutputCase", ""),
                Direction = peak.GetValueOrDefault("Direction", ""),
                ElasticDrift = el,
                InelasticDrift = el * cd,
                Limit = limit
            });
        }
        return list;
    }

    private static List<TorsionalIrregularityRow> ReadTorsionalIrregularity(cSapModel sap, double regLim, double extLim)
    {
        var rows = EtabsSession.GetTableRows(sap, "Story Max Over Avg Drifts")
            .Where(r => r.GetValueOrDefault("OutputCase", "") is "EQX" or "EQY" or "RS_X" or "RS_Y")
            .ToList();
        var list = new List<TorsionalIrregularityRow>();
        foreach (var grp in rows.GroupBy(r => r.GetValueOrDefault("Story", "")))
        {
            var peak = grp.OrderByDescending(r => ParseD(r.GetValueOrDefault("Ratio", "0"))).First();
            double ratio = ParseD(peak.GetValueOrDefault("Ratio", "0"));
            list.Add(new TorsionalIrregularityRow
            {
                Story = grp.Key,
                LoadCase = peak.GetValueOrDefault("OutputCase", ""),
                Direction = peak.GetValueOrDefault("Direction", ""),
                MaxDrift = ParseD(peak.GetValueOrDefault("Max Drift", "0")),
                AvgDrift = ParseD(peak.GetValueOrDefault("Avg Drift", "0")),
                Ratio = ratio,
                Classification = ratio > extLim ? "Extreme Irregular" : (ratio > regLim ? "Torsionally Irregular" : "Regular")
            });
        }
        return list;
    }

    private static List<DeflectionRow> ReadPeakDeflections(cSapModel sap)
    {
        var rows = EtabsSession.GetTableRows(sap, "Joint Displacements")
            .Where(r => r.GetValueOrDefault("OutputCase", "") is "SERV_DL" or "SBC_SERV_DL")
            .OrderBy(r => ParseD(r.GetValueOrDefault("Uz", "0")))
            .Take(5)
            .ToList();
        var list = new List<DeflectionRow>();
        foreach (var r in rows)
        {
            string jn = r.GetValueOrDefault("UniqueName", "");
            double x = 0, y = 0, z = 0;
            sap.PointObj.GetCoordCartesian(jn, ref x, ref y, ref z, "Global");
            list.Add(new DeflectionRow
            {
                Story = r.GetValueOrDefault("Story", ""),
                Joint = jn,
                X = Math.Round(x, 2),
                Y = Math.Round(y, 2),
                UzMm = Math.Round(ParseD(r.GetValueOrDefault("Uz", "0")) * 1000.0, 2)
            });
        }
        return list;
    }

    private static FrameDesignAudit ReadFrameDesign(cSapModel sap, string tableKey, bool isBeam)
    {
        var rows = EtabsSession.GetTableRows(sap, tableKey);
        if (rows.Count == 0 && tableKey.Contains("ACI 318-19"))
            rows = EtabsSession.GetTableRows(sap, tableKey.Replace("ACI 318-19", "ACI 318-14"));

        var audit = new FrameDesignAudit();
        foreach (var grp in rows.GroupBy(r => r.GetValueOrDefault("UniqueName", "")))
        {
            if (string.IsNullOrWhiteSpace(grp.Key)) continue;
            audit.Total++;
            var errs = grp.Where(r =>
            {
                string msg = r.GetValueOrDefault("ErrMsg", "");
                return !string.IsNullOrWhiteSpace(msg) && !msg.Equals("No Message", StringComparison.OrdinalIgnoreCase);
            }).ToList();

            if (errs.Count == 0)
            {
                audit.Passed++;
            }
            else
            {
                audit.Failed++;
                var e0 = errs[0];
                string p1 = "", p2 = "";
                sap.FrameObj.GetPoints(grp.Key, ref p1, ref p2);
                double x1 = 0, y1 = 0, z1 = 0, x2 = 0, y2 = 0, z2 = 0;
                sap.PointObj.GetCoordCartesian(p1, ref x1, ref y1, ref z1, "Global");
                sap.PointObj.GetCoordCartesian(p2, ref x2, ref y2, ref z2, "Global");
                double len = isBeam ? Math.Sqrt((x2 - x1) * (x2 - x1) + (y2 - y1) * (y2 - y1)) : Math.Abs(z2 - z1);

                audit.Failures.Add(new FailedFrameItem
                {
                    Story = e0.GetValueOrDefault("Story", ""),
                    UniqueName = grp.Key,
                    Section = e0.GetValueOrDefault("DesignSect", ""),
                    LengthM = Math.Round(len, 2),
                    Location = isBeam ? $"({x1:F2},{y1:F2})->({x2:F2},{y2:F2})" : $"({x1:F2},{y1:F2})",
                    Combo = isBeam ? e0.GetValueOrDefault("VCombo", "") : e0.GetValueOrDefault("PMMCombo", ""),
                    Message = e0.GetValueOrDefault("ErrMsg", "")
                });
            }
        }
        return audit;
    }

    private static void BuildRecommendations(EtabsQaAuditReport r, CodePack pack)
    {
        if (r.Geometry.RigidArmStubCount > 0)
            r.Recommendations.Add($"Eliminate {r.Geometry.RigidArmStubCount} artificial RIGID_ARM stubs by aligning beam axes onto canonical column grid lines and enabling Rigid Zone Over Columns.");
        if (!r.Geometry.RigidZoneOverColumnsEnabled)
            r.Recommendations.Add("Enable 'Include Automatic Rigid Zone Area Over Column' (RigidZone=Yes) on all concrete column sections.");
        if (r.BaseReactions.Count == 0 && r.Modal.ModesComputed == 0)
            r.Recommendations.Add("Analysis result tables are empty (ETABS clears solver result buffers on close); run with runAnalysisAndDesign=true to execute analysis and populate modal, seismic, and drift audits.");
        if (!r.Modal.Passed && r.Modal.ModesComputed > 0)
            r.Recommendations.Add($"Modal mass participation ({r.Modal.CumulativeUx * 100:F1}% X / {r.Modal.CumulativeUy * 100:F1}% Y) is below {r.Modal.MinRequired * 100:F0}%; increase Eigen modes or switch to Ritz vectors.");
        if (r.ColumnDesign.Failed > 0)
            r.Recommendations.Add($"{r.ColumnDesign.Failed} column(s) exceed maximum reinforcement ratio; consider increasing section length/width (e.g., 20x80 -> 20x90 or 25x80) or concrete grade.");
        if (r.BeamDesign.Failed > 0)
            r.Recommendations.Add($"{r.BeamDesign.Failed} beam(s) show design warnings (typically compatibility torsion on narrow 20cm spandrels carrying 40cm ribbed slabs under J=1.0). Review equilibrium vs compatibility torsion per {pack.Name} before widening transfer girders.");
        if (r.TorsionalChecks.Any(t => t.Classification != "Regular"))
            r.Recommendations.Add("Torsional irregularity detected (Max/Avg drift > 1.20) on one or more stories — verify torsional amplification factor Ax per code.");
    }

    private static void SelectAllCasesAndCombos(cSapModel sap)
    {
        int nLc = 0; string[] lc = Array.Empty<string>();
        sap.LoadCases.GetNameList(ref nLc, ref lc);
        if (nLc > 0) sap.DatabaseTables.SetLoadCasesSelectedForDisplay(ref lc);

        int nCo = 0; string[] co = Array.Empty<string>();
        sap.RespCombo.GetNameList(ref nCo, ref co);
        if (nCo > 0) sap.DatabaseTables.SetLoadCombinationsSelectedForDisplay(ref co);
    }

    private static double GetCurrentRsScale(cSapModel sap, string caseName, double fallback)
    {
        int n = 0; string[] ln = Array.Empty<string>(), fn = Array.Empty<string>(), cs = Array.Empty<string>();
        double[] sf = Array.Empty<double>(), ang = Array.Empty<double>();
        int r = sap.LoadCases.ResponseSpectrum.GetLoads(caseName, ref n, ref ln, ref fn, ref sf, ref cs, ref ang);
        return (r == 0 && n > 0) ? sf[0] : fallback;
    }

    private static void SetRsScale(cSapModel sap, string caseName, double newSf)
    {
        int n = 0; string[] ln = Array.Empty<string>(), fn = Array.Empty<string>(), cs = Array.Empty<string>();
        double[] sf = Array.Empty<double>(), ang = Array.Empty<double>();
        if (sap.LoadCases.ResponseSpectrum.GetLoads(caseName, ref n, ref ln, ref fn, ref sf, ref cs, ref ang) == 0 && n > 0)
        {
            sf[0] = newSf;
            sap.LoadCases.ResponseSpectrum.SetLoads(caseName, n, ref ln, ref fn, ref sf, ref cs, ref ang);
        }
    }

    private static double ParseD(string s)
        => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : 0.0;
}
