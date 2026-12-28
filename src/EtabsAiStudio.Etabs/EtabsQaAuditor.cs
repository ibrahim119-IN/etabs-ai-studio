using System.Globalization;
using ETABSv1;
using EtabsAiStudio.Core.Codes;
using EtabsAiStudio.Core.Models;
using EtabsAiStudio.Core.Replay;
using EtabsAiStudio.Core.Reporting;

namespace EtabsAiStudio.Etabs;

/// <summary>
/// Safe, Read-Only-by-Default Structural QA &amp; Building Code Auditor (v2.1.0).
/// - NEVER overwrites or modifies an engineer's original .edb model unless explicitly opted in.
/// - In ReadOnly mode (default): zero unlock, zero mode/RS mutations, zero File.Save calls.
/// - When running analysis on an existing .edb, defaults to a safe working copy (&lt;name&gt;_audit_copy.edb).
/// - Dynamically discovers ALL static seismic (Quake) &amp; Response Spectrum cases by ETABS type (not hardcoded names).
/// - Reads active Concrete / Steel / Shear Wall design codes &amp; model Cd/Ie directly from ETABS.
/// - Audits Concrete Columns, Concrete Beams, Shear Wall Piers, Steel Frames, and Punching Shear (never counting N/C or empty tables as PASS).
/// </summary>
public static class EtabsQaAuditor
{
    public static EtabsQaAuditReport RunAndAudit(
        EtabsSession session,
        CodePack pack,
        string city,
        StructuralModelSpec? spec = null,
        AuditOptions? options = null,
        bool codePackExplicitlyProvided = true,
        string? originalInputPath = null,
        string? backupPath = null,
        EventLogWriter? ev = null)
    {
        options ??= new AuditOptions();
        bool effectiveReadOnly = options.ReadOnly && !options.RunAnalysisAndDesign;
        bool allowMutations = !effectiveReadOnly && options.AllowModelModifications;

        var sap = session.SapModel;
        sap.SetPresentUnits(eUnits.kN_m_C);
        string activeModelPath = sap.GetModelFilename(true);
        string origPath = string.IsNullOrWhiteSpace(originalInputPath) ? activeModelPath : Path.GetFullPath(originalInputPath);
        bool onDifferentCopy = !string.IsNullOrWhiteSpace(origPath)
            && !string.IsNullOrWhiteSpace(activeModelPath)
            && !string.Equals(Path.GetFullPath(activeModelPath), origPath, StringComparison.OrdinalIgnoreCase);

        string auditMode = effectiveReadOnly
            ? "ReadOnly"
            : (onDifferentCopy ? "AnalyzeOnCopy" : "AnalyzeInPlace");

        ev?.PhaseStart($"ETABS QA Audit ({auditMode})", "QA-AUDIT", "ALL");

        var report = new EtabsQaAuditReport
        {
            ModelPath = activeModelPath,
            OriginalModelPath = origPath,
            AuditedModelPath = activeModelPath,
            BackupPath = backupPath,
            AuditMode = auditMode,
            ModelModified = false,
            ModelSaved = false,
            OriginalModelUntouched = effectiveReadOnly || onDifferentCopy,
            EtabsVersion = session.ProgramVersion,
            CodePackId = codePackExplicitlyProvided ? pack.Id : "auto-detected",
            CodePackName = codePackExplicitlyProvided ? pack.Name : "Model-Native (No Code Pack Specified)",
            City = codePackExplicitlyProvided ? city : "Unspecified",
            CodePackExplicitlyProvided = codePackExplicitlyProvided
        };

        // 1. Audit Model Geometry & Material Inventory directly from ETABS
        report.Geometry = AuditGeometry(sap);
        ev?.Check("QA01_GEOM",
            report.Geometry.RigidArmStubCount == 0 && (report.Geometry.ConcreteColumnCount == 0 || report.Geometry.RigidZoneOverColumnsEnabled),
            "QA-AUDIT", "ALL",
            $"{report.Geometry.ConcreteColumnCount} conc cols, {report.Geometry.ConcreteBeamCount} conc beams, {report.Geometry.SteelFrameCount} steel frames, {report.Geometry.SlabCount} slabs, {report.Geometry.WallCount} walls | RIGID_ARM={report.Geometry.RigidArmStubCount} | Mode={auditMode}");

        // 2. Discover ALL load cases by actual ETABS OAPI type (never rely solely on hardcoded names!)
        var (staticSeismicCases, rsCases, serviceCombos) = DiscoverLoadCasesAndCombos(sap);

        // 3. Optional Analysis & Design Execution (STRICTLY skipped in ReadOnly mode!)
        if (!effectiveReadOnly && options.RunAnalysisAndDesign)
        {
            sap.Analyze.SetRunCaseFlag("", true, true);
            int ret1 = sap.Analyze.RunAnalysis();
            if (ret1 != 0)
                report.Recommendations.Add($"ETABS RunAnalysis Pass 1 returned code {ret1}.");

            SelectAllCasesAndCombos(sap);

            bool needUnlock = false;
            if (allowMutations)
            {
                // Opt-in ONLY: escalate Modal modes if mass participation < code minimum
                var modalPass1 = ReadModal(sap, pack.Seismic.MinModalMassParticipation);
                if (modalPass1.ModesComputed > 0 && !modalPass1.Passed && modalPass1.ModesComputed < 96)
                {
                    if (sap.GetModelIsLocked()) sap.SetModelIsLocked(false);
                    sap.LoadCases.ModalEigen.SetNumberModes("Modal", 96, 12);
                    needUnlock = true;
                    report.ModelModified = true;
                    ev?.Chat("QA-AUDIT", "ETABS-API", $"[Opt-In Mutation] Modal mass below {pack.Seismic.MinModalMassParticipation * 100:F0}% -> escalating Modal modes to 96.");
                }

                // Opt-in ONLY: auto-scale discovered Response Spectrum cases to static base shear
                if (options.AutoScaleResponseSpectrum)
                {
                    var br1 = ReadBaseReactions(sap);
                    var preScale = QaAuditEvaluator.EvaluateSeismicScaling(br1, staticSeismicCases, rsCases, pack.Seismic.MinRsToStaticBaseShearRatio);
                    double targetX = preScale.StaticEqxKn * pack.Seismic.MinRsToStaticBaseShearRatio;
                    double targetY = preScale.StaticEqyKn * pack.Seismic.MinRsToStaticBaseShearRatio;

                    if (!string.IsNullOrWhiteSpace(preScale.DynamicXCaseName) && preScale.DynamicRsxKn > 0.1 && targetX > 0.1
                        && Math.Abs(preScale.DynamicRsxKn - targetX) / targetX > 0.01)
                    {
                        if (sap.GetModelIsLocked()) sap.SetModelIsLocked(false);
                        double curSf = GetCurrentRsScale(sap, preScale.DynamicXCaseName, 9.80665 * pack.Seismic.ImportanceIe / pack.Seismic.R);
                        SetRsScale(sap, preScale.DynamicXCaseName, curSf * (targetX / preScale.DynamicRsxKn));
                        needUnlock = true;
                        report.ModelModified = true;
                    }
                    if (!string.IsNullOrWhiteSpace(preScale.DynamicYCaseName) && preScale.DynamicRsyKn > 0.1 && targetY > 0.1
                        && Math.Abs(preScale.DynamicRsyKn - targetY) / targetY > 0.01)
                    {
                        if (sap.GetModelIsLocked()) sap.SetModelIsLocked(false);
                        double curSf = GetCurrentRsScale(sap, preScale.DynamicYCaseName, 9.80665 * pack.Seismic.ImportanceIe / pack.Seismic.R);
                        SetRsScale(sap, preScale.DynamicYCaseName, curSf * (targetY / preScale.DynamicRsyKn));
                        needUnlock = true;
                        report.ModelModified = true;
                    }
                }
            }

            if (needUnlock)
            {
                if (options.SaveChanges && !string.IsNullOrWhiteSpace(activeModelPath))
                {
                    sap.File.Save(activeModelPath);
                    report.ModelSaved = true;
                }
                sap.Analyze.RunAnalysis();
            }

            if (report.Geometry.ConcreteColumnCount > 0 || report.Geometry.ConcreteBeamCount > 0)
                sap.DesignConcrete.StartDesign();

            if (report.Geometry.SteelFrameCount > 0)
            {
                try { sap.DesignSteel.StartDesign(); } catch { }
            }
        }

        SelectAllCasesAndCombos(sap);

        // 4. Discover all available database tables in this model/ETABS version
        var availableTables = GetAvailableTableKeys(sap);

        // 5. Analysis Messages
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

        // 6. Modal
        report.Modal = ReadModal(sap, pack.Seismic.MinModalMassParticipation);
        ev?.Check("QA03_MODAL", report.Modal.Passed, "QA-AUDIT", "ALL",
            $"[{report.Modal.Status}] T1={report.Modal.T1Seconds:F3}s | SumUX={report.Modal.CumulativeUx * 100:F1}%, SumUY={report.Modal.CumulativeUy * 100:F1}% ({report.Modal.ModesComputed} modes)");

        // 7. Base Reactions & Dynamic Seismic Scaling (supports ANY seismic case naming!)
        report.BaseReactions = ReadBaseReactions(sap);
        report.SeismicScaling = QaAuditEvaluator.EvaluateSeismicScaling(
            report.BaseReactions,
            staticSeismicCases,
            rsCases,
            pack.Seismic.MinRsToStaticBaseShearRatio,
            caseName => GetCurrentRsScale(sap, caseName, 0.0));
        ev?.Check("QA04_SEISMIC", report.SeismicScaling.Status is CheckStatus.Pass or CheckStatus.NotApplicable, "QA-AUDIT", "ALL",
            $"[{report.SeismicScaling.Status}] {report.SeismicScaling.StaticXCaseName}={report.SeismicScaling.StaticEqxKn:F1}kN -> {report.SeismicScaling.DynamicXCaseName}={report.SeismicScaling.DynamicRsxKn:F1}kN | {report.SeismicScaling.StaticYCaseName}={report.SeismicScaling.StaticEqyKn:F1}kN -> {report.SeismicScaling.DynamicYCaseName}={report.SeismicScaling.DynamicRsyKn:F1}kN");

        // 8. Story Drifts using Model Cd/Ie FIRST (Override > Auto Seismic Table > Code Pack Fallback)
        var autoSeisRows = ReadAutoSeismicRows(sap, availableTables);
        var (cdUsed, ieUsed, cdSource) = QaAuditEvaluator.ResolveDriftFactors(options, autoSeisRows, pack);
        double driftLimit = options.DriftLimitOverride.HasValue && options.DriftLimitOverride.Value > 0.001
            ? options.DriftLimitOverride.Value
            : pack.Drifts.MaxInelasticStoryDrift;

        report.CdUsed = cdUsed;
        report.IeUsed = ieUsed;
        report.CdSource = cdSource;

        var allLateralCases = staticSeismicCases.Concat(rsCases).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var rawDrifts = EtabsSession.GetTableRows(sap, "Story Drifts");
        var (driftRows, driftStatus) = QaAuditEvaluator.EvaluateStoryDrifts(
            rawDrifts, allLateralCases, cdUsed, ieUsed, driftLimit, report.Geometry.StoryCount);
        report.StoryDrifts = driftRows;
        report.DriftStatus = driftStatus;

        double maxDrift = report.StoryDrifts.Count > 0 ? report.StoryDrifts.Max(d => d.InelasticDrift) : 0;
        ev?.Check("QA05_DRIFT", driftStatus == CheckStatus.Pass, "QA-AUDIT", "ALL",
            $"[{driftStatus}] Max Inelastic Drift (Cd={cdUsed:F2}/Ie={ieUsed:F2} [{cdSource}]) = {maxDrift:F5} vs {driftLimit:F3}");

        // 9. Torsional Irregularity
        var rawTor = EtabsSession.GetTableRows(sap, "Story Max Over Avg Drifts");
        report.TorsionalChecks = QaAuditEvaluator.EvaluateTorsionalIrregularity(
            rawTor, allLateralCases, pack.Drifts.MaxTorsionalIrregularityRatio, pack.Drifts.ExtremeTorsionalIrregularityRatio);
        double maxTor = report.TorsionalChecks.Count > 0 ? report.TorsionalChecks.Max(t => t.Ratio) : 0;
        bool torRegular = report.TorsionalChecks.All(t => t.Classification == "Regular");
        ev?.Check("QA06_TORSION", torRegular, "QA-AUDIT", "ALL",
            $"Peak Max/Avg Drift Ratio = {maxTor:F2}", isWarning: !torRegular);

        // 10. Peak Serviceability Deflections & Planted Columns Transfer
        report.PeakDeflections = ReadPeakDeflections(sap, serviceCombos);
        if (spec != null)
            report.PlantedColumns = ReadPlantedColumns(sap, spec, serviceCombos);

        // 11. Active Design Codes + Concrete Columns/Beams, Shear Wall Piers, Steel Frames & Punching Shear
        string activeConcCode = "";
        try { sap.DesignConcrete.GetCode(ref activeConcCode); } catch { }
        if (string.IsNullOrWhiteSpace(activeConcCode)) activeConcCode = pack.EtabsConcreteDesignCode;
        report.ActiveConcreteDesignCode = activeConcCode;

        string activeSteelCode = "";
        try { sap.DesignSteel.GetCode(ref activeSteelCode); } catch { }
        report.ActiveSteelDesignCode = activeSteelCode;

        string? beamTableKey = ResolveDesignTableKey(availableTables, "Concrete Beam Design Summary - ", activeConcCode, pack.EtabsConcreteDesignCode);
        string? colTableKey = ResolveDesignTableKey(availableTables, "Concrete Column Design Summary - ", activeConcCode, pack.EtabsConcreteDesignCode);
        string? wallTableKey = ResolveDesignTableKey(availableTables, "Shear Wall Pier Design Summary - ", activeConcCode, pack.EtabsConcreteDesignCode);
        string? steelTableKey = ResolveDesignTableKey(availableTables, "Steel Frame Design Summary - ", activeSteelCode, "");

        report.ActiveShearWallDesignCode = !string.IsNullOrWhiteSpace(wallTableKey)
            ? wallTableKey.Replace("Shear Wall Pier Design Summary - ", "", StringComparison.OrdinalIgnoreCase).Trim()
            : activeConcCode;

        var beamRows = !string.IsNullOrWhiteSpace(beamTableKey) ? EtabsSession.GetTableRows(sap, beamTableKey) : [];
        var colRows = !string.IsNullOrWhiteSpace(colTableKey) ? EtabsSession.GetTableRows(sap, colTableKey) : [];
        var wallRows = !string.IsNullOrWhiteSpace(wallTableKey) ? EtabsSession.GetTableRows(sap, wallTableKey) : [];
        var steelRows = !string.IsNullOrWhiteSpace(steelTableKey) ? EtabsSession.GetTableRows(sap, steelTableKey) : [];

        report.BeamDesign = QaAuditEvaluator.EvaluateFrameDesignTable(
            beamRows, report.Geometry.ConcreteBeamCount, activeConcCode, isBeam: true, fn => LocateFrame(sap, fn, isBeam: true));
        report.ColumnDesign = QaAuditEvaluator.EvaluateFrameDesignTable(
            colRows, report.Geometry.ConcreteColumnCount, activeConcCode, isBeam: false, fn => LocateFrame(sap, fn, isBeam: false));
        report.ShearWallDesign = QaAuditEvaluator.EvaluateShearWallDesignTable(
            wallRows, report.Geometry.WallCount, report.ActiveShearWallDesignCode);
        report.SteelFrameDesign = QaAuditEvaluator.EvaluateFrameDesignTable(
            steelRows, report.Geometry.SteelFrameCount, string.IsNullOrWhiteSpace(activeSteelCode) ? "Steel" : activeSteelCode, isBeam: false, fn => LocateFrame(sap, fn, isBeam: true));

        var punchRows = ReadPunchingShearRows(sap, availableTables);
        report.PunchingShear = QaAuditEvaluator.EvaluatePunchingShear(punchRows, report.Geometry.SlabCount, report.Geometry.ColumnCount);

        ev?.Check("QA07_COL_DESIGN", report.ColumnDesign.PassedCheck, "QA-AUDIT", "ALL",
            $"[{report.ColumnDesign.Status}] Concrete Columns ({activeConcCode}): {report.ColumnDesign.Passed}/{report.ColumnDesign.Total} PASS ({report.ColumnDesign.Failed} failed)",
            isWarning: !report.ColumnDesign.PassedCheck);

        ev?.Check("QA08_BEAM_DESIGN", report.BeamDesign.PassedCheck, "QA-AUDIT", "ALL",
            $"[{report.BeamDesign.Status}] Concrete Beams ({activeConcCode}): {report.BeamDesign.Passed}/{report.BeamDesign.Total} PASS ({report.BeamDesign.Failed} failed)",
            isWarning: !report.BeamDesign.PassedCheck);

        if (report.Geometry.WallCount > 0 || report.ShearWallDesign.Total > 0)
        {
            ev?.Check("QA09_SHEAR_WALL", report.ShearWallDesign.PassedCheck, "QA-AUDIT", "ALL",
                $"[{report.ShearWallDesign.Status}] Shear Wall Piers: {report.ShearWallDesign.Passed}/{report.ShearWallDesign.Total} PASS ({report.ShearWallDesign.Failed} failed)",
                isWarning: !report.ShearWallDesign.PassedCheck);
        }

        if (report.Geometry.SteelFrameCount > 0 || report.SteelFrameDesign.Total > 0)
        {
            ev?.Check("QA10_STEEL_DESIGN", report.SteelFrameDesign.PassedCheck, "QA-AUDIT", "ALL",
                $"[{report.SteelFrameDesign.Status}] Steel Frames ({report.ActiveSteelDesignCode}): {report.SteelFrameDesign.Passed}/{report.SteelFrameDesign.Total} PASS ({report.SteelFrameDesign.Failed} failed)",
                isWarning: !report.SteelFrameDesign.PassedCheck);
        }

        ev?.Check("QA11_PUNCHING", report.PunchingShear.Status is CheckStatus.Pass or CheckStatus.NotApplicable, "QA-AUDIT", "ALL",
            $"[{report.PunchingShear.Status}] Punching Shear: {report.PunchingShear.Passed} PASS, {report.PunchingShear.Failed} FAIL, {report.PunchingShear.NotCalculated} N/C (max {report.PunchingShear.MaxRatio:F2})",
            isWarning: report.PunchingShear.Status is CheckStatus.Warning or CheckStatus.NotEvaluated or CheckStatus.NotCalculated);

        // 12. Strict Split Verdict & Recommendations (ZERO False Passes!)
        QaAuditEvaluator.ComputeVerdictAndRecommendations(report, pack);

        ev?.Chat("QA-AUDIT", "ALL",
            $"Verdict: {report.OverallStatus} | Mode={report.AuditMode} | Analysis={(report.AnalysisPassed ? "PASS" : "FAIL")} | Design={(report.DesignPassed ? "PASS" : "REVIEW")}");
        ev?.PhaseEnd(report.OverallPassed ? "Committed" : "ReviewRequired", report.OverallStatus);

        // 13. STRICT SAVE GUARD: NEVER save in ReadOnly mode! Only save if explicitly requested on a non-ReadOnly run.
        if (!effectiveReadOnly && options.SaveChanges && !string.IsNullOrWhiteSpace(activeModelPath))
        {
            sap.View.RefreshView(0, false);
            sap.File.Save(activeModelPath);
            report.ModelSaved = true;
            if (!onDifferentCopy) report.OriginalModelUntouched = false;
        }

        return report;
    }

