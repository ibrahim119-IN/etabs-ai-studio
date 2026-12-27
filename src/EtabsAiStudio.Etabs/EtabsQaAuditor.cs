using System.Globalization;
using ETABSv1;
using EtabsAiStudio.Core.Codes;
using EtabsAiStudio.Core.Models;
using EtabsAiStudio.Core.Replay;
using EtabsAiStudio.Core.Reporting;

namespace EtabsAiStudio.Etabs;

/// <summary>
/// Full 10-point Structural QA & Building Code Auditor (v2.0.0).
/// Works BOTH on models built by EtabsAiStudio AND on any existing .edb model an engineer opens!
/// - Auto-escalates Modal modes until >= 90% mass participation.
/// - Auto-scales RS_X / RS_Y to static base shear (EQX / EQY).
/// - Computes accurate inelastic drifts: ElasticDrift * Cd / Ie.
/// - Audits Geometry (RIGID_ARM, RigidZone, FrameAutoMesh, P-Delta, Openings),
///   Torsional Irregularity, Punching Shear, Planted Columns, and Column/Beam Design.
/// - Strictly separates AnalysisPassed vs DesignPassed so OverallPassed NEVER reports PASS
///   when concrete columns, beams, or punching shear fail design!
/// </summary>
public static class EtabsQaAuditor
{
    public static EtabsQaAuditReport RunAndAudit(
        EtabsSession session,
        CodePack pack,
        string city,
        StructuralModelSpec? spec = null,
        bool runAnalysisAndDesign = true,
        bool autoScaleResponseSpectrum = true,
        EventLogWriter? ev = null)
    {
        var sap = session.SapModel;
        sap.SetPresentUnits(eUnits.kN_m_C);
        string modelPath = sap.GetModelFilename(true);

        ev?.PhaseStart("ETABS Analysis & 10-Point QA Audit", "QA-AUDIT", "ALL");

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
        ev?.Check("QA01_GEOM",
            report.Geometry.RigidArmStubCount == 0 && report.Geometry.RigidZoneOverColumnsEnabled,
            "QA-AUDIT", "ALL",
            $"{report.Geometry.ColumnCount} cols, {report.Geometry.BeamCount} beams, {report.Geometry.SlabCount} slabs, {report.Geometry.OpeningCount} openings | RIGID_ARM={report.Geometry.RigidArmStubCount} | RigidZone={(report.Geometry.RigidZoneOverColumnsEnabled ? "Yes" : "No")} | FrameAutoMesh={(report.Geometry.FrameAutoMeshEnabled ? "Yes" : "No")} | PDelta={(report.Geometry.PDeltaEnabled ? "Yes" : "No")}");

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
                ev?.Chat("QA-AUDIT", "ETABS-API", $"Modal mass below {pack.Seismic.MinModalMassParticipation * 100:F0}% ({modalPass1.CumulativeUx * 100:F1}%/{modalPass1.CumulativeUy * 100:F1}%) -> escalating to 96 Eigen modes.");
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
                if (needUnlock && (vxEq > 0.1 || vyEq > 0.1))
                {
                    ev?.Chat("QA-AUDIT", "CODE-ENG", $"Auto-scaling Response Spectrum to {pack.Seismic.MinRsToStaticBaseShearRatio * 100:F0}% static base shear: SF_X={finalSfX:F4}, SF_Y={finalSfY:F4}");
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
        ev?.Check("QA02_SOLVER", report.AnalysisWarningOrErrorCount == 0, "QA-AUDIT", "ALL",
            $"ETABS Solver Warnings/Errors = {report.AnalysisWarningOrErrorCount}");

        // 4. Modal
        report.Modal = ReadModal(sap, pack.Seismic.MinModalMassParticipation);
        ev?.Check("QA03_MODAL", report.Modal.Passed, "QA-AUDIT", "ALL",
            $"T1={report.Modal.T1Seconds:F3}s | SumUX={report.Modal.CumulativeUx * 100:F1}%, SumUY={report.Modal.CumulativeUy * 100:F1}% ({report.Modal.ModesComputed} modes)");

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
        ev?.Check("QA04_SEISMIC", report.SeismicScaling.Passed, "QA-AUDIT", "ALL",
            $"EQX={fEqX:F1}kN -> RS_X={fRsX:F1}kN | EQY={fEqY:F1}kN -> RS_Y={fRsY:F1}kN");

        // 6. Story Drifts (accurate inelastic drift = ElasticDrift * Cd / Ie)
        report.StoryDrifts = ReadStoryDrifts(sap, pack.Seismic.Cd, pack.Seismic.ImportanceIe, pack.Drifts.MaxInelasticStoryDrift);
        bool driftsOk = report.StoryDrifts.All(d => d.Passed);
        double maxDrift = report.StoryDrifts.Count > 0 ? report.StoryDrifts.Max(d => d.InelasticDrift) : 0;
        ev?.Check("QA05_DRIFT", driftsOk, "QA-AUDIT", "ALL",
            $"Max Inelastic Drift (Cd/Ie*El) = {maxDrift:F5} vs limit {pack.Drifts.MaxInelasticStoryDrift:F3}");

        // 7. Torsional Irregularity (Max / Avg Drift)
        report.TorsionalChecks = ReadTorsionalIrregularity(sap, pack.Drifts.MaxTorsionalIrregularityRatio, pack.Drifts.ExtremeTorsionalIrregularityRatio);
        double maxTor = report.TorsionalChecks.Count > 0 ? report.TorsionalChecks.Max(t => t.Ratio) : 0;
        bool torRegular = report.TorsionalChecks.All(t => t.Classification == "Regular");
        ev?.Check("QA06_TORSION", torRegular, "QA-AUDIT", "ALL",
            $"Peak Max/Avg Drift Ratio = {maxTor:F2}", isWarning: !torRegular);

        // 8. Peak Serviceability Deflections & Planted Columns Transfer
        report.PeakDeflections = ReadPeakDeflections(sap);
        if (spec != null)
            report.PlantedColumns = ReadPlantedColumns(sap, spec);

        // 9. Concrete Beam, Column & Punching Shear Design Summaries
        string designCode = pack.EtabsConcreteDesignCode;
        report.BeamDesign = ReadFrameDesign(sap, $"Concrete Beam Design Summary - {designCode}", isBeam: true);
        report.ColumnDesign = ReadFrameDesign(sap, $"Concrete Column Design Summary - {designCode}", isBeam: false);
        report.PunchingShear = ReadPunchingShear(sap);

        ev?.Check("QA07_COL_DESIGN", report.ColumnDesign.Failed == 0, "QA-AUDIT", "ALL",
            $"Columns: {report.ColumnDesign.Passed}/{report.ColumnDesign.Total} PASS ({report.ColumnDesign.Failed} need upgrade)",
            entities: report.ColumnDesign.Failures.Count > 0
                ? string.Join(",", report.ColumnDesign.Failures.Take(12).Select(f => f.UniqueName))
                : null,
            isWarning: report.ColumnDesign.Failed > 0);

        ev?.Check("QA08_BEAM_DESIGN", report.BeamDesign.Failed == 0, "QA-AUDIT", "ALL",
            $"Beams: {report.BeamDesign.Passed}/{report.BeamDesign.Total} PASS ({report.BeamDesign.Failed} warnings, J={pack.Modifiers.BeamJ:F1})",
            entities: report.BeamDesign.Failures.Count > 0
                ? string.Join(",", report.BeamDesign.Failures.Take(12).Select(f => f.UniqueName))
                : null,
            isWarning: report.BeamDesign.Failed > 0);

        if (report.PunchingShear.Total > 0)
        {
            ev?.Check("QA09_PUNCHING", report.PunchingShear.Failed == 0, "QA-AUDIT", "ALL",
                $"Punching Shear: {report.PunchingShear.Passed}/{report.PunchingShear.Total} PASS (max ratio {report.PunchingShear.MaxRatio:F2})",
                isWarning: report.PunchingShear.Failed > 0);
        }

        // 10. Split Analysis vs Design Verdict & Engineering Recommendations
        BuildRecommendations(report, pack);
        report.AnalysisPassed =
            report.AnalysisWarningOrErrorCount == 0 &&
            report.Geometry.RigidArmStubCount == 0 &&
            report.Modal.Passed &&
            report.SeismicScaling.Passed &&
            report.StoryDrifts.All(d => d.Passed);

        report.DesignPassed =
            report.ColumnDesign.Failed == 0 &&
            report.BeamDesign.Failed == 0 &&
            report.PunchingShear.Failed == 0;

        report.OverallPassed = report.AnalysisPassed && report.DesignPassed;
        report.OverallStatus = report.OverallPassed
            ? "PASS"
            : (report.AnalysisPassed ? "ANALYSIS PASS / DESIGN REVIEW REQUIRED" : "FAIL");

        ev?.Chat("QA-AUDIT", "ALL",
            $"Verdict: {report.OverallStatus} | Analysis={(report.AnalysisPassed ? "PASS" : "FAIL")} | Cols={report.ColumnDesign.Passed}/{report.ColumnDesign.Total} | Beams={report.BeamDesign.Passed}/{report.BeamDesign.Total}");
        ev?.PhaseEnd(report.OverallPassed ? "Committed" : "ReviewRequired", report.OverallStatus);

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
        var beamNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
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
                beamNames.Add(fn);
                double len = Math.Sqrt((x2 - x1) * (x2 - x1) + (y2 - y1) * (y2 - y1));
                if (prop.Contains("RIGID", StringComparison.OrdinalIgnoreCase)) g.RigidArmStubCount++;
                if (len < 0.70) g.ShortBeamUnder70CmCount++;
            }
        }

