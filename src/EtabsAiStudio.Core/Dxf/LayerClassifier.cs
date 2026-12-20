using System.Text.RegularExpressions;

namespace EtabsAiStudio.Core.Dxf;

/// <summary>
/// Automatically classifies DXF layers into structural roles & extracts section sizes
/// (e.g., "DXF B 20x60" -> DropBeam 0.20x0.60, "DXF HB 80x40" -> HiddenBeam 0.80x0.40,
/// "DXF Solid 15" -> SolidSlab 0.15, "DXF X-DIR" -> HordiX 0.40, "S-WALL-25" -> ShearWall 0.25).
/// Supports explicit user overrides for non-standard layer names.
/// </summary>
public static partial class LayerClassifier
{
    [GeneratedRegex(@"(\d{2,3})\s*[xX\*×]\s*(\d{2,3})")]
    private static partial Regex DimPairRegex();

    [GeneratedRegex(@"(?:^|[^0-9])(\d{2})(?:$|[^0-9])")]
    private static partial Regex SingleThickRegex();

    public static List<LayerMappingInfo> ClassifyDocument(
        DxfDocumentData doc,
        bool isTieBeamLevel = false,
        Dictionary<string, string>? customOverrides = null)
    {
        var allLayers = new HashSet<string>(doc.DefinedLayers, StringComparer.OrdinalIgnoreCase);
        foreach (var l in doc.Lines) allLayers.Add(l.Layer);
        foreach (var p in doc.Polylines) allLayers.Add(p.Layer);
        foreach (var c in doc.Circles) allLayers.Add(c.Layer);

        var result = new List<LayerMappingInfo>();
        foreach (var layer in allLayers.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            int lineCnt = doc.Lines.Count(x => x.Layer.Equals(layer, StringComparison.OrdinalIgnoreCase));
            int polyCnt = doc.Polylines.Count(x => x.Layer.Equals(layer, StringComparison.OrdinalIgnoreCase));
            int circCnt = doc.Circles.Count(x => x.Layer.Equals(layer, StringComparison.OrdinalIgnoreCase));
            if (lineCnt + polyCnt + circCnt == 0) continue;

            var info = ClassifyLayer(layer, isTieBeamLevel, customOverrides);
            info.LineCount = lineCnt;
            info.PolylineCount = polyCnt;
            info.CircleCount = circCnt;
            result.Add(info);
        }
        return result;
    }

