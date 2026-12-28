using EtabsAiStudio.Core.Codes;
using EtabsAiStudio.Core.Reporting;
using Xunit;

namespace EtabsAiStudio.Tests;

/// <summary>
/// Pure zero-COM unit tests proving ZERO false passes across all 10 QA audit fixes in v2.1.0.
/// Runs both locally and in GitHub Actions CI without requiring ETABSv1.dll.
/// </summary>
public sealed class QaAuditEvaluatorTests
{
    [Fact]
    public void AuditOptions_DefaultsAreStrictlyReadOnlyAndNonMutating()
    {
        var opts = new AuditOptions();
        Assert.True(opts.ReadOnly);
        Assert.False(opts.RunAnalysisAndDesign);
        Assert.True(opts.WorkOnCopy);
        Assert.False(opts.AllowModelModifications);
        Assert.False(opts.AutoScaleResponseSpectrum);
        Assert.False(opts.SaveChanges);
    }

    [Fact]
    public void EmptyDesignTables_NeverPass_MarksIncomplete()
    {
        var pack = CodePackRepository.CreateNeutralModelNativePack();
        var report = new EtabsQaAuditReport
        {
            AuditMode = "ReadOnly",
            Geometry = new ModelGeometryAudit
            {
                StoryCount = 4, ColumnCount = 24, ConcreteColumnCount = 24,
                BeamCount = 40, ConcreteBeamCount = 40, SlabCount = 12,
                RigidZoneOverColumnsEnabled = true, FrameAutoMeshEnabled = true, PDeltaEnabled = true
            },
            Modal = new ModalAuditResult { ModesComputed = 30, CumulativeUx = 0.95, CumulativeUy = 0.94, MinRequired = 0.90 },
            SeismicScaling = new SeismicScalingAudit { Status = CheckStatus.Pass, Passed = true },
            DriftStatus = CheckStatus.Pass,
            ColumnDesign = QaAuditEvaluator.EvaluateFrameDesignTable([], expectedElementCount: 24, "ACI 318-19", isBeam: false),
            BeamDesign = QaAuditEvaluator.EvaluateFrameDesignTable([], expectedElementCount: 40, "ACI 318-19", isBeam: true),
            ShearWallDesign = QaAuditEvaluator.EvaluateShearWallDesignTable([], expectedWallCount: 0, "ACI 318-19"),
            SteelFrameDesign = QaAuditEvaluator.EvaluateFrameDesignTable([], expectedElementCount: 0, "", isBeam: false),
            PunchingShear = QaAuditEvaluator.EvaluatePunchingShear([], slabCount: 12, columnCount: 24)
        };

        QaAuditEvaluator.ComputeVerdictAndRecommendations(report, pack);

        Assert.Equal(CheckStatus.NotEvaluated, report.ColumnDesign.Status);
        Assert.Equal(CheckStatus.NotEvaluated, report.BeamDesign.Status);
        Assert.Equal(CheckStatus.NotApplicable, report.ShearWallDesign.Status);
        Assert.Equal(CheckStatus.NotApplicable, report.SteelFrameDesign.Status);
        Assert.False(report.DesignPassed);
        Assert.False(report.OverallPassed);
        Assert.True(report.HasIncompleteChecks);
        Assert.Equal("INCOMPLETE / NOT FULLY VERIFIED", report.OverallStatus);
    }

    [Fact]
    public void CustomSeismicCaseNames_AutoDiscoveredAndEvaluatedWithoutHardcoding()
    {
        var reactions = new List<BaseReactionRow>
        {
            new() { OutputCase = "Dead", FxKn = 0, FyKn = 0, FzKn = 12000 },
            new() { OutputCase = "EX_STAT", FxKn = -950, FyKn = -12, FzKn = 0 },
            new() { OutputCase = "EY_STAT", FxKn = -15, FyKn = -920, FzKn = 0 },
            new() { OutputCase = "SPEC_X", FxKn = 760, FyKn = 45, FzKn = 0 }, // 80% of 950 -> FAIL under 100%!
            new() { OutputCase = "SPEC_Y", FxKn = 30, FyKn = 930, FzKn = 0 }
        };

        var scaling = QaAuditEvaluator.EvaluateSeismicScaling(
            reactions,
            discoveredStaticSeismicCases: ["EX_STAT", "EY_STAT"],
            discoveredRsCases: ["SPEC_X", "SPEC_Y"],
            minRsToStaticRatio: 1.00);

        Assert.Equal("EX_STAT", scaling.StaticXCaseName);
        Assert.Equal("EY_STAT", scaling.StaticYCaseName);
        Assert.Equal("SPEC_X", scaling.DynamicXCaseName);
        Assert.Equal("SPEC_Y", scaling.DynamicYCaseName);
        Assert.Equal(CheckStatus.Fail, scaling.Status);
        Assert.False(scaling.Passed);

        // Now verify Story Drifts uses EX_STAT / SPEC_X and applies Cd/Ie accurately
        var rawDrifts = new List<Dictionary<string, string>>
        {
            new() { ["Story"] = "Story1", ["OutputCase"] = "EX_STAT", ["Direction"] = "X", ["Drift"] = "0.0050" },
            new() { ["Story"] = "Story2", ["OutputCase"] = "SPEC_Y",  ["Direction"] = "Y", ["Drift"] = "0.0040" }
        };
        var (rows, status) = QaAuditEvaluator.EvaluateStoryDrifts(
            rawDrifts,
            lateralSeismicCaseNames: ["EX_STAT", "EY_STAT", "SPEC_X", "SPEC_Y"],
            cd: 5.0, ie: 1.0, driftLimit: 0.020, storyCount: 2);

        Assert.Equal(2, rows.Count);
        Assert.Equal(CheckStatus.Fail, status); // Story1: 0.0050 * 5.0 = 0.025 > 0.020 -> FAIL!
        Assert.Equal(0.025, rows.First(r => r.Story == "Story1").InelasticDrift, 5);
    }