        int nA = 0; string[] aNames = Array.Empty<string>();
        sap.AreaObj.GetNameList(ref nA, ref aNames);
        foreach (var an in aNames)
        {
            bool isOpening = false;
            if (sap.AreaObj.GetOpening(an, ref isOpening) == 0 && isOpening)
            {
                g.OpeningCount++;
                continue;
            }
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

        // Verify Frame Auto Mesh on beams via DatabaseTable
        var famRows = EtabsSession.GetTableRows(sap, "Frame Assignments - Frame Auto Mesh Options");
        if (beamNames.Count > 0 && famRows.Count > 0)
        {
            int meshedBeams = famRows.Count(r =>
                beamNames.Contains(r.GetValueOrDefault("UniqueName", "")) &&
                (r.GetValueOrDefault("AutoMesh", "").Equals("Yes", StringComparison.OrdinalIgnoreCase) ||
                 r.GetValueOrDefault("AtIntJoints", "").Equals("Yes", StringComparison.OrdinalIgnoreCase)));
            g.FrameAutoMeshEnabled = meshedBeams >= Math.Max(1, beamNames.Count / 2);
        }

        // Verify P-Delta status (exact ETABS 20-23 key: "P-Delta Option Definition")
        var pdRows = EtabsSession.GetTableRows(sap, "P-Delta Option Definition");
        g.PDeltaEnabled = pdRows.Any(r =>
        {
            string method = r.GetValueOrDefault("AutoMethod", r.GetValueOrDefault("Method", ""));
            string lp = r.GetValueOrDefault("LoadPattern", "");
            return (!string.IsNullOrWhiteSpace(method) && !method.Equals("None", StringComparison.OrdinalIgnoreCase))
                || !string.IsNullOrWhiteSpace(lp);
        });

        if (g.RigidArmStubCount > 0) g.Findings.Add($"Detected {g.RigidArmStubCount} artificial RIGID_ARM stub elements.");
        if (g.ShortBeamUnder70CmCount > 0) g.Findings.Add($"Detected {g.ShortBeamUnder70CmCount} micro-beam segments shorter than 0.70 m.");
        if (!g.RigidZoneOverColumnsEnabled) g.Findings.Add("Rigid Zone Over Columns is NOT enabled on all column sections.");
        if (g.EndLengthRigidZoneFactor <= 0.001) g.Findings.Add("End Length Offsets Rigid Zone Factor is 0 (recommended 0.50 per ACI/SBC).");
        if (g.BeamCount > 0 && !g.FrameAutoMeshEnabled) g.Findings.Add("Frame Auto Mesh (AtIntJoints / AtIntersect) is not verified on beams.");
        if (!g.PDeltaEnabled) g.Findings.Add("Iterative P-Delta analysis option is not enabled.");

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

    private static List<StoryDriftRow> ReadStoryDrifts(cSapModel sap, double cd, double ie, double limit)
    {
        double factor = cd / Math.Max(1.0, ie);
        var rows = EtabsSession.GetTableRows(sap, "Story Drifts")
            .Where(r => r.GetValueOrDefault("OutputCase", "") is "EQX" or "EQX_M" or "EQY" or "EQY_M" or "RS_X" or "RS_Y")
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
                InelasticDrift = el * factor,
                Limit = limit
            });
        }
        return list;
    }

    private static List<TorsionalIrregularityRow> ReadTorsionalIrregularity(cSapModel sap, double regLim, double extLim)
    {
        var rows = EtabsSession.GetTableRows(sap, "Story Max Over Avg Drifts")
            .Where(r => r.GetValueOrDefault("OutputCase", "") is "EQX" or "EQX_M" or "EQY" or "EQY_M" or "RS_X" or "RS_Y")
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

    private static List<PlantedColumnCheckRow> ReadPlantedColumns(cSapModel sap, StructuralModelSpec spec)
    {
        var plantedTargets = new List<(string StoryAbove, ColumnSpec Col)>();
        for (int i = 0; i < spec.Stories.Count - 1; i++)
        {
            string storyAbove = spec.Stories[i + 1].Name;
            foreach (var pc in spec.Stories[i].LevelColumns.Where(c => c.IsPlantedAbove))
                plantedTargets.Add((storyAbove, pc));
        }
        if (plantedTargets.Count == 0) return [];

        var colForces = EtabsSession.GetTableRows(sap, "Element Forces - Columns")
            .Where(r => r.GetValueOrDefault("OutputCase", "") is "SERV_DL" or "SBC_SERV_DL" or "Dead")
            .ToList();
        if (colForces.Count == 0) return [];

        // Map frame UniqueName -> (story, x, y)
        int nF = 0; string[] fNames = Array.Empty<string>();
        sap.FrameObj.GetNameList(ref nF, ref fNames);
        var frameCoords = new Dictionary<string, (double X, double Y)>(StringComparer.OrdinalIgnoreCase);
        foreach (var fn in fNames)
        {
            string p1 = "", p2 = "";
            sap.FrameObj.GetPoints(fn, ref p1, ref p2);
            double x1 = 0, y1 = 0, z1 = 0, x2 = 0, y2 = 0, z2 = 0;
            sap.PointObj.GetCoordCartesian(p1, ref x1, ref y1, ref z1, "Global");
            sap.PointObj.GetCoordCartesian(p2, ref x2, ref y2, ref z2, "Global");
            if (Math.Abs(x1 - x2) < 0.02 && Math.Abs(y1 - y2) < 0.02 && Math.Abs(z2 - z1) > 0.2)
                frameCoords[fn] = (x1, y1);
        }

        var results = new List<PlantedColumnCheckRow>();
        foreach (var (storyAbove, pc) in plantedTargets)
        {
            var match = colForces
                .Where(r => r.GetValueOrDefault("Story", "").Equals(storyAbove, StringComparison.OrdinalIgnoreCase))
                .Where(r => frameCoords.TryGetValue(r.GetValueOrDefault("UniqueName", ""), out var c)
                    && Math.Abs(c.X - pc.Cx) < 0.15 && Math.Abs(c.Y - pc.Cy) < 0.15)
                .OrderByDescending(r => Math.Abs(ParseD(r.GetValueOrDefault("P", "0"))))
                .FirstOrDefault();

            if (match != null)
            {
                results.Add(new PlantedColumnCheckRow
                {
                    Story = storyAbove,
                    UniqueName = match.GetValueOrDefault("UniqueName", pc.MasterId),
                    X = Math.Round(pc.Cx, 2),
                    Y = Math.Round(pc.Cy, 2),
                    ServiceAxialKn = Math.Round(ParseD(match.GetValueOrDefault("P", "0")), 2)
                });
            }
        }
        return results;
    }

    private static PunchingShearAudit ReadPunchingShear(cSapModel sap)
    {
        var rows = EtabsSession.GetTableRows(sap, "Concrete Slab Design - Punching Shear Data");
        if (rows.Count == 0)
            rows = EtabsSession.GetTableRows(sap, "Concrete Slab Design - Punching Shear");
        if (rows.Count == 0)
            rows = EtabsSession.GetTableRows(sap, "Punching Shear Check");

        var audit = new PunchingShearAudit();
        foreach (var r in rows)
        {
            string pt = r.GetValueOrDefault("UniqueName", r.GetValueOrDefault("Point", ""));
            if (string.IsNullOrWhiteSpace(pt)) continue;
            string ratioStr = r.GetValueOrDefault("Ratio", r.GetValueOrDefault("D/C Ratio", r.GetValueOrDefault("Status", "")));
            string status = r.GetValueOrDefault("Status", "");
            double ratio = ParseD(ratioStr);
            bool isNc = ratioStr.Contains("N/C", StringComparison.OrdinalIgnoreCase) ||
                        status.Contains("N/C", StringComparison.OrdinalIgnoreCase);

            audit.Total++;
            if (ratio > audit.MaxRatio) audit.MaxRatio = Math.Round(ratio, 3);
            bool failed = ratio > 1.0001 || status.Contains("Over", StringComparison.OrdinalIgnoreCase) || status.Contains("Fail", StringComparison.OrdinalIgnoreCase);
            if (failed && !isNc)
            {
                audit.Failed++;
                audit.Failures.Add(new PunchingShearFailure
                {
                    Story = r.GetValueOrDefault("Story", ""),
                    PointName = pt,
                    Ratio = Math.Round(ratio, 3),
                    Status = string.IsNullOrWhiteSpace(status) ? $"Ratio {ratio:F2} > 1.00" : status
                });
            }
            else
            {
                audit.Passed++;
            }
        }
        return audit;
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
        if (r.Geometry.BeamCount > 0 && !r.Geometry.FrameAutoMeshEnabled)
            r.Recommendations.Add("Enable Frame Auto Mesh (AtIntJoints=Yes, AtIntersect=Yes) on continuous beams so girder-to-secondary-beam joints transfer forces accurately without splitting girders.");
        if (!r.Geometry.PDeltaEnabled)
            r.Recommendations.Add("Enable Iterative P-Delta (Based on Loads: 1.2D + 0.5L) before final seismic drift and column design verification.");
        if (r.BaseReactions.Count == 0 && r.Modal.ModesComputed == 0)
            r.Recommendations.Add("Analysis result tables are empty (ETABS clears solver result buffers on close); run with runAnalysisAndDesign=true to execute analysis and populate modal, seismic, and drift audits.");
        if (!r.Modal.Passed && r.Modal.ModesComputed > 0)
            r.Recommendations.Add($"Modal mass participation ({r.Modal.CumulativeUx * 100:F1}% X / {r.Modal.CumulativeUy * 100:F1}% Y) is below {r.Modal.MinRequired * 100:F0}%; increase Eigen modes or switch to Ritz vectors.");
        if (r.ColumnDesign.Failed > 0)
            r.Recommendations.Add($"{r.ColumnDesign.Failed} column(s) exceed maximum reinforcement ratio or PMM capacity; after engineer approval, use etabs_update_sections to upsize failed column sections (e.g., C20x80 -> C25x90) or increase concrete grade.");
        if (r.BeamDesign.Failed > 0)
            r.Recommendations.Add($"{r.BeamDesign.Failed} beam(s) show design warnings (typically compatibility torsion on narrow 20cm spandrels carrying 40cm ribbed slabs under J={pack.Modifiers.BeamJ:F1}). Review equilibrium vs compatibility torsion per {pack.Name} before widening transfer girders.");
        if (r.PunchingShear.Failed > 0)
            r.Recommendations.Add($"{r.PunchingShear.Failed} slab-column joint(s) exceed punching shear ratio 1.00 (max {r.PunchingShear.MaxRatio:F2}); add drop panels, column capitals, or shear studs.");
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
