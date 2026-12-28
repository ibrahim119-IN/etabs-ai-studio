namespace EtabsAiStudio.Core.Reporting;

/// <summary>
/// Explicit safety & execution options for ETABS QA auditing (v2.1.0).
/// Safe-by-default: ReadOnly=true, AllowModelModifications=false, SaveChanges=false, WorkOnCopy=true.
/// NEVER overwrites or mutates an engineer's original .edb model unless explicitly opted in.
/// </summary>
public sealed class AuditOptions
{
    /// <summary>
    /// When true (DEFAULT), strictly reads existing ETABS model & result tables:
    /// NEVER unlocks the model, NEVER modifies modes/RS scales, NEVER runs analysis, NEVER calls File.Save.
    /// </summary>
    public bool ReadOnly { get; set; } = true;

    /// <summary>
    /// Run ETABS analysis and design before auditing. Automatically implies ReadOnly=false.
    /// When edbPath is provided and WorkOnCopy=true (default), analysis runs on a safe copy leaving the original .edb untouched.
    /// </summary>
    public bool RunAnalysisAndDesign { get; set; } = false;

    /// <summary>
    /// When true (DEFAULT when edbPath is provided and ReadOnly=false), copies the input .edb to OutputEdbPath
    /// (or &lt;name&gt;_audit_copy.edb) before opening/analyzing so the original file is never touched.
    /// </summary>
    public bool WorkOnCopy { get; set; } = true;

    /// <summary>
    /// Explicit permission to unlock the model and modify Modal mode count (up to 96) or RS scale factors during analysis.
    /// DEFAULT FALSE: auditor reports modal/RS deficiencies and recommendations without mutating load cases.
    /// </summary>
    public bool AllowModelModifications { get; set; } = false;

    /// <summary>
    /// Legacy alias honored ONLY when AllowModelModifications=true.
    /// </summary>
    public bool AutoScaleResponseSpectrum { get; set; } = false;

    /// <summary>
    /// Explicit permission to save changes back to disk when ReadOnly=false.
    /// When saving over an existing file, an automatic timestamped .bak backup is created first.
    /// </summary>
    public bool SaveChanges { get; set; } = false;

    /// <summary>Optional explicit path for the working copy / saved .edb output.</summary>
    public string? OutputEdbPath { get; set; }

    /// <summary>Optional explicit override for Deflection Amplification Factor Cd (otherwise read from model Auto Seismic table first).</summary>
    public double? CdOverride { get; set; }

    /// <summary>Optional explicit override for Seismic Importance Factor Ie (otherwise read from model Auto Seismic table first).</summary>
    public double? IeOverride { get; set; }

    /// <summary>Optional explicit override for allowable inelastic story drift ratio (e.g. 0.020 or 0.015).</summary>
    public double? DriftLimitOverride { get; set; }
}

public static class CheckStatus
{
    public const string Pass = "PASS";
    public const string Fail = "FAIL";
    public const string Warning = "WARNING";
    public const string NotEvaluated = "NOT_EVALUATED";
    public const string NotCalculated = "NOT_CALCULATED";
    public const string NotApplicable = "NOT_APPLICABLE";
}

public sealed class EtabsQaAuditReport
{
    public DateTime GeneratedAtUtc { get; set; } = DateTime.UtcNow;
    public string ModelPath { get; set; } = "";
    public string OriginalModelPath { get; set; } = "";
    public string AuditedModelPath { get; set; } = "";
    public string? BackupPath { get; set; }
    public string AuditMode { get; set; } = "ReadOnly"; // ReadOnly | AnalyzeOnCopy | AnalyzeInPlace
    public bool ModelModified { get; set; }
    public bool ModelSaved { get; set; }
    public bool OriginalModelUntouched { get; set; } = true;

    public string EtabsVersion { get; set; } = "";
    public string CodePackId { get; set; } = "";
    public string CodePackName { get; set; } = "";
    public string City { get; set; } = "";
    public bool CodePackExplicitlyProvided { get; set; }