    /// <summary>
    /// Creates a safe working copy or timestamped backup of an .edb file BEFORE opening it for non-readonly work.
    /// </summary>
    public static (string TargetEdbPath, string? BackupPath) PrepareSafeAuditPath(string inputEdbPath, AuditOptions options)
    {
        string origFull = Path.GetFullPath(inputEdbPath);
        bool effectiveReadOnly = options.ReadOnly && !options.RunAnalysisAndDesign;
        if (effectiveReadOnly)
            return (origFull, null);

        if (!string.IsNullOrWhiteSpace(options.OutputEdbPath))
        {
            string outFull = Path.GetFullPath(options.OutputEdbPath);
            if (!string.Equals(outFull, origFull, StringComparison.OrdinalIgnoreCase))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(outFull)!);
                File.Copy(origFull, outFull, overwrite: true);
                return (outFull, null);
            }
        }

        if (options.WorkOnCopy)
        {
            string dir = Path.GetDirectoryName(origFull)!;
            string stem = Path.GetFileNameWithoutExtension(origFull);
            string ext = Path.GetExtension(origFull);
            string copyPath = Path.Combine(dir, $"{stem}_audit_copy{ext}");
            File.Copy(origFull, copyPath, overwrite: true);
            return (copyPath, null);
        }

        // In-place non-readonly run: ALWAYS create a timestamped backup first!
        string bakDir = Path.GetDirectoryName(origFull)!;
        string bakStem = Path.GetFileNameWithoutExtension(origFull);
        string bakExt = Path.GetExtension(origFull);
        string bakPath = Path.Combine(bakDir, $"{bakStem}.backup_{DateTime.Now:yyyyMMdd_HHmmss}{bakExt}");
        File.Copy(origFull, bakPath, overwrite: true);
        return (origFull, bakPath);
    }

    private static (List<string> StaticSeismic, List<string> ResponseSpectrum, List<string> ServiceCombos) DiscoverLoadCasesAndCombos(cSapModel sap)
    {
        var staticSeis = new List<string>();
        var rsCases = new List<string>();
        var servCombos = new List<string>();

        int nLc = 0; string[] lcNames = Array.Empty<string>();
        if (sap.LoadCases.GetNameList(ref nLc, ref lcNames) == 0 && lcNames != null)
        {
            foreach (var name in lcNames)
            {
                eLoadCaseType cType = eLoadCaseType.LinearStatic;
                int subType = 0, dOpt = 0, auto = 0;
                eLoadPatternType dType = eLoadPatternType.Other;
                if (sap.LoadCases.GetTypeOAPI_1(name, ref cType, ref subType, ref dType, ref dOpt, ref auto) == 0)
                {
                    if (cType == eLoadCaseType.ResponseSpectrum)
                        rsCases.Add(name);
                    else if (cType == eLoadCaseType.LinearStatic && dType == eLoadPatternType.Quake)
                        staticSeis.Add(name);
                }
            }
        }

        // Cross-check LoadPatterns in case LinearStatic case wasn't tagged with DesignType=Quake
        int nLp = 0; string[] lpNames = Array.Empty<string>();
        if (sap.LoadPatterns.GetNameList(ref nLp, ref lpNames) == 0 && lpNames != null)
        {
            foreach (var lp in lpNames)
            {
                eLoadPatternType lt = eLoadPatternType.Other;
                if (sap.LoadPatterns.GetLoadType(lp, ref lt) == 0 && lt == eLoadPatternType.Quake)
                {
                    if (!staticSeis.Contains(lp, StringComparer.OrdinalIgnoreCase))
                        staticSeis.Add(lp);
                }
            }
        }

        int nCo = 0; string[] coNames = Array.Empty<string>();
        if (sap.RespCombo.GetNameList(ref nCo, ref coNames) == 0 && coNames != null)
        {
            foreach (var cn in coNames)
            {
                string u = cn.ToUpperInvariant();
                if (u.Contains("SERV") || u.Contains("SLS") || u == "D+L" || u == "DL" || u == "D+L+SDL")
                    servCombos.Add(cn);
            }
        }

        return (staticSeis, rsCases, servCombos);
    }

    private static List<string> GetAvailableTableKeys(cSapModel sap)
    {
        int n = 0;
        string[] keys = Array.Empty<string>(), names = Array.Empty<string>();
        int[] importTypes = Array.Empty<int>();
        try
        {
            if (sap.DatabaseTables.GetAvailableTables(ref n, ref keys, ref names, ref importTypes) == 0 && keys != null)
                return keys.Where(k => !string.IsNullOrWhiteSpace(k)).ToList();
        }
        catch { }
        return [];
    }

    private static List<Dictionary<string, string>> ReadAutoSeismicRows(cSapModel sap, List<string> availableTables)
    {
        var allRows = new List<Dictionary<string, string>>();
        var candidates = availableTables
            .Where(t => t.StartsWith("Load Pattern Definitions - Auto Seismic", StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (candidates.Count == 0)
        {
            candidates.AddRange([
                "Load Pattern Definitions - Auto Seismic - ASCE 7-22",
                "Load Pattern Definitions - Auto Seismic - ASCE 7-16",
                "Load Pattern Definitions - Auto Seismic - ASCE 7-10",
                "Load Pattern Definitions - Auto Seismic - Eurocode 8 2004",
                "Load Pattern Definitions - Auto Seismic - UBC 97"
            ]);
        }

        foreach (var tbl in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var rows = EtabsSession.GetTableRows(sap, tbl);
            if (rows.Count > 0) allRows.AddRange(rows);
        }
        return allRows;
    }

    private static string? ResolveDesignTableKey(List<string> availableTables, string prefix, string primaryCode, string fallbackCode)
    {
        if (!string.IsNullOrWhiteSpace(primaryCode))
        {
            string exact = prefix + primaryCode;
            var hit = availableTables.FirstOrDefault(t => t.Equals(exact, StringComparison.OrdinalIgnoreCase));
            if (hit != null) return hit;
        }
        if (!string.IsNullOrWhiteSpace(fallbackCode))
        {
            string exact = prefix + fallbackCode;
            var hit = availableTables.FirstOrDefault(t => t.Equals(exact, StringComparison.OrdinalIgnoreCase));
            if (hit != null) return hit;
        }
        var anyPrefix = availableTables.FirstOrDefault(t => t.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        if (anyPrefix != null) return anyPrefix;

        return !string.IsNullOrWhiteSpace(primaryCode) ? prefix + primaryCode : null;
    }

    private static List<Dictionary<string, string>> ReadPunchingShearRows(cSapModel sap, List<string> availableTables)
    {
        var candidates = new List<string>
        {
            "Concrete Slab Design - Punching Shear Data",
            "Concrete Slab Design - Punching Shear",
            "Punching Shear Check"
        };
        foreach (var t in availableTables.Where(k => k.Contains("Punching", StringComparison.OrdinalIgnoreCase)))
        {
            if (!candidates.Contains(t, StringComparer.OrdinalIgnoreCase))
                candidates.Add(t);
        }

        foreach (var key in candidates)
        {
            var rows = EtabsSession.GetTableRows(sap, key);
            if (rows.Count > 0) return rows;
        }
        return [];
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

        // Cache section -> eMatType so we accurately distinguish Concrete vs Steel frames!
        var secMatCache = new Dictionary<string, eMatType>(StringComparer.OrdinalIgnoreCase);
        eMatType GetSectionMatType(string secName)
        {
            if (string.IsNullOrWhiteSpace(secName)) return eMatType.Concrete;
            if (secMatCache.TryGetValue(secName, out var cached)) return cached;
            eMatType mt = eMatType.Concrete;
            try
            {
                string matName = "";
                if (sap.PropFrame.GetMaterial(secName, ref matName) == 0 && !string.IsNullOrWhiteSpace(matName))
                {
                    int sym = 0;
                    sap.PropMaterial.GetTypeOAPI(matName, ref mt, ref sym);
                }
            }
            catch { }
            secMatCache[secName] = mt;
            return mt;
        }

        int nF = 0; string[] fNames = Array.Empty<string>();
        sap.FrameObj.GetNameList(ref nF, ref fNames);
        var usedConcColSections = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var beamNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var fn in fNames)
        {
            string p1 = "", p2 = "", prop = "", sAuto = "";
            sap.FrameObj.GetPoints(fn, ref p1, ref p2);
            sap.FrameObj.GetSection(fn, ref prop, ref sAuto);
            double x1 = 0, y1 = 0, z1 = 0, x2 = 0, y2 = 0, z2 = 0;
            sap.PointObj.GetCoordCartesian(p1, ref x1, ref y1, ref z1, "Global");
            sap.PointObj.GetCoordCartesian(p2, ref x2, ref y2, ref z2, "Global");

            eMatType matType = GetSectionMatType(prop);
            bool isSteel = matType is eMatType.Steel or eMatType.ColdFormed;
            bool isVert = Math.Abs(x1 - x2) < 0.02 && Math.Abs(y1 - y2) < 0.02 && Math.Abs(z2 - z1) > 0.2;

            if (isSteel) g.SteelFrameCount++;

            if (isVert)
            {
                g.ColumnCount++;
                if (matType == eMatType.Concrete)
                {
                    g.ConcreteColumnCount++;
                    if (!string.IsNullOrWhiteSpace(prop)) usedConcColSections.Add(prop);
                }
            }
            else
            {
                g.BeamCount++;
                beamNames.Add(fn);
                if (matType == eMatType.Concrete) g.ConcreteBeamCount++;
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

        var secRows = EtabsSession.GetTableRows(sap, "Frame Section Property Definitions - Concrete Rectangular");
        var colSecRows = secRows.Where(r => usedConcColSections.Contains(r.GetValueOrDefault("Name", ""))).ToList();
        g.RigidZoneOverColumnsEnabled = colSecRows.Count == 0
            ? (g.ConcreteColumnCount > 0)
            : colSecRows.All(r => r.GetValueOrDefault("RigidZone", "").Equals("Yes", StringComparison.OrdinalIgnoreCase));

        var eloRows = EtabsSession.GetTableRows(sap, "Frame Assignments - End Length Offsets");
        if (eloRows.Count > 0)
            g.EndLengthRigidZoneFactor = eloRows.Select(r => ParseD(r.GetValueOrDefault("RigidFact", "0"))).Max();

        var famRows = EtabsSession.GetTableRows(sap, "Frame Assignments - Frame Auto Mesh Options");
        if (beamNames.Count > 0 && famRows.Count > 0)
        {
            int meshedBeams = famRows.Count(r =>
                beamNames.Contains(r.GetValueOrDefault("UniqueName", "")) &&
                (r.GetValueOrDefault("AutoMesh", "").Equals("Yes", StringComparison.OrdinalIgnoreCase) ||
                 r.GetValueOrDefault("AtIntJoints", "").Equals("Yes", StringComparison.OrdinalIgnoreCase)));
            g.FrameAutoMeshEnabled = meshedBeams >= Math.Max(1, beamNames.Count / 2);
        }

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
        if (g.ConcreteColumnCount > 0 && !g.RigidZoneOverColumnsEnabled) g.Findings.Add("Rigid Zone Over Columns is NOT enabled on all rectangular concrete column sections.");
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

    private static List<DeflectionRow> ReadPeakDeflections(cSapModel sap, List<string> serviceCombos)
    {
        var servSet = new HashSet<string>(serviceCombos, StringComparer.OrdinalIgnoreCase);
        if (servSet.Count == 0) { servSet.Add("SERV_DL"); servSet.Add("SBC_SERV_DL"); servSet.Add("Dead"); }

        var rows = EtabsSession.GetTableRows(sap, "Joint Displacements")
            .Where(r => servSet.Contains(r.GetValueOrDefault("OutputCase", "")))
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

    private static List<PlantedColumnCheckRow> ReadPlantedColumns(cSapModel sap, StructuralModelSpec spec, List<string> serviceCombos)
    {
        var plantedTargets = new List<(string StoryAbove, ColumnSpec Col)>();
        for (int i = 0; i < spec.Stories.Count - 1; i++)
        {
            string storyAbove = spec.Stories[i + 1].Name;
            foreach (var pc in spec.Stories[i].LevelColumns.Where(c => c.IsPlantedAbove))
                plantedTargets.Add((storyAbove, pc));
        }
        if (plantedTargets.Count == 0) return [];

        var servSet = new HashSet<string>(serviceCombos, StringComparer.OrdinalIgnoreCase);
        servSet.Add("SERV_DL"); servSet.Add("SBC_SERV_DL"); servSet.Add("Dead");

        var colForces = EtabsSession.GetTableRows(sap, "Element Forces - Columns")
            .Where(r => servSet.Contains(r.GetValueOrDefault("OutputCase", "")))
            .ToList();
        if (colForces.Count == 0) return [];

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

    private static (double LengthM, string Location) LocateFrame(cSapModel sap, string uniqueName, bool isBeam)
    {
        try
        {
            string p1 = "", p2 = "";
            if (sap.FrameObj.GetPoints(uniqueName, ref p1, ref p2) == 0)
            {
                double x1 = 0, y1 = 0, z1 = 0, x2 = 0, y2 = 0, z2 = 0;
                sap.PointObj.GetCoordCartesian(p1, ref x1, ref y1, ref z1, "Global");
                sap.PointObj.GetCoordCartesian(p2, ref x2, ref y2, ref z2, "Global");
                double len = isBeam
                    ? Math.Sqrt((x2 - x1) * (x2 - x1) + (y2 - y1) * (y2 - y1))
                    : Math.Abs(z2 - z1);
                string loc = isBeam ? $"({x1:F2},{y1:F2})->({x2:F2},{y2:F2})" : $"({x1:F2},{y1:F2})";
                return (len, loc);
            }
        }
        catch { }
        return (0.0, "");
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
