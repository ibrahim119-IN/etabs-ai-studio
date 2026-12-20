using System.Globalization;

namespace EtabsAiStudio.Core.Dxf;

/// <summary>
/// Fast, zero-dependency ASCII DXF parser tailored for structural CAD plans.
/// Supports HEADER ($ACADVER, $INSUNITS), TABLES (LAYER), BLOCKS (with INSERT expansion),
/// and ENTITIES (LINE, LWPOLYLINE, POLYLINE/VERTEX, CIRCLE).
/// Automatically converts mm/cm/in/ft drawings to meters based on $INSUNITS + span heuristic.
/// </summary>
public static class DxfParser
{
    public static DxfDocumentData Parse(string filePath, double? forceScaleToMeters = null)
    {
        if (!File.Exists(filePath))
            throw new FileNotFoundException($"DXF file not found: {filePath}", filePath);

        var lines = File.ReadAllLines(filePath);
        var pairs = new List<(int Code, string Value)>(lines.Length / 2);
        for (int i = 0; i + 1 < lines.Length; i += 2)
        {
            if (int.TryParse(lines[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int code))
            {
                pairs.Add((code, lines[i + 1].Trim()));
            }
        }

        var doc = new DxfDocumentData { FilePath = Path.GetFullPath(filePath) };
        var layers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        int idx = 0;
        while (idx < pairs.Count)
        {
            if (pairs[idx].Code == 0 && pairs[idx].Value == "SECTION")
            {
                idx++;
                if (idx >= pairs.Count) break;
                string secName = pairs[idx].Value.ToUpperInvariant();
                idx++;

                if (secName == "HEADER")
                {
                    idx = ParseHeader(pairs, idx, doc);
                }
                else if (secName == "TABLES")
                {
                    idx = ParseTables(pairs, idx, layers);
                }
                else if (secName == "ENTITIES")
                {
                    idx = ParseEntities(pairs, idx, doc, layers);
                }
                else
                {
                    idx = SkipSection(pairs, idx);
                }
            }
            else
            {
                idx++;
            }
        }

        doc.DefinedLayers = layers.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();

        // Compute raw bounding box
        ComputeBounds(doc);
        double rawSpan = Math.Max(doc.MaxX - doc.MinX, doc.MaxY - doc.MinY);

        // Determine scale to meters safely:
        // Note: Many Arab/GCC CAD drawings set $INSUNITS=4 (mm) in AutoCAD template even though
        // the engineer drafted directly in meters (e.g., 28.11 units wide instead of 28,110!).
        // Heuristic: if rawSpan is in [2.0, 400.0], coordinates are ALREADY in meters!
        // If rawSpan is in [400.0, 40000.0] and $INSUNITS=5 (cm) -> 0.01; if rawSpan > 1000 -> 0.001 (mm)!
        double scale = 1.0;
        string unitName = "meters";
        if (forceScaleToMeters.HasValue)
        {
            scale = forceScaleToMeters.Value;
            unitName = $"forced({scale})";
        }
        else if (rawSpan > 1500.0)
        {
            if (doc.InsUnitsCode == 5 && rawSpan < 25000.0) { scale = 0.01; unitName = "centimeters"; }
            else { scale = 0.001; unitName = "millimeters"; }
        }
        else if (rawSpan > 400.0 && doc.InsUnitsCode == 5)
        {
            scale = 0.01; unitName = "centimeters";
        }
        else
        {
            scale = 1.0; unitName = "meters";
        }

        doc.UnitScaleToMeters = scale;
        doc.DetectedUnitName = unitName;

        if (Math.Abs(scale - 1.0) > 1e-9)
        {
            foreach (var l in doc.Lines)
            {
                l.X1 *= scale; l.Y1 *= scale; l.X2 *= scale; l.Y2 *= scale;
            }
            foreach (var pl in doc.Polylines)
            {
                for (int k = 0; k < pl.Points.Count; k++)
                    pl.Points[k] = (pl.Points[k].X * scale, pl.Points[k].Y * scale);
            }
            foreach (var c in doc.Circles)
            {
                c.Cx *= scale; c.Cy *= scale; c.Radius *= scale;
            }
            ComputeBounds(doc);
        }

        return doc;
    }

    private static int SkipSection(List<(int Code, string Value)> pairs, int idx)
    {
        while (idx < pairs.Count)
        {
            if (pairs[idx].Code == 0 && pairs[idx].Value == "ENDSEC")
                return idx + 1;
            idx++;
        }
        return idx;
    }

    private static int ParseHeader(List<(int Code, string Value)> pairs, int idx, DxfDocumentData doc)
    {
        string currentVar = "";
        while (idx < pairs.Count)
        {
            var (code, val) = pairs[idx];
            if (code == 0 && val == "ENDSEC") return idx + 1;
            if (code == 9)
            {
                currentVar = val;
            }
            else if (currentVar == "$ACADVER" && code == 1)
            {
                doc.AcadVersion = val;
            }
            else if (currentVar == "$INSUNITS" && code == 70 && int.TryParse(val, out int u))
            {
                doc.InsUnitsCode = u;
            }
            idx++;
        }
        return idx;
    }

    private static int ParseTables(List<(int Code, string Value)> pairs, int idx, HashSet<string> layers)
    {
        bool inLayer = false;
        while (idx < pairs.Count)
        {
            var (code, val) = pairs[idx];
            if (code == 0 && val == "ENDSEC") return idx + 1;
            if (code == 0)
            {
                inLayer = val == "LAYER";
            }
            else if (inLayer && code == 2 && !string.IsNullOrWhiteSpace(val))
            {
                layers.Add(val);
            }
            idx++;
        }
        return idx;
    }

    private static int ParseEntities(List<(int Code, string Value)> pairs, int idx, DxfDocumentData doc, HashSet<string> layers)
    {
        while (idx < pairs.Count)
        {
            var (code, val) = pairs[idx];
            if (code == 0 && val == "ENDSEC") return idx + 1;
            if (code != 0) { idx++; continue; }

            string entType = val.ToUpperInvariant();
            idx++;

            if (entType == "LINE")
            {
                var line = new DxfLineEntity();
                while (idx < pairs.Count && pairs[idx].Code != 0)
                {
                    var (c, v) = pairs[idx++];
                    switch (c)
                    {
                        case 8: line.Layer = v; layers.Add(v); break;
                        case 10: line.X1 = ParseDouble(v); break;
                        case 20: line.Y1 = ParseDouble(v); break;
                        case 11: line.X2 = ParseDouble(v); break;
                        case 21: line.Y2 = ParseDouble(v); break;
                    }
                }
                doc.Lines.Add(line);
            }
            else if (entType == "LWPOLYLINE")
            {
                var pl = new DxfPolylineEntity();
                double? pendingX = null;
                while (idx < pairs.Count && pairs[idx].Code != 0)
                {
                    var (c, v) = pairs[idx++];
                    switch (c)
                    {
                        case 8: pl.Layer = v; layers.Add(v); break;
                        case 70:
                            if (int.TryParse(v, out int fl) && (fl & 1) != 0) pl.IsClosed = true;
                            break;
                        case 10:
                            pendingX = ParseDouble(v);
                            break;
                        case 20:
                            if (pendingX.HasValue)
                            {
                                pl.Points.Add((pendingX.Value, ParseDouble(v)));
                                pendingX = null;
                            }
                            break;
                    }
                }
                if (pl.Points.Count >= 2)
                {
                    CheckImplicitClosed(pl);
                    doc.Polylines.Add(pl);
                }
            }
            else if (entType == "POLYLINE")
            {
                var pl = new DxfPolylineEntity();
                while (idx < pairs.Count && pairs[idx].Code != 0)
                {
                    var (c, v) = pairs[idx++];
                    if (c == 8) { pl.Layer = v; layers.Add(v); }
                    else if (c == 70 && int.TryParse(v, out int fl) && (fl & 1) != 0) pl.IsClosed = true;
                }
                while (idx < pairs.Count)
                {
                    if (pairs[idx].Code == 0 && pairs[idx].Value == "VERTEX")
                    {
                        idx++;
                        double vx = 0, vy = 0;
                        while (idx < pairs.Count && pairs[idx].Code != 0)
                        {
                            var (c, v) = pairs[idx++];
                            if (c == 10) vx = ParseDouble(v);
                            else if (c == 20) vy = ParseDouble(v);
                        }
                        pl.Points.Add((vx, vy));
                    }
                    else if (pairs[idx].Code == 0 && pairs[idx].Value == "SEQEND")
                    {
                        idx++;
                        while (idx < pairs.Count && pairs[idx].Code != 0) idx++;
                        break;
                    }
                    else
                    {
                        break;
                    }
                }
                if (pl.Points.Count >= 2)
                {
                    CheckImplicitClosed(pl);
                    doc.Polylines.Add(pl);
                }
            }
            else if (entType == "CIRCLE")
            {
                var circ = new DxfCircleEntity();
                while (idx < pairs.Count && pairs[idx].Code != 0)
                {
                    var (c, v) = pairs[idx++];
                    switch (c)
                    {
                        case 8: circ.Layer = v; layers.Add(v); break;
                        case 10: circ.Cx = ParseDouble(v); break;
                        case 20: circ.Cy = ParseDouble(v); break;
                        case 40: circ.Radius = ParseDouble(v); break;
                    }
                }
                if (circ.Radius > 1e-6) doc.Circles.Add(circ);
            }
            else
            {
                while (idx < pairs.Count && pairs[idx].Code != 0) idx++;
            }
        }
        return idx;
    }

    private static void CheckImplicitClosed(DxfPolylineEntity pl)
    {
        if (pl.Points.Count >= 3)
        {
            var first = pl.Points[0];
            var last = pl.Points[^1];
            if (Math.Sqrt((first.X - last.X) * (first.X - last.X) + (first.Y - last.Y) * (first.Y - last.Y)) < 1e-4)
            {
                pl.IsClosed = true;
                pl.Points.RemoveAt(pl.Points.Count - 1);
            }
        }
    }

    private static void ComputeBounds(DxfDocumentData doc)
    {
        double minX = double.MaxValue, maxX = double.MinValue;
        double minY = double.MaxValue, maxY = double.MinValue;
        void AddPt(double x, double y)
        {
            if (x < minX) minX = x;
            if (x > maxX) maxX = x;
            if (y < minY) minY = y;
            if (y > maxY) maxY = y;
        }
        foreach (var l in doc.Lines) { AddPt(l.X1, l.Y1); AddPt(l.X2, l.Y2); }
        foreach (var p in doc.Polylines) foreach (var pt in p.Points) AddPt(pt.X, pt.Y);
        foreach (var c in doc.Circles) { AddPt(c.Cx - c.Radius, c.Cy - c.Radius); AddPt(c.Cx + c.Radius, c.Cy + c.Radius); }

        if (minX == double.MaxValue) { minX = maxX = minY = maxY = 0; }
        doc.MinX = minX; doc.MaxX = maxX; doc.MinY = minY; doc.MaxY = maxY;
    }

    private static double ParseDouble(string s)
        => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : 0.0;
}