    public string ActiveConcreteDesignCode { get; set; } = "";
    public string ActiveSteelDesignCode { get; set; } = "";
    public string ActiveShearWallDesignCode { get; set; } = "";

    public double CdUsed { get; set; }
    public double IeUsed { get; set; } = 1.0;
    public string CdSource { get; set; } = ""; // ParameterOverride | ModelAutoSeismicTable | CodePackFallback
    public string DriftStatus { get; set; } = CheckStatus.NotEvaluated;

    /// <summary>True ONLY when BOTH Analysis checks AND all applicable Design checks pass with zero failures AND zero incomplete required checks.</summary>
    public bool OverallPassed { get; set; }
    /// <summary>True ONLY when geometry integrity, zero analysis errors, modal mass >= limit, seismic scaling (or ELF-only), and story drifts are evaluated and pass.</summary>
    public bool AnalysisPassed { get; set; }
    /// <summary>True ONLY when every applicable Concrete/Steel/ShearWall/Punching design check is evaluated and passes with zero failures.</summary>
    public bool DesignPassed { get; set; }
    /// <summary>True whenever any required analysis or design check could not be evaluated (empty tables / unrun design / N/C punching).</summary>
    public bool HasIncompleteChecks { get; set; }
    /// <summary>Explicit human-readable status: PASS | ANALYSIS PASS / DESIGN REVIEW REQUIRED | INCOMPLETE / NOT FULLY VERIFIED | FAIL.</summary>
    public string OverallStatus { get; set; } = "INCOMPLETE / NOT FULLY VERIFIED";

    public ModelGeometryAudit Geometry { get; set; } = new();
    public List<string> AnalysisMessages { get; set; } = new();
    public int AnalysisWarningOrErrorCount { get; set; }

    public ModalAuditResult Modal { get; set; } = new();
    public List<BaseReactionRow> BaseReactions { get; set; } = new();
    public SeismicScalingAudit SeismicScaling { get; set; } = new();
    public List<StoryDriftRow> StoryDrifts { get; set; } = new();
    public List<TorsionalIrregularityRow> TorsionalChecks { get; set; } = new();
    public List<DeflectionRow> PeakDeflections { get; set; } = new();
    public List<PlantedColumnCheckRow> PlantedColumns { get; set; } = new();

    public FrameDesignAudit BeamDesign { get; set; } = new();
    public FrameDesignAudit ColumnDesign { get; set; } = new();
    public FrameDesignAudit ShearWallDesign { get; set; } = new();
    public FrameDesignAudit SteelFrameDesign { get; set; } = new();
    public PunchingShearAudit PunchingShear { get; set; } = new();
    public List<string> Recommendations { get; set; } = new();
}

public sealed class ModelGeometryAudit
{
    public int StoryCount { get; set; }
    public int ColumnCount { get; set; }
    public int BeamCount { get; set; }
    public int ConcreteColumnCount { get; set; }
    public int ConcreteBeamCount { get; set; }
    public int SteelFrameCount { get; set; }
    public int SlabCount { get; set; }
    public int WallCount { get; set; }
    public int OpeningCount { get; set; }
    public int RigidArmStubCount { get; set; }
    public int ShortBeamUnder70CmCount { get; set; }
    public bool RigidZoneOverColumnsEnabled { get; set; }
    public bool FrameAutoMeshEnabled { get; set; }
    public bool PDeltaEnabled { get; set; }
    public double EndLengthRigidZoneFactor { get; set; }
    public List<string> Findings { get; set; } = new();
}

public sealed class PunchingShearAudit
{
    public int Total { get; set; }
    public int Passed { get; set; }
    public int Failed { get; set; }
    public int NotCalculated { get; set; }
    public double MaxRatio { get; set; }
    public string Status { get; set; } = CheckStatus.NotEvaluated;
    public List<string> NotCalculatedPoints { get; set; } = new();
    public List<PunchingShearFailure> Failures { get; set; } = new();
}

