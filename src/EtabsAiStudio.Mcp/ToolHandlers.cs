using System.Text.Json;
using System.Text.Json.Nodes;
using EtabsAiStudio.Core.Codes;
using EtabsAiStudio.Core.Dxf;
using EtabsAiStudio.Core.Models;
using EtabsAiStudio.Core.Rendering;
using EtabsAiStudio.Core.Replay;
using EtabsAiStudio.Core.Reporting;
using EtabsAiStudio.Core.Topology;
using EtabsAiStudio.Core.Validation;
using EtabsAiStudio.Etabs;

namespace EtabsAiStudio.Mcp;

public static class ToolHandlers
{
    public static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    public static JsonNode ExecuteTool(string toolName, JsonObject args) => toolName switch
    {
        "etabs_status" => HandleEtabsStatus(),
        "code_list_packs" => HandleCodeListPacks(),
        "dxf_inspect_layers" => HandleDxfInspectLayers(args),
        "dxf_build_clean_spec" => HandleDxfBuildCleanSpec(args),
        "spec_validate_gate0" => HandleSpecValidateGate0(args),
        "etabs_build_model" => HandleEtabsBuildModel(args),
        "etabs_apply_code_loads" => HandleEtabsApplyCodeLoads(args),
        "etabs_update_sections" => HandleEtabsUpdateSections(args),
        "etabs_run_and_audit" => HandleEtabsRunAndAudit(args),
        "etabs_generate_report" => HandleEtabsGenerateReport(args),
        _ => throw new ArgumentException($"Unknown tool: {toolName}")
    };

    public static JsonNode HandleEtabsStatus()
    {
        var installs = EtabsResolver.DiscoverInstallations();
        var (running, activePath, ver) = EtabsSession.ProbeRunningInstance();
        var packs = CodePackRepository.LoadAll();

        return JsonSerializer.SerializeToNode(new
        {
            serverVersion = McpServer.ServerVersion,
            installedEtabs = installs.Select(i => new { i.Version, i.InstallDir, i.DllPath }).ToList(),
            liveInstance = new { isRunning = running, version = ver, activeModelPath = activePath },
            codesDirectory = CodePackRepository.FindCodesDirectory(),
            availableCodePacks = packs.Select(p => new { p.Id, p.Name, p.Country, cities = p.Cities.Keys.ToList() }).ToList()
        }, JsonOpts)!;
    }

    public static JsonNode HandleCodeListPacks()
    {
        var packs = CodePackRepository.LoadAll();
        return JsonSerializer.SerializeToNode(packs, JsonOpts)!;
    }

    public static JsonNode HandleDxfInspectLayers(JsonObject args)
    {
        var paths = args["dxfPaths"]?.AsArray()?.Select(n => n!.GetValue<string>()).ToList()
            ?? (args["dxfPath"] != null ? [args["dxfPath"]!.GetValue<string>()] : throw new ArgumentException("Provide 'dxfPaths' array or 'dxfPath'."));
        bool isTie = args["isTieBeamLevel"]?.GetValue<bool>() ?? false;

        var results = new List<object>();
        foreach (var p in paths)
        {
            var doc = DxfParser.Parse(p);
            var layers = LayerClassifier.ClassifyDocument(doc, isTie);
            results.Add(new
            {
                filePath = doc.FilePath,
                acadVersion = doc.AcadVersion,
                detectedUnits = doc.DetectedUnitName,
                scaleToMeters = doc.UnitScaleToMeters,
                boundingBox = new { doc.MinX, doc.MaxX, doc.MinY, doc.MaxY, widthM = Math.Round(doc.MaxX - doc.MinX, 2), depthM = Math.Round(doc.MaxY - doc.MinY, 2) },
                totalLines = doc.Lines.Count,
                totalPolylines = doc.Polylines.Count,
                totalCircles = doc.Circles.Count,
                layers = layers.Select(l => new
                {
                    l.LayerName,
                    role = l.Role.ToString(),
                    l.SectionName,
                    l.WidthM,
                    l.DepthOrThicknessM,
                    l.LineCount,
                    l.PolylineCount,
                    l.CircleCount
                }).ToList()
            });
        }
        return JsonSerializer.SerializeToNode(new { files = results }, JsonOpts)!;
    }