    public static LayerMappingInfo ClassifyLayer(
        string layerName,
        bool isTieBeamLevel = false,
        Dictionary<string, string>? customOverrides = null)
    {
        var info = new LayerMappingInfo { LayerName = layerName };
        string upper = layerName.Trim().ToUpperInvariant();

        // 1. Explicit override support
        if (customOverrides != null && customOverrides.TryGetValue(layerName, out string? ov) &&
            Enum.TryParse<StructuralLayerRole>(ov, ignoreCase: true, out var ovRole))
        {
            info.Role = ovRole;
            AssignDefaultDims(info, upper, isTieBeamLevel);
            return info;
        }

        // 2. Openings / Shafts
        if (upper.Contains("OPEN") || upper.Contains("VOID") || upper.Contains("SHAFT") || upper.Contains("STAIR_OPEN"))
        {
            info.Role = StructuralLayerRole.Opening;
            info.SectionName = "OPENING";
            return info;
        }

        // 3. Columns
        if (upper.Contains("COL") || upper.StartsWith("C-") || upper == "C" || upper.Contains("PILLAR"))
        {
            info.Role = StructuralLayerRole.Column;
            info.SectionName = "AUTO_COL";
            return info;
        }

        // 4. Shear Walls / Cores
        if (upper.Contains("WALL") || upper.Contains("SHEAR") || upper.Contains("CORE") || upper.StartsWith("SW"))
        {
            info.Role = StructuralLayerRole.ShearWall;
            double th = ExtractThicknessM(upper, 0.25);
            info.WidthM = th;
            info.DepthOrThicknessM = th;
            info.SectionName = $"W{(int)Math.Round(th * 100)}";
            return info;
        }

        // 5. Hidden Beams (HB / H.B / HIDDEN / FLAT BEAM)
        if (upper.Contains("HB") || upper.Contains("HIDDEN") || upper.Contains("FLAT BEAM") || upper.Contains("TRANSFER"))
        {
            info.Role = StructuralLayerRole.HiddenBeam;
            var (w, d) = ExtractBeamDimsM(upper, 0.80, 0.40);
            info.WidthM = w;
            info.DepthOrThicknessM = d;
            info.SectionName = $"HB{(int)Math.Round(w * 100)}x{(int)Math.Round(d * 100)}";
            return info;
        }

        // 6. Tie Beams / Drop Beams
        if (upper.Contains("TIE") || upper.Contains("TB") || upper.Contains("SMEL") || upper.Contains("GRADE"))
        {
            info.Role = StructuralLayerRole.TieBeam;
            var (w, d) = ExtractBeamDimsM(upper, 0.20, 0.60);
            info.WidthM = w;
            info.DepthOrThicknessM = d;
            info.SectionName = $"TB{(int)Math.Round(w * 100)}x{(int)Math.Round(d * 100)}";
            return info;
        }
        if (upper.Contains("BEAM") || Regex.IsMatch(upper, @"(^|[\s_-])B([\s_-]|\d|$)"))
        {
            info.Role = isTieBeamLevel ? StructuralLayerRole.TieBeam : StructuralLayerRole.DropBeam;
            var (w, d) = ExtractBeamDimsM(upper, 0.20, 0.60);
            info.WidthM = w;
            info.DepthOrThicknessM = d;
            string prefix = isTieBeamLevel ? "TB" : "B";
            info.SectionName = $"{prefix}{(int)Math.Round(w * 100)}x{(int)Math.Round(d * 100)}";
            return info;
        }

        // 7. Slabs: Hordi Two-Way XY, One-Way X, One-Way Y, Solid, Flat
        if (upper.Contains("XY-DIR") || upper.Contains("XY_DIR") || upper.Contains("TWO-WAY") || upper.Contains("WAFFLE") || upper.Contains("2WAY"))
        {
            info.Role = StructuralLayerRole.HordiXY;
            double th = ExtractThicknessM(upper, 0.40);
            info.DepthOrThicknessM = th;
            info.SectionName = $"HORDI_XY_{(int)Math.Round(th * 100)}";
            return info;
        }
        if (upper.Contains("X-DIR") || upper.Contains("X_DIR") || upper.Contains("RIB-X") || upper.Contains("HORDI-X"))
        {
            info.Role = StructuralLayerRole.HordiX;
            double th = ExtractThicknessM(upper, 0.40);
            info.DepthOrThicknessM = th;
            info.SectionName = $"HORDI_X_{(int)Math.Round(th * 100)}";
            return info;
        }
        if (upper.Contains("Y-DIR") || upper.Contains("Y_DIR") || upper.Contains("RIB-Y") || upper.Contains("HORDI-Y"))
        {
            info.Role = StructuralLayerRole.HordiY;
            double th = ExtractThicknessM(upper, 0.40);
            info.DepthOrThicknessM = th;
            info.SectionName = $"HORDI_Y_{(int)Math.Round(th * 100)}";
            return info;
        }
        if (upper.Contains("FLAT") || upper.Contains("FS"))
        {
            info.Role = StructuralLayerRole.FlatSlab;
            double th = ExtractThicknessM(upper, 0.25);
            info.DepthOrThicknessM = th;
            info.SectionName = $"FS{(int)Math.Round(th * 100)}";
            return info;
        }
        if (upper.Contains("SOLID") || upper.Contains("SLAB") || Regex.IsMatch(upper, @"(^|[\s_-])S\d{2}($|[\s_-])"))
        {
            info.Role = StructuralLayerRole.SolidSlab;
            double th = ExtractThicknessM(upper, 0.15);
            info.DepthOrThicknessM = th;
            info.SectionName = $"S{(int)Math.Round(th * 100)}";
            return info;
        }

        info.Role = StructuralLayerRole.Ignore;
        return info;
    }