public sealed class PunchingShearFailure
{
    public string Story { get; set; } = "";
    public string PointName { get; set; } = "";
    public double Ratio { get; set; }
    public string Status { get; set; } = "";
}

public sealed class ModalAuditResult
{
    public int ModesComputed { get; set; }
    public double T1Seconds { get; set; }
    public double T2Seconds { get; set; }
    public double T3Seconds { get; set; }
    public double CumulativeUx { get; set; }
    public double CumulativeUy { get; set; }
    public double CumulativeRz { get; set; }
    public double MinRequired { get; set; } = 0.90;
    public string Status => ModesComputed == 0
        ? CheckStatus.NotEvaluated
        : (Passed ? CheckStatus.Pass : CheckStatus.Fail);
    public bool Passed => ModesComputed > 0 && CumulativeUx >= MinRequired && CumulativeUy >= MinRequired;
}

public sealed class BaseReactionRow
{
    public string OutputCase { get; set; } = "";
    public double FxKn { get; set; }
    public double FyKn { get; set; }
    public double FzKn { get; set; }
}

public sealed class SeismicScalingAudit
{
    public string StaticXCaseName { get; set; } = "";
    public string StaticYCaseName { get; set; } = "";
    public string DynamicXCaseName { get; set; } = "";
    public string DynamicYCaseName { get; set; } = "";
    public List<string> DiscoveredStaticSeismicCases { get; set; } = new();
    public List<string> DiscoveredResponseSpectrumCases { get; set; } = new();
    public double StaticEqxKn { get; set; }
    public double StaticEqyKn { get; set; }
    public double DynamicRsxKn { get; set; }
    public double DynamicRsyKn { get; set; }
    public double FinalScaleFactorX { get; set; }
    public double FinalScaleFactorY { get; set; }
    public string Status { get; set; } = CheckStatus.NotEvaluated;
    public string Notes { get; set; } = "";
    public bool Passed { get; set; }
}

public sealed class StoryDriftRow
{
    public string Story { get; set; } = "";
    public string GoverningCase { get; set; } = "";
    public string Direction { get; set; } = "";
    public double ElasticDrift { get; set; }
    public double InelasticDrift { get; set; }
    public double Limit { get; set; } = 0.020;
    public bool Passed => InelasticDrift <= Limit;
}

public sealed class TorsionalIrregularityRow
{
    public string Story { get; set; } = "";
    public string LoadCase { get; set; } = "";
    public string Direction { get; set; } = "";
    public double MaxDrift { get; set; }
    public double AvgDrift { get; set; }
    public double Ratio { get; set; }
    public string Classification { get; set; } = "Regular"; // Regular | Torsionally Irregular (>1.2) | Extreme Irregular (>1.4)
}

public sealed class DeflectionRow
{
    public string Story { get; set; } = "";
    public string Joint { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    public double UzMm { get; set; }
}

public sealed class PlantedColumnCheckRow
{
    public string Story { get; set; } = "";
    public string UniqueName { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    public double ServiceAxialKn { get; set; }
    public bool LoadTransferred => Math.Abs(ServiceAxialKn) > 1.0;
}

public sealed class FrameDesignAudit
{
    public string DesignCodeUsed { get; set; } = "";
    public int ExpectedElementCount { get; set; }
    public int Total { get; set; }
    public int Passed { get; set; }
    public int Failed { get; set; }
    public string Status { get; set; } = CheckStatus.NotEvaluated;
    public bool PassedCheck => Status is CheckStatus.Pass or CheckStatus.NotApplicable;
    public List<FailedFrameItem> Failures { get; set; } = new();
}

public sealed class FailedFrameItem
{
    public string Story { get; set; } = "";
    public string UniqueName { get; set; } = "";
    public string Section { get; set; } = "";
    public double LengthM { get; set; }
    public string Location { get; set; } = "";
    public string Combo { get; set; } = "";
    public string Message { get; set; } = "";
}