    [Fact]
    public void EmptyStoryDrifts_AndMissingSeismicReactions_NeverReturnPass()
    {
        var scaling = QaAuditEvaluator.EvaluateSeismicScaling([], [], [], 1.0);
        Assert.Equal(CheckStatus.NotEvaluated, scaling.Status);
        Assert.False(scaling.Passed);

        var (rows, driftStatus) = QaAuditEvaluator.EvaluateStoryDrifts([], ["EX", "EY"], 4.5, 1.0, 0.020, storyCount: 5);
        Assert.Empty(rows);
        Assert.Equal(CheckStatus.NotEvaluated, driftStatus);
    }

    [Fact]
    public void PunchingShear_NotCalculatedNeverCountsAsPassed()
    {
        var ncRows = new List<Dictionary<string, string>>
        {
            new() { ["Story"] = "GF", ["UniqueName"] = "P1", ["Ratio"] = "N/C", ["Status"] = "Not Calculated" },
            new() { ["Story"] = "GF", ["UniqueName"] = "P2", ["Ratio"] = "N/C", ["Status"] = "N/C" }
        };
        var allNc = QaAuditEvaluator.EvaluatePunchingShear(ncRows, slabCount: 4, columnCount: 16);
        Assert.Equal(2, allNc.Total);
        Assert.Equal(0, allNc.Passed);
        Assert.Equal(0, allNc.Failed);
        Assert.Equal(2, allNc.NotCalculated);
        Assert.Equal(CheckStatus.NotCalculated, allNc.Status);

        // Mixed: 1 pass + 1 N/C -> WARNING, Passed=1 (NOT 2!)
        var mixedRows = new List<Dictionary<string, string>>
        {
            new() { ["Story"] = "GF", ["UniqueName"] = "P1", ["Ratio"] = "0.62", ["Status"] = "OK" },
            new() { ["Story"] = "GF", ["UniqueName"] = "P2", ["Ratio"] = "N/C",  ["Status"] = "N/C" }
        };
        var mixed = QaAuditEvaluator.EvaluatePunchingShear(mixedRows, slabCount: 4, columnCount: 16);
        Assert.Equal(1, mixed.Passed);
        Assert.Equal(1, mixed.NotCalculated);
        Assert.Equal(CheckStatus.Warning, mixed.Status);

        // Empty table on a flat-slab system (SlabCount>0, ColumnCount>0, ConcreteBeamCount=0) MUST fail DesignPassed
        var emptyFlat = QaAuditEvaluator.EvaluatePunchingShear([], slabCount: 4, columnCount: 16);
        Assert.Equal(CheckStatus.NotEvaluated, emptyFlat.Status);
        var flatRep = new EtabsQaAuditReport
        {
            Geometry = new ModelGeometryAudit { StoryCount = 2, ColumnCount = 16, ConcreteColumnCount = 16, ConcreteBeamCount = 0, SlabCount = 4 },
            Modal = new ModalAuditResult { ModesComputed = 20, CumulativeUx = 0.95, CumulativeUy = 0.95 },
            SeismicScaling = new SeismicScalingAudit { Status = CheckStatus.Pass, Passed = true },
            DriftStatus = CheckStatus.Pass,
            ColumnDesign = new FrameDesignAudit { Total = 16, Passed = 16, Status = CheckStatus.Pass },
            BeamDesign = new FrameDesignAudit { Status = CheckStatus.NotApplicable },
            ShearWallDesign = new FrameDesignAudit { Status = CheckStatus.NotApplicable },
            SteelFrameDesign = new FrameDesignAudit { Status = CheckStatus.NotApplicable },
            PunchingShear = emptyFlat
        };
        QaAuditEvaluator.ComputeVerdictAndRecommendations(flatRep, CodePackRepository.CreateNeutralModelNativePack());
        Assert.False(flatRep.DesignPassed);
        Assert.False(flatRep.OverallPassed);
    }