    public static JsonNode HandleDxfBuildCleanSpec(JsonObject args)
    {
        var storiesNode = args["stories"]?.AsArray()
            ?? throw new ArgumentException("'stories' array is required: [{ storyName, heightM, dxfPath, isTieBeamLevel?, isRoof? }]");

        var storyInputs = new List<StoryDxfInput>();
        foreach (var item in storiesNode)
        {
            var obj = item!.AsObject();
            Dictionary<string, string>? overrides = null;
            if (obj["layerOverrides"] is JsonObject lo)
            {
                overrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var kv in lo) overrides[kv.Key] = kv.Value!.GetValue<string>();
            }
            storyInputs.Add(new StoryDxfInput
            {
                StoryName = obj["storyName"]!.GetValue<string>(),
                HeightM = obj["heightM"]!.GetValue<double>(),
                DxfPath = obj["dxfPath"]!.GetValue<string>(),
                IsTieBeamLevel = obj["isTieBeamLevel"]?.GetValue<bool>() ?? false,
                IsRoof = obj["isRoof"]?.GetValue<bool>() ?? false,
                LiveLoadKnM2 = obj["liveLoadKnM2"]?.GetValue<double>(),
                FloorCoverKnM2 = obj["floorCoverKnM2"]?.GetValue<double>(),
                PartitionsKnM2 = obj["partitionsKnM2"]?.GetValue<double>(),
                LayerOverrides = overrides
            });
        }

        string outDir = args["outputDir"]?.GetValue<string>()
            ?? Path.Combine(Path.GetDirectoryName(storyInputs[0].DxfPath) ?? Directory.GetCurrentDirectory(), "etabs_ai_output");
        Directory.CreateDirectory(outDir);

        string? eventLogPath = args["eventLogPath"]?.GetValue<string>();
        bool resetEventLog = args["resetEventLog"]?.GetValue<bool>() ?? false;

        var opts = new TopologyOptions
        {
            ProjectName = args["projectName"]?.GetValue<string>() ?? "Structural_Project",
            CodePackId = args["codePackId"]?.GetValue<string>() ?? "sbc-301-304",
            City = args["city"]?.GetValue<string>() ?? "Jeddah",
            ConcreteFcuMpa = args["concreteFcuMpa"]?.GetValue<double>() ?? 35.0,
            RebarFyMpa = args["rebarFyMpa"]?.GetValue<double>() ?? 420.0,
            ExteriorWallLoadKnPerM = args["exteriorWallLoadKnPerM"]?.GetValue<double>() ?? 7.0,
            RoofParapetLoadKnPerM = args["roofParapetLoadKnPerM"]?.GetValue<double>() ?? 2.5,
            MinBeamLengthM = args["minBeamLengthM"]?.GetValue<double>() ?? 0.80,
            EnableSecondaryTJointReleases = args["enableSecondaryTJointReleases"]?.GetValue<bool>() ?? true
        };

        using var ev = EventLogWriter.Open(eventLogPath, opts.ProjectName, append: !resetEventLog);
        ev?.PhaseStart("DXF Topology Cleaning", "DXF-CLEAN", "ALL");

        var (spec, summaries) = AutoTopologyEngine.BuildFromDxfs(storyInputs, opts);
        if (ev != null)
        {
            int rawTotal = summaries.Sum(s => s.RawBeamCount);
            int cleanTotal = summaries.Sum(s => s.CleanBeamCount);
            int relTotal = summaries.Sum(s => s.SecondaryReleasesCount);
            ev.Chat("DXF-CLEAN", "GATE-0",
                $"Unified {rawTotal} raw DXF segments -> {cleanTotal} continuous unbroken girders across {spec.Stories.Count} stories ({relTotal} secondary T-joint M33 pins, 0 RIGID_ARM stubs).");
            ev.PhaseEnd();
        }

        var gate0 = TopologyGate0.Validate(spec, summaries, opts.MinBeamLengthM);
        EmitGate0Events(ev, gate0);

        string specPath = Path.Combine(outDir, "model_spec.json");
        File.WriteAllText(specPath, JsonSerializer.Serialize(spec, JsonOpts));

        string rendersDir = Path.Combine(outDir, "plan_renders");
        var renderedImages = PlanVisualizer.RenderAllStories(spec, rendersDir);

