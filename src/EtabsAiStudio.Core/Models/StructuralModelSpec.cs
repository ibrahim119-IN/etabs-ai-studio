using System.Text.Json.Serialization;

namespace EtabsAiStudio.Core.Models;

public sealed class StructuralModelSpec
{
    public string SchemaVersion { get; set; } = "2.0.0";
    public string ProjectName { get; set; } = "Untitled_Structure";
    public string Units { get; set; } = "kN_m_C";
    public string CodePackId { get; set; } = "sbc-301-304";
    public string City { get; set; } = "Jeddah";
    public MaterialSpec Materials { get; set; } = new();
    public List<StorySpec> Stories { get; set; } = new();
    public List<double> GridX { get; set; } = new();
    public List<double> GridY { get; set; } = new();
    public Gate0AuditReport? Gate0 { get; set; }
}

public sealed class MaterialSpec
{
    /// <summary>Cube compressive strength fcu in MPa (e.g., 35 MPa -> cylinder f'c = 28 MPa).</summary>
    public double ConcreteFcuMpa { get; set; } = 35.0;
    /// <summary>Cylinder compressive strength f'c in MPa (0.8 * fcu by default).</summary>
    public double ConcreteFcPrimeMpa { get; set; } = 28.0;
    public double ConcreteUnitWeightKnM3 { get; set; } = 25.0;
    public double RebarFyMpa { get; set; } = 420.0;
    public double RebarFuMpa { get; set; } = 620.0;
}

public sealed class StorySpec
{
    public string Name { get; set; } = "";
    public double HeightM { get; set; }
    public double ElevationM { get; set; }
    public string? DiaphragmName { get; set; }
    public bool IsRoof { get; set; }
    /// <summary>Optional per-story live load override in kN/m2 (e.g., 4.8 retail, 2.5 office/parking).</summary>
    public double? LiveLoadKnM2 { get; set; }
    /// <summary>Optional per-story floor cover override in kN/m2.</summary>
    public double? FloorCoverKnM2 { get; set; }
    /// <summary>Optional per-story partition load override in kN/m2.</summary>
    public double? PartitionsKnM2 { get; set; }
    public bool HasSlabs => Slabs.Count > 0;
    public string SourceDxf { get; set; } = "";

    /// <summary>Columns rising from Z_bot to Z_top of this story.</summary>
    public List<ColumnSpec> ColumnsBelow { get; set; } = new();
    /// <summary>All columns touching this floor level (coming from below + planted going up).</summary>
    public List<ColumnSpec> LevelColumns { get; set; } = new();
    public List<BeamSpec> Beams { get; set; } = new();
    public List<SlabSpec> Slabs { get; set; } = new();
    public List<ShearWallSpec> ShearWalls { get; set; } = new();
    public List<OpeningSpec> Openings { get; set; } = new();
}

public sealed class ColumnSpec
{
    public string MasterId { get; set; } = "";
    public double Cx { get; set; }
    public double Cy { get; set; }
    public double RawCx { get; set; }
    public double RawCy { get; set; }
    public double OffX { get; set; }
    public double OffY { get; set; }
    /// <summary>Smaller dimension in meters (e.g., 0.20 m).</summary>
    public double WidthM { get; set; }
    /// <summary>Larger dimension in meters (e.g., 0.80 m).</summary>
    public double DepthM { get; set; }
    /// <summary>Orientation of the major dimension in degrees [0, 180).</summary>
    public double AngleDeg { get; set; }
    public bool IsCircular { get; set; }
    public bool IsPlantedAbove { get; set; }
    public string SectionName { get; set; } = "C20x60";
    public List<double[]> FootprintPts { get; set; } = new();
}

public sealed class BeamSpec
{
    public string Id { get; set; } = "";
    public double[] P1 { get; set; } = new double[2];
    public double[] P2 { get; set; } = new double[2];
    public string SectionName { get; set; } = "B20x60";
    public double WidthM { get; set; } = 0.20;
    public double DepthM { get; set; } = 0.60;
    /// <summary>DropBeam, TieBeam, HiddenBeam.</summary>
    public string Kind { get; set; } = "DropBeam";
    public bool IsRigidStub { get; set; }
    public bool ReleaseM33Start { get; set; }
    public bool ReleaseM33End { get; set; }
    public string Role { get; set; } = "interior";
    public List<WallLoadSegment> WallLoads { get; set; } = new();

    [JsonIgnore]
    public double LengthM => Math.Sqrt((P2[0] - P1[0]) * (P2[0] - P1[0]) + (P2[1] - P1[1]) * (P2[1] - P1[1]));
}

public sealed class WallLoadSegment
{
    public double RelStart { get; set; }
    public double RelEnd { get; set; }
    public double LoadKnPerM { get; set; }
}

public sealed class SlabSpec
{
    public string Id { get; set; } = "";
    public string SectionName { get; set; } = "HORDI_XY_40";
    /// <summary>Solid, RibbedX, RibbedY, WaffleXY, FlatSlab.</summary>
    public string SlabKind { get; set; } = "WaffleXY";
    public double ThicknessM { get; set; } = 0.40;
    public double AreaM2 { get; set; }
    /// <summary>Optional ribbed/waffle (hordi) geometry parameters; defaults to 8cm topping, 15cm ribs @ 55cm.</summary>
    public RibbedSlabParams? Ribs { get; set; }
    public List<double[]> Points { get; set; } = new();
}

public sealed class RibbedSlabParams
{
    public double ToppingM { get; set; } = 0.08;
    public double RibWidthTopM { get; set; } = 0.15;
    public double RibWidthBotM { get; set; } = 0.15;
    public double RibSpacingM { get; set; } = 0.55;
    public double RibSpacing2M { get; set; } = 0.55;
}

public sealed class ShearWallSpec
{
    public string Id { get; set; } = "";
    public double[] P1 { get; set; } = new double[2];
    public double[] P2 { get; set; } = new double[2];
    public double ThicknessM { get; set; } = 0.25;
    public string SectionName { get; set; } = "W25";
    public string PierLabel { get; set; } = "P1";
}

public sealed class OpeningSpec
{
    public double AreaM2 { get; set; }
    public List<double[]> Points { get; set; } = new();
}

public sealed class Gate0AuditReport
{
    public bool Passed { get; set; }
    public int TotalErrors { get; set; }
    public int TotalWarnings { get; set; }
    public List<Gate0CheckResult> Checks { get; set; } = new();
    public List<StoryTopologySummary> StorySummaries { get; set; } = new();
}

public sealed class Gate0CheckResult
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Passed { get; set; }
    public string Severity { get; set; } = "Error"; // Error | Warning
    public int IssueCount { get; set; }
    public List<string> Details { get; set; } = new();
}

public sealed class StoryTopologySummary
{
    public string StoryName { get; set; } = "";
    public int RawBeamCount { get; set; }
    public int CleanBeamCount { get; set; }
    public int ColumnsBelow { get; set; }
    public int PlantedColumnsAbove { get; set; }
    public int SlabCount { get; set; }
    public int ShearWallCount { get; set; }
    public double MinBeamLengthM { get; set; }
    public double MaxBeamLengthM { get; set; }
    public double RawSlabAreaM2 { get; set; }
    public double CleanSlabAreaM2 { get; set; }
    public int SecondaryReleasesCount { get; set; }
}

internal static class MathExt
{
    public static double hypot(double dx, double dy) => Math.Sqrt(dx * dx + dy * dy);
}

// Helper extension so Math.hypot calls work cleanly via static class alias
file static class MathShim { }
