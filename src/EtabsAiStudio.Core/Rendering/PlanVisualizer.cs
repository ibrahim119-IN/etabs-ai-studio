using EtabsAiStudio.Core.Models;
using SkiaSharp;

namespace EtabsAiStudio.Core.Rendering;

/// <summary>
/// High-resolution SkiaSharp visual wireframe & slab renderer for Gate 0 visual inspection.
/// Generates crisp 2200px full-floor PNGs showing aligned beam axes, continuous spans,
/// M33 T-joint pin-release markers, CAD column footprints, planted columns, and slab types.
/// </summary>
public static class PlanVisualizer
{
    public static List<string> RenderAllStories(StructuralModelSpec spec, string outputDir, int widthPx = 2200)
    {
        Directory.CreateDirectory(outputDir);
        var saved = new List<string>();

        // Compute global bounding box across all stories so every floor uses identical scale!
        double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue, maxY = double.MinValue;
        void AddPt(double x, double y)
        {
            if (x < minX) minX = x; if (x > maxX) maxX = x;
            if (y < minY) minY = y; if (y > maxY) maxY = y;
        }
        foreach (var st in spec.Stories)
        {
            foreach (var c in st.LevelColumns) { AddPt(c.Cx, c.Cy); foreach (var p in c.FootprintPts) AddPt(p[0], p[1]); }
            foreach (var b in st.Beams) { AddPt(b.P1[0], b.P1[1]); AddPt(b.P2[0], b.P2[1]); }
            foreach (var sl in st.Slabs) foreach (var p in sl.Points) AddPt(p[0], p[1]);
        }
        if (minX == double.MaxValue) { minX = -5; maxX = 5; minY = -5; maxY = 5; }
        minX -= 1.4; maxX += 1.4; minY -= 1.4; maxY += 1.4;

        foreach (var st in spec.Stories)
        {
            string outPath = Path.Combine(outputDir, $"{Sanitize(st.Name)}.png");
            RenderStory(spec, st, outPath, minX, maxX, minY, maxY, widthPx);
            saved.Add(outPath);
        }
        return saved;
    }