    private static void AssignDefaultDims(LayerMappingInfo info, string upper, bool isTieBeamLevel)
    {
        switch (info.Role)
        {
            case StructuralLayerRole.DropBeam:
            case StructuralLayerRole.TieBeam:
            {
                var (w, d) = ExtractBeamDimsM(upper, 0.20, 0.60);
                info.WidthM = w; info.DepthOrThicknessM = d;
                string p = (info.Role == StructuralLayerRole.TieBeam || isTieBeamLevel) ? "TB" : "B";
                info.SectionName = $"{p}{(int)Math.Round(w * 100)}x{(int)Math.Round(d * 100)}";
                break;
            }
            case StructuralLayerRole.HiddenBeam:
            {
                var (w, d) = ExtractBeamDimsM(upper, 0.80, 0.40);
                info.WidthM = w; info.DepthOrThicknessM = d;
                info.SectionName = $"HB{(int)Math.Round(w * 100)}x{(int)Math.Round(d * 100)}";
                break;
            }
            case StructuralLayerRole.SolidSlab:
            {
                double th = ExtractThicknessM(upper, 0.15);
                info.DepthOrThicknessM = th; info.SectionName = $"S{(int)Math.Round(th * 100)}";
                break;
            }
            case StructuralLayerRole.FlatSlab:
            {
                double th = ExtractThicknessM(upper, 0.25);
                info.DepthOrThicknessM = th; info.SectionName = $"FS{(int)Math.Round(th * 100)}";
                break;
            }
            case StructuralLayerRole.HordiX:
            {
                double th = ExtractThicknessM(upper, 0.40);
                info.DepthOrThicknessM = th; info.SectionName = $"HORDI_X_{(int)Math.Round(th * 100)}";
                break;
            }
            case StructuralLayerRole.HordiY:
            {
                double th = ExtractThicknessM(upper, 0.40);
                info.DepthOrThicknessM = th; info.SectionName = $"HORDI_Y_{(int)Math.Round(th * 100)}";
                break;
            }
            case StructuralLayerRole.HordiXY:
            {
                double th = ExtractThicknessM(upper, 0.40);
                info.DepthOrThicknessM = th; info.SectionName = $"HORDI_XY_{(int)Math.Round(th * 100)}";
                break;
            }
            case StructuralLayerRole.ShearWall:
            {
                double th = ExtractThicknessM(upper, 0.25);
                info.WidthM = th; info.DepthOrThicknessM = th; info.SectionName = $"W{(int)Math.Round(th * 100)}";
                break;
            }
        }
    }

    private static (double WidthM, double DepthM) ExtractBeamDimsM(string upper, double defW, double defD)
    {
        var m = DimPairRegex().Match(upper);
        if (m.Success &&
            double.TryParse(m.Groups[1].Value, out double a) &&
            double.TryParse(m.Groups[2].Value, out double b))
        {
            // Values in cm (e.g., 20x60, 80x40) or mm (200x600)
            if (a >= 100 || b >= 100) { a /= 1000.0; b /= 1000.0; }
            else { a /= 100.0; b /= 100.0; }
            return (Math.Round(a, 3), Math.Round(b, 3));
        }
        return (defW, defD);
    }

    private static double ExtractThicknessM(string upper, double defM)
    {
        var m = SingleThickRegex().Match(upper);
        if (m.Success && double.TryParse(m.Groups[1].Value, out double cm) && cm >= 10 && cm <= 80)
            return Math.Round(cm / 100.0, 3);
        return defM;
    }
}