    [Fact]
    public void ResolveDriftFactors_PrefersOverrideThenModelAutoSeismicThenFallback()
    {
        var pack = CodePackRepository.LoadById("sbc-301-304"); // default Cd=2.5, Ie=1.0
        var modelAutoSeis = new List<Dictionary<string, string>>
        {
            new() { ["Name"] = "EX", ["Cd"] = "5.0", ["I"] = "1.25" },
            new() { ["Name"] = "EY", ["Cd"] = "4.5", ["I"] = "1.25" }
        };

        var (cdModel, ieModel, srcModel) = QaAuditEvaluator.ResolveDriftFactors(new AuditOptions(), modelAutoSeis, pack);
        Assert.Equal(5.0, cdModel);
        Assert.Equal(1.25, ieModel);
        Assert.Equal("ModelAutoSeismicTable", srcModel);

        var (cdOv, ieOv, srcOv) = QaAuditEvaluator.ResolveDriftFactors(new AuditOptions { CdOverride = 5.5, IeOverride = 1.5 }, modelAutoSeis, pack);
        Assert.Equal(5.5, cdOv);
        Assert.Equal(1.5, ieOv);
        Assert.Equal("ParameterOverride", srcOv);

        var (cdFb, ieFb, srcFb) = QaAuditEvaluator.ResolveDriftFactors(new AuditOptions(), [], pack);
        Assert.Equal(pack.Seismic.Cd, cdFb);
        Assert.Equal(pack.Seismic.ImportanceIe, ieFb);
        Assert.Equal("CodePackFallback", srcFb);
    }

    [Fact]
    public void ShearWallAndSteelDesign_EmptyOrFailedBlocksDesignPassed()
    {
        var wallFailRows = new List<Dictionary<string, string>>
        {
            new() { ["Story"] = "Story1", ["Pier"] = "P1", ["D/C Ratio"] = "1.28", ["ErrMsg"] = "Overstressed" },
            new() { ["Story"] = "Story1", ["Pier"] = "P2", ["D/C Ratio"] = "0.72", ["ErrMsg"] = "No Message" }
        };
        var wallRes = QaAuditEvaluator.EvaluateShearWallDesignTable(wallFailRows, expectedWallCount: 8, "ACI 318-19");
        Assert.Equal(2, wallRes.Total);
        Assert.Equal(1, wallRes.Passed);
        Assert.Equal(1, wallRes.Failed);
        Assert.Equal(CheckStatus.Fail, wallRes.Status);
        Assert.False(wallRes.PassedCheck);

        // Steel model with 10 steel frames but 0 steel design rows -> NOT_EVALUATED (NEVER PASS!)
        var steelEmpty = QaAuditEvaluator.EvaluateFrameDesignTable([], expectedElementCount: 10, "AISC 360-16", isBeam: true);
        Assert.Equal(CheckStatus.NotEvaluated, steelEmpty.Status);
        Assert.False(steelEmpty.PassedCheck);

        // Steel design with ratio > 1.0 -> FAIL
        var steelRows = new List<Dictionary<string, string>>
        {
            new() { ["Story"] = "Roof", ["UniqueName"] = "B101", ["DesignSect"] = "W14x30", ["Ratio"] = "1.14", ["ErrMsg"] = "No Message" }
        };
        var steelFail = QaAuditEvaluator.EvaluateFrameDesignTable(steelRows, expectedElementCount: 1, "AISC 360-16", isBeam: true);
        Assert.Equal(1, steelFail.Failed);
        Assert.Equal(CheckStatus.Fail, steelFail.Status);
    }

    [Fact]
    public void CodePacks_IncludeUaeAbuDhabiAndRejectUnknownIdExplicitly()
    {
        var packs = CodePackRepository.LoadAll();
        Assert.True(packs.Count >= 4);

        var uae = CodePackRepository.LoadById("uae-adibc-asce-7");
        Assert.Equal("United Arab Emirates", uae.Country);
        Assert.True(uae.Cities.ContainsKey("AbuDhabi"));
        Assert.True(uae.Cities.ContainsKey("Dubai"));
        Assert.True(uae.Cities.ContainsKey("Sharjah"));
        Assert.True(uae.Cities.ContainsKey("Fujairah"));

        var aci = CodePackRepository.LoadById("aci-318-19-asce-7-22");
        Assert.Equal("ASCE 7-22", aci.EtabsAutoSeismicCode);
        Assert.True(aci.Cities.ContainsKey("AbuDhabi"));

        var neutral = CodePackRepository.LoadById("auto-detected");
        Assert.Equal("auto-detected", neutral.Id);
        Assert.Equal("Unspecified", neutral.Country);

        Assert.Throws<ArgumentException>(() => CodePackRepository.LoadById("nonexistent-code-999"));
    }
}