    public static void RenderStory(
        StructuralModelSpec spec, StorySpec st, string outputPath,
        double xMin, double xMax, double yMin, double yMax, int widthPx = 2200)
    {
        double spanX = Math.Max(xMax - xMin, 1.0);
        double spanY = Math.Max(yMax - yMin, 1.0);
        double scale = widthPx / spanX;
        int topBar = 56;
        int heightPx = (int)Math.Ceiling(spanY * scale) + topBar + 40;

        SKPoint ToPx(double x, double y) =>
            new((float)((x - xMin) * scale), (float)((yMax - y) * scale + topBar + 20));

        using var surface = SKSurface.Create(new SKImageInfo(widthPx, heightPx));
        var canvas = surface.Canvas;
        canvas.Clear(new SKColor(250, 251, 253));

        using var gridPaint = new SKPaint { Color = new SKColor(228, 232, 238), StrokeWidth = 1f, IsAntialias = true };
        using var gridText = new SKPaint { Color = new SKColor(115, 122, 135), TextSize = 13f, IsAntialias = true, Typeface = SKTypeface.FromFamilyName("Segoe UI") };
        using var slabText = new SKPaint { Color = new SKColor(70, 78, 92), TextSize = 14f, IsAntialias = true, Typeface = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold) };
        using var lenText = new SKPaint { Color = new SKColor(18, 22, 30), TextSize = 13f, IsAntialias = true, Typeface = SKTypeface.FromFamilyName("Consolas") };
        using var headerText = new SKPaint { Color = SKColors.White, TextSize = 17f, IsAntialias = true, Typeface = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold) };

        // 1. Canonical Grid Lines
        foreach (var gx in spec.GridX)
        {
            if (gx < xMin || gx > xMax) continue;
            var pTop = ToPx(gx, yMax);
            var pBot = ToPx(gx, yMin);
            canvas.DrawLine(pTop, pBot, gridPaint);
            canvas.DrawText($"{gx:F2}", pTop.X - 18, topBar + 15, gridText);
        }
        foreach (var gy in spec.GridY)
        {
            if (gy < yMin || gy > yMax) continue;
            var pL = ToPx(xMin, gy);
            var pR = ToPx(xMax, gy);
            canvas.DrawLine(pL, pR, gridPaint);
            canvas.DrawText($"{gy:F2}", 8, pL.Y - 4, gridText);
        }

        // 2. Slabs
        using var slabStroke = new SKPaint { Color = new SKColor(120, 125, 135), Style = SKPaintStyle.Stroke, StrokeWidth = 1.2f, IsAntialias = true };
        foreach (var sl in st.Slabs)
        {
            if (sl.Points.Count < 3) continue;
            using var path = new SKPath();
            var p0 = ToPx(sl.Points[0][0], sl.Points[0][1]);
            path.MoveTo(p0);
            for (int i = 1; i < sl.Points.Count; i++) path.LineTo(ToPx(sl.Points[i][0], sl.Points[i][1]));
            path.Close();

            SKColor fill = sl.SlabKind switch
            {
                "RibbedX" => new SKColor(210, 236, 255),
                "RibbedY" => new SKColor(214, 248, 222),
                "WaffleXY" => new SKColor(255, 240, 204),
                "FlatSlab" => new SKColor(232, 224, 252),
                _ => new SKColor(246, 218, 246)
            };
            using var slabFill = new SKPaint { Color = fill, Style = SKPaintStyle.Fill, IsAntialias = true };
            canvas.DrawPath(path, slabFill);
            canvas.DrawPath(path, slabStroke);

            var cPt = ToPx(sl.Points.Average(p => p[0]), sl.Points.Average(p => p[1]));
            canvas.DrawText(sl.SectionName.Replace("HORDI_", ""), cPt.X - 24, cPt.Y + 5, slabText);
        }

        // 3. Openings
        using var openFill = new SKPaint { Color = SKColors.White, Style = SKPaintStyle.Fill };
        using var openStroke = new SKPaint { Color = new SKColor(220, 35, 35), Style = SKPaintStyle.Stroke, StrokeWidth = 1.8f, IsAntialias = true };
        foreach (var op in st.Openings)
        {
            if (op.Points.Count < 3) continue;
            using var path = new SKPath();
            path.MoveTo(ToPx(op.Points[0][0], op.Points[0][1]));
            for (int i = 1; i < op.Points.Count; i++) path.LineTo(ToPx(op.Points[i][0], op.Points[i][1]));
            path.Close();
            canvas.DrawPath(path, openFill);
            canvas.DrawPath(path, openStroke);
            if (op.Points.Count >= 4)
            {
                canvas.DrawLine(ToPx(op.Points[0][0], op.Points[0][1]), ToPx(op.Points[2][0], op.Points[2][1]), openStroke);
                canvas.DrawLine(ToPx(op.Points[1][0], op.Points[1][1]), ToPx(op.Points[3][0], op.Points[3][1]), openStroke);
            }
        }

        // 4. Physical Column Footprints (CAD flush faces underneath analytical lines)
        foreach (var c in st.LevelColumns)
        {
            if (c.FootprintPts.Count < 3) continue;
            using var path = new SKPath();
            path.MoveTo(ToPx(c.FootprintPts[0][0], c.FootprintPts[0][1]));
            for (int i = 1; i < c.FootprintPts.Count; i++) path.LineTo(ToPx(c.FootprintPts[i][0], c.FootprintPts[i][1]));
            path.Close();

            var fillColor = c.IsPlantedAbove ? new SKColor(135, 232, 245, 210) : new SKColor(250, 155, 155, 210);
            var strokeColor = c.IsPlantedAbove ? new SKColor(0, 115, 145) : new SKColor(150, 20, 20);
            using var cf = new SKPaint { Color = fillColor, Style = SKPaintStyle.Fill, IsAntialias = true };
            using var cs = new SKPaint { Color = strokeColor, Style = SKPaintStyle.Stroke, StrokeWidth = 1.6f, IsAntialias = true };
            canvas.DrawPath(path, cf);
            canvas.DrawPath(path, cs);
        }

        // 5. Shear Walls
        using var wallPaint = new SKPaint { Color = new SKColor(40, 140, 75), StrokeWidth = 9f, StrokeCap = SKStrokeCap.Butt, IsAntialias = true };
        foreach (var w in st.ShearWalls)
            canvas.DrawLine(ToPx(w.P1[0], w.P1[1]), ToPx(w.P2[0], w.P2[1]), wallPaint);

        // 6. Continuous Unbroken Beams + Span Labels + M33 Release Rings
        using var dotBlack = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Fill, IsAntialias = true };
        using var pinFill = new SKPaint { Color = SKColors.White, Style = SKPaintStyle.Fill, IsAntialias = true };
        using var pinStroke = new SKPaint { Color = new SKColor(220, 40, 0), Style = SKPaintStyle.Stroke, StrokeWidth = 2f, IsAntialias = true };

        foreach (var bm in st.Beams)
        {
            var p1 = ToPx(bm.P1[0], bm.P1[1]);
            var p2 = ToPx(bm.P2[0], bm.P2[1]);
            SKColor bColor = bm.Kind == "HiddenBeam"
                ? (bm.WidthM >= 0.60 ? new SKColor(175, 0, 130) : new SKColor(225, 115, 0))
                : new SKColor(22, 58, 195);
            float bw = bm.Kind == "HiddenBeam" ? (bm.WidthM >= 0.60 ? 6.5f : 5.0f) : 4.0f;

            using var bp = new SKPaint { Color = bColor, StrokeWidth = bw, StrokeCap = SKStrokeCap.Round, IsAntialias = true };
            canvas.DrawLine(p1, p2, bp);

            // Span length label at midpoint
            var mid = new SKPoint((p1.X + p2.X) / 2f, (p1.Y + p2.Y) / 2f);
            canvas.DrawText($"{bm.LengthM:F2}m", mid.X + 4, mid.Y - 6, lenText);

            canvas.DrawCircle(p1, 3.8f, dotBlack);
            canvas.DrawCircle(p2, 3.8f, dotBlack);

            // Show pin release ring slightly inset from released T-end
            float dx = p2.X - p1.X, dy = p2.Y - p1.Y;
            float pxLen = (float)Math.Sqrt(dx * dx + dy * dy);
            if (pxLen > 24f)
            {
                if (bm.ReleaseM33Start)
                {
                    var rp = new SKPoint(p1.X + dx / pxLen * 11f, p1.Y + dy / pxLen * 11f);
                    canvas.DrawCircle(rp, 4.5f, pinFill); canvas.DrawCircle(rp, 4.5f, pinStroke);
                }
                if (bm.ReleaseM33End)
                {
                    var rp = new SKPoint(p2.X - dx / pxLen * 11f, p2.Y - dy / pxLen * 11f);
                    canvas.DrawCircle(rp, 4.5f, pinFill); canvas.DrawCircle(rp, 4.5f, pinStroke);
                }
            }
        }

        // 7. Analytical Column Nodes (Yellow = below, Cyan = planted above)
        using var nodeStroke = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Stroke, StrokeWidth = 2f, IsAntialias = true };
        foreach (var c in st.LevelColumns)
        {
            var pt = ToPx(c.Cx, c.Cy);
            using var nf = new SKPaint { Color = c.IsPlantedAbove ? new SKColor(0, 225, 255) : new SKColor(255, 215, 0), Style = SKPaintStyle.Fill, IsAntialias = true };
            canvas.DrawCircle(pt, 6.2f, nf);
            canvas.DrawCircle(pt, 6.2f, nodeStroke);
        }

        // 8. Top Banner
        using var bannerBg = new SKPaint { Color = new SKColor(18, 25, 38), Style = SKPaintStyle.Fill };
        canvas.DrawRect(new SKRect(0, 0, widthPx, topBar), bannerBg);
        string gateTxt = spec.Gate0?.Passed == true ? "GATE 0: PASS" : "GATE 0: CHECK";
        canvas.DrawText(
            $"ETABS AI STUDIO  |  {st.Name} (Z={st.ElevationM:F2}m)  |  Beams={st.Beams.Count} (0 RIGID_ARM)  Cols={st.ColumnsBelow.Count} (+{st.LevelColumns.Count - st.ColumnsBelow.Count} Planted)  Slabs={st.Slabs.Count}  |  {gateTxt}",
            16, 24, headerText);
        using var subText = new SKPaint { Color = new SKColor(195, 205, 220), TextSize = 12.5f, IsAntialias = true, Typeface = SKTypeface.FromFamilyName("Segoe UI") };
        canvas.DrawText(
            "Legend: Blue=Drop/Tie Beam  Purple=HB80  Orange=HB40  Green=ShearWall  YellowDot=ColBelow  CyanDot=PlantedCol  RedRing=M33 Secondary Pin Release",
            16, 45, subText);

        using var img = surface.Snapshot();
        using var data = img.Encode(SKEncodedImageFormat.Png, 95);
        using var fs = File.OpenWrite(outputPath);
        data.SaveTo(fs);
    }

    private static string Sanitize(string name)
        => string.Concat(name.Select(c => char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_'));
}
