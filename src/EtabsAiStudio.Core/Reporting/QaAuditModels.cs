namespace EtabsAiStudio.Core.Reporting;

public sealed class EtabsQaAuditReport
{
    public DateTime GeneratedAtUtc { get; set; } = DateTime.UtcNow;
    public string ModelPath { get; set; } = "";
    public string EtabsVersion { get; set; } = "";
    public string CodePackId { get; set; } = "";
    public string CodePackName { get; set; } = "";
    public string City { get; set; } = "";
    public bool OverallPassed { get; set; }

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
    public List<string> Recommendations { get; set; } = new();
}

public sealed class ModelGeometryAudit
{
    public int StoryCount { get; set; }
    public int ColumnCount { get; set; }
    public int BeamCount { get; set; }
    public int SlabCount { get; set; }
    public int WallCount { get; set; }
    public int RigidArmStubCount { get; set; }
    public int ShortBeamUnder70CmCount { get; set; }
    public bool RigidZoneOverColumnsEnabled { get; set; }
    public double EndLengthRigidZoneFactor { get; set; }
    public List<string> Findings { get; set; } = new();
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
    public bool Passed => CumulativeUx >= MinRequired && CumulativeUy >= MinRequired;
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
    public double StaticEqxKn { get; set; }
    public double StaticEqyKn { get; set; }
    public double DynamicRsxKn { get; set; }
    public double DynamicRsyKn { get; set; }
    public double FinalScaleFactorX { get; set; }
    public double FinalScaleFactorY { get; set; }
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
    public string Classification { get; set; } = "Regular"; // Regular | Irregular (>1.2) | Extreme (>1.4)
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
    public int Total { get; set; }
    public int Passed { get; set; }
    public int Failed { get; set; }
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