        return JsonSerializer.SerializeToNode(new
        {
            specPath,
            gate0Passed = gate0.Passed,
            totalErrors = gate0.TotalErrors,
            totalWarnings = gate0.TotalWarnings,
            gridXCount = spec.GridX.Count,
            gridYCount = spec.GridY.Count,
            storySummaries = summaries,
            checks = gate0.Checks,
            renderedPlanImages = renderedImages
        }, JsonOpts)!;
    }

    public static JsonNode HandleSpecValidateGate0(JsonObject args)
    {
        string specPath = args["specPath"]?.GetValue<string>() ?? throw new ArgumentException("'specPath' is required.");
        double minLen = args["minBeamLengthM"]?.GetValue<double>() ?? 0.80;
        string? eventLogPath = args["eventLogPath"]?.GetValue<string>();
        bool resetEventLog = args["resetEventLog"]?.GetValue<bool>() ?? false;

        var spec = JsonSerializer.Deserialize<StructuralModelSpec>(File.ReadAllText(specPath), JsonOpts)
            ?? throw new InvalidOperationException("Failed to deserialize StructuralModelSpec.");

        using var ev = EventLogWriter.Open(eventLogPath, spec.ProjectName, append: !resetEventLog);
        var gate0 = TopologyGate0.Validate(spec, null, minLen);
        EmitGate0Events(ev, gate0);

        File.WriteAllText(specPath, JsonSerializer.Serialize(spec, JsonOpts));
        return JsonSerializer.SerializeToNode(gate0, JsonOpts)!;
    }

    public static JsonNode HandleEtabsBuildModel(JsonObject args)
    {
        string specPath = args["specPath"]?.GetValue<string>() ?? throw new ArgumentException("'specPath' is required.");
        string outputEdbPath = args["outputEdbPath"]?.GetValue<string>() ?? throw new ArgumentException("'outputEdbPath' is required.");
        bool keepOpen = args["keepEtabsOpen"]?.GetValue<bool>() ?? false;
        string? eventLogPath = args["eventLogPath"]?.GetValue<string>();

        var spec = JsonSerializer.Deserialize<StructuralModelSpec>(File.ReadAllText(specPath), JsonOpts)
            ?? throw new InvalidOperationException("Failed to deserialize StructuralModelSpec.");
        var pack = CodePackRepository.LoadById(spec.CodePackId);

        using var session = EtabsSession.AttachOrStart(preferAttach: true, keepOpen: keepOpen);
        using var ev = EventLogWriter.Open(eventLogPath, spec.ProjectName, outputEdbPath, session.ProgramVersion, append: true);
        var result = EtabsModelBuilder.Build(session, spec, pack, outputEdbPath, ev);
        return JsonSerializer.SerializeToNode(result, JsonOpts)!;
    }

    public static JsonNode HandleEtabsApplyCodeLoads(JsonObject args)
    {
        string specPath = args["specPath"]?.GetValue<string>() ?? throw new ArgumentException("'specPath' is required.");
        string edbPath = args["edbPath"]?.GetValue<string>() ?? throw new ArgumentException("'edbPath' is required.");
        string? codePackId = args["codePackId"]?.GetValue<string>();
        string? city = args["city"]?.GetValue<string>();
        bool keepOpen = args["keepEtabsOpen"]?.GetValue<bool>() ?? false;
        string? eventLogPath = args["eventLogPath"]?.GetValue<string>();

        var spec = JsonSerializer.Deserialize<StructuralModelSpec>(File.ReadAllText(specPath), JsonOpts)
            ?? throw new InvalidOperationException("Failed to deserialize StructuralModelSpec.");
        var pack = CodePackRepository.LoadById(codePackId ?? spec.CodePackId);

        using var session = EtabsSession.AttachOrStart(preferAttach: true, keepOpen: keepOpen);
        session.EnsureModelOpen(edbPath);
        using var ev = EventLogWriter.Open(eventLogPath, spec.ProjectName, edbPath, session.ProgramVersion, append: true);

        var res = EtabsCodeApplier.Apply(session, spec, pack, city ?? spec.City, edbPath, ev);
        return JsonSerializer.SerializeToNode(res, JsonOpts)!;
    }

    public static JsonNode HandleEtabsUpdateSections(JsonObject args)
    {
        string? edbPath = args["edbPath"]?.GetValue<string>();
        string? outputEdbPath = args["outputEdbPath"]?.GetValue<string>();
        string codePackId = args["codePackId"]?.GetValue<string>() ?? "sbc-301-304";
        bool keepOpen = args["keepEtabsOpen"]?.GetValue<bool>() ?? false;
        string? eventLogPath = args["eventLogPath"]?.GetValue<string>();

        var upgradesNode = args["upgrades"]?.AsArray()
            ?? throw new ArgumentException("'upgrades' array is required: [{ frameNames? | oldSectionName?, storyFilter?, newSectionName, widthM?, depthM?, isCircular?, isColumn? }]");

        var upgrades = new List<SectionUpgradeRequest>();
        foreach (var item in upgradesNode)
        {
            var obj = item!.AsObject();
            upgrades.Add(new SectionUpgradeRequest
            {
                FrameNames = obj["frameNames"]?.AsArray()?.Select(x => x!.GetValue<string>()).ToList() ?? new(),
                OldSectionName = obj["oldSectionName"]?.GetValue<string>(),
                StoryFilter = obj["storyFilter"]?.GetValue<string>(),
                NewSectionName = obj["newSectionName"]?.GetValue<string>() ?? "",
                WidthM = obj["widthM"]?.GetValue<double>() ?? 0.0,
                DepthM = obj["depthM"]?.GetValue<double>() ?? 0.0,
                IsCircular = obj["isCircular"]?.GetValue<bool>() ?? false,
                IsColumn = obj["isColumn"]?.GetValue<bool>() ?? true,
                ConcreteMaterial = obj["concreteMaterial"]?.GetValue<string>()
            });
        }

        var pack = CodePackRepository.LoadById(codePackId);
        using var session = EtabsSession.AttachOrStart(preferAttach: true, keepOpen: keepOpen);
        if (!string.IsNullOrWhiteSpace(edbPath))
            session.EnsureModelOpen(edbPath);

        string saveTarget = string.IsNullOrWhiteSpace(outputEdbPath) ? (edbPath ?? "") : outputEdbPath!;
        using var ev = EventLogWriter.Open(eventLogPath, "section-upgrade", saveTarget, session.ProgramVersion, append: true);

        var res = EtabsSectionUpdater.UpdateSections(session, pack, upgrades, saveTarget, ev);
        return JsonSerializer.SerializeToNode(res, JsonOpts)!;
    }

    public static JsonNode HandleEtabsRunAndAudit(JsonObject args)
    {
        string? edbPath = args["edbPath"]?.GetValue<string>();
        string? specPath = args["specPath"]?.GetValue<string>();
        string? rawCodePackId = args["codePackId"]?.GetValue<string>();
        string? rawCity = args["city"]?.GetValue<string>();

        bool runAnalysis = args["runAnalysisAndDesign"]?.GetValue<bool>() ?? false;
        bool readOnly = args["readOnly"]?.GetValue<bool>() ?? !runAnalysis;
        if (readOnly && runAnalysis)
            throw new ArgumentException("Cannot combine readOnly=true with runAnalysisAndDesign=true. Set readOnly=false (with workOnCopy=true) to run analysis safely on a working copy.");

        bool workOnCopy = args["workOnCopy"]?.GetValue<bool>() ?? true;
        bool allowMods = args["allowModelModifications"]?.GetValue<bool>() ?? false;
        bool autoScaleRs = args["autoScaleResponseSpectrum"]?.GetValue<bool>() ?? false;
        bool saveChanges = args["saveChanges"]?.GetValue<bool>() ?? false;
        string? outputEdbPath = args["outputEdbPath"]?.GetValue<string>();
        double? cdOverride = args["cdOverride"]?.GetValue<double>();
        double? ieOverride = args["ieOverride"]?.GetValue<double>();
        double? driftLimitOverride = args["driftLimitOverride"]?.GetValue<double>();

        string? outputAuditJson = args["outputAuditJsonPath"]?.GetValue<string>();
        bool keepOpen = args["keepEtabsOpen"]?.GetValue<bool>() ?? false;
        string? eventLogPath = args["eventLogPath"]?.GetValue<string>();
        bool finishEventLog = args["finishEventLog"]?.GetValue<bool>() ?? false;

        StructuralModelSpec? spec = null;
        if (!string.IsNullOrWhiteSpace(specPath) && File.Exists(specPath))
        {
            spec = JsonSerializer.Deserialize<StructuralModelSpec>(File.ReadAllText(specPath), JsonOpts);
            if (spec != null && string.IsNullOrWhiteSpace(rawCodePackId)) rawCodePackId = spec.CodePackId;
            if (spec != null && string.IsNullOrWhiteSpace(rawCity)) rawCity = spec.City;
        }

        bool codePackExplicit = !string.IsNullOrWhiteSpace(rawCodePackId)
            && !rawCodePackId.Equals("auto-detected", StringComparison.OrdinalIgnoreCase);
        var pack = codePackExplicit
            ? CodePackRepository.LoadById(rawCodePackId!)
            : CodePackRepository.CreateNeutralModelNativePack();
        string city = !string.IsNullOrWhiteSpace(rawCity)
            ? rawCity!
            : (codePackExplicit ? (pack.Cities.Keys.FirstOrDefault() ?? "Unspecified") : "Unspecified");

        var auditOpts = new AuditOptions
        {
            ReadOnly = readOnly,
            RunAnalysisAndDesign = runAnalysis,
            WorkOnCopy = workOnCopy,
            AllowModelModifications = allowMods,
            AutoScaleResponseSpectrum = autoScaleRs,
            SaveChanges = saveChanges,
            OutputEdbPath = outputEdbPath,
            CdOverride = cdOverride,
            IeOverride = ieOverride,
            DriftLimitOverride = driftLimitOverride
        };

        string? targetOpenPath = edbPath;
        string? backupPath = null;
        if (!string.IsNullOrWhiteSpace(edbPath))
        {
            var prepared = EtabsQaAuditor.PrepareSafeAuditPath(edbPath, auditOpts);
            targetOpenPath = prepared.TargetEdbPath;
            backupPath = prepared.BackupPath;
        }

        using var session = EtabsSession.AttachOrStart(preferAttach: true, keepOpen: keepOpen);
        if (!string.IsNullOrWhiteSpace(targetOpenPath))
            session.EnsureModelOpen(targetOpenPath);

        using var ev = EventLogWriter.Open(eventLogPath, spec?.ProjectName ?? "etabs-qa-audit", targetOpenPath, session.ProgramVersion, append: true);
        var audit = EtabsQaAuditor.RunAndAudit(
            session, pack, city, spec, auditOpts,
            codePackExplicitlyProvided: codePackExplicit,
            originalInputPath: edbPath,
            backupPath: backupPath,
            ev: ev);

        if (ev != null && finishEventLog)
        {
            ev.RunEnd(audit.OverallStatus, targetOpenPath, new Dictionary<string, object?>
            {
                ["audit_mode"] = audit.AuditMode,
                ["original_untouched"] = audit.OriginalModelUntouched,
                ["analysis_passed"] = audit.AnalysisPassed,
                ["design_passed"] = audit.DesignPassed,
                ["has_incomplete_checks"] = audit.HasIncompleteChecks,
                ["cols_passed"] = audit.ColumnDesign.Passed,
                ["cols_total"] = audit.ColumnDesign.Total,
                ["beams_passed"] = audit.BeamDesign.Passed,
                ["beams_total"] = audit.BeamDesign.Total,
                ["walls_status"] = audit.ShearWallDesign.Status,
                ["steel_status"] = audit.SteelFrameDesign.Status
            });
        }

        if (!string.IsNullOrWhiteSpace(outputAuditJson))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputAuditJson))!);
            File.WriteAllText(outputAuditJson, JsonSerializer.Serialize(audit, JsonOpts));
        }

        return JsonSerializer.SerializeToNode(audit, JsonOpts)!;
    }

    public static JsonNode HandleEtabsGenerateReport(JsonObject args)
    {
        string auditJsonPath = args["auditJsonPath"]?.GetValue<string>() ?? throw new ArgumentException("'auditJsonPath' is required.");
        string outputDir = args["outputDir"]?.GetValue<string>() ?? Path.GetDirectoryName(Path.GetFullPath(auditJsonPath))!;
        string? specPath = args["specPath"]?.GetValue<string>();
        var images = args["planImagePaths"]?.AsArray()?.Select(x => x!.GetValue<string>()).ToList();

        var audit = JsonSerializer.Deserialize<EtabsQaAuditReport>(File.ReadAllText(auditJsonPath), JsonOpts)
            ?? throw new InvalidOperationException("Failed to deserialize EtabsQaAuditReport.");
        StructuralModelSpec? spec = (!string.IsNullOrWhiteSpace(specPath) && File.Exists(specPath))
            ? JsonSerializer.Deserialize<StructuralModelSpec>(File.ReadAllText(specPath), JsonOpts)
            : null;

        var (mdPath, htmlPath) = QaReportGenerator.Generate(audit, spec, outputDir, images);
        return JsonSerializer.SerializeToNode(new { markdownPath = mdPath, htmlPath }, JsonOpts)!;
    }

    private static void EmitGate0Events(EventLogWriter? ev, Gate0AuditReport gate0)
    {
        if (ev == null) return;
        ev.PhaseStart("Gate 0 Topology Verification", "GATE-0", "ALL");
        foreach (var c in gate0.Checks)
        {
            ev.Check(c.Code, c.Passed, "GATE-0", "ALL",
                $"{c.Name}: {c.IssueCount} issue(s)" + (c.Details.Count > 0 ? $" ({c.Details[0]})" : ""));
        }
        ev.Chat("GATE-0", "ETABS-API",
            gate0.Passed
                ? $"GATE 0 PASSED (10/10 invariants, 0 errors, {gate0.TotalWarnings} warnings). Cleared for CSI ETABS build."
                : $"GATE 0 BLOCKED ({gate0.TotalErrors} errors). Fix topology before sending geometry to ETABS.");
        ev.PhaseEnd(gate0.Passed ? "Committed" : "Blocked");
    }
}
