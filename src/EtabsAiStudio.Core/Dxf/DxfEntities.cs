namespace EtabsAiStudio.Core.Dxf;

public sealed class DxfDocumentData
{
    public string FilePath { get; set; } = "";
    public string AcadVersion { get; set; } = "";
    public int InsUnitsCode { get; set; }
    public double UnitScaleToMeters { get; set; } = 1.0;
    public string DetectedUnitName { get; set; } = "meters";
    public List<string> DefinedLayers { get; set; } = new();
    public List<DxfLineEntity> Lines { get; set; } = new();
    public List<DxfPolylineEntity> Polylines { get; set; } = new();
    public List<DxfCircleEntity> Circles { get; set; } = new();
    public double MinX { get; set; }
    public double MaxX { get; set; }
    public double MinY { get; set; }
    public double MaxY { get; set; }
}

public sealed class DxfLineEntity
{
    public string Layer { get; set; } = "0";
    public double X1 { get; set; }
    public double Y1 { get; set; }
    public double X2 { get; set; }
    public double Y2 { get; set; }
}

public sealed class DxfPolylineEntity
{
    public string Layer { get; set; } = "0";
    public bool IsClosed { get; set; }
    public List<(double X, double Y)> Points { get; set; } = new();
}

public sealed class DxfCircleEntity
{
    public string Layer { get; set; } = "0";
    public double Cx { get; set; }
    public double Cy { get; set; }
    public double Radius { get; set; }
}

public enum StructuralLayerRole
{
    Ignore,
    Column,
    DropBeam,
    TieBeam,
    HiddenBeam,
    SolidSlab,
    HordiX,
    HordiY,
    HordiXY,
    FlatSlab,
    ShearWall,
    Opening
}

public sealed class LayerMappingInfo
{
    public string LayerName { get; set; } = "";
    public StructuralLayerRole Role { get; set; }
    public string SectionName { get; set; } = "";
    public double WidthM { get; set; }
    public double DepthOrThicknessM { get; set; }
    public int LineCount { get; set; }
    public int PolylineCount { get; set; }
    public int CircleCount { get; set; }
}
