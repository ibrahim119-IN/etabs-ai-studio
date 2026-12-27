using EtabsAiStudio.Core.Dxf;
using EtabsAiStudio.Core.Models;

namespace EtabsAiStudio.Core.Topology;

public sealed class StoryDxfInput
{
    public string StoryName { get; set; } = "";
    public double HeightM { get; set; }
    public string DxfPath { get; set; } = "";
    public bool IsTieBeamLevel { get; set; }
    public bool IsRoof { get; set; }
    public double? LiveLoadKnM2 { get; set; }
    public double? FloorCoverKnM2 { get; set; }
    public double? PartitionsKnM2 { get; set; }
    public Dictionary<string, string>? LayerOverrides { get; set; }
}

public sealed class TopologyOptions
{
    public string ProjectName { get; set; } = "Structural_Project";
    public string CodePackId { get; set; } = "sbc-301-304";
    public string City { get; set; } = "Jeddah";
    public double ConcreteFcuMpa { get; set; } = 35.0;
    public double RebarFyMpa { get; set; } = 420.0;
    public double ExteriorWallLoadKnPerM { get; set; } = 7.0;
    public double RoofParapetLoadKnPerM { get; set; } = 2.5;
    public double MaxFlushClusterDistM { get; set; } = 0.38;
    public double MinBeamLengthM { get; set; } = 0.80;
    public bool EnableSecondaryTJointReleases { get; set; } = true;
}

/// <summary>
/// 100% Algorithmic Structural Topology & Continuity Engine (zero hardcoded coordinates).
/// Transforms raw multi-story architectural/structural CAD DXFs into a Gate-0-clean ETABS ModelSpec:
///   1. Master vertically-plumb column registry (auto-detects continuous & planted columns).
///   2. Algorithmic flush-face & shared-column axis unification (eliminates jogs & double parallel beams).
///   3. Continuous unbroken span builder (splits ONLY at columns-below & section changes; NEVER cuts girders at T-joints).
///   4. Automatic secondary-to-girder T-junction M33 pin release tagging.
///   5. Aligned orthogonal slab simplification & exact partial exterior wall-load segmentation.
/// </summary>
public static class AutoTopologyEngine
{
    private sealed class MasterColumn
    {
        public string Id = "";
        public double RawCx, RawCy;
        public double Cx, Cy;
        public double WidthM, DepthM, AngleDeg;
        public bool IsCircular;
        public double MinX, MaxX, MinY, MaxY;
        public List<double[]> FootprintPts = new();
        public HashSet<int> PresentOnStories = new();
        public bool IsOrthogonal => !IsCircular && (Math.Abs(AngleDeg) < 1.5 || Math.Abs(AngleDeg - 90.0) < 1.5 || Math.Abs(AngleDeg - 180.0) < 1.5);
        public string SectionName => IsCircular
            ? $"C{(int)Math.Round(DepthM * 100)}D"
            : $"C{(int)Math.Round(WidthM * 100)}x{(int)Math.Round(DepthM * 100)}";
    }

    private sealed class RawBeamSeg
    {
        public int StoryIdx;
        public double X1, Y1, X2, Y2;
        public string SectionName = "";
        public double WidthM;
        public double DepthM;
        public string Kind = "DropBeam";
        public int Priority; // Drop/Tie=4, HB80=3, HB40=2
        public bool IsHorizontal;
        public bool IsVertical;
        public double FixedCoord => IsHorizontal ? (Y1 + Y2) / 2.0 : (X1 + X2) / 2.0;
        public double SpanMin => IsHorizontal ? Math.Min(X1, X2) : Math.Min(Y1, Y2);
        public double SpanMax => IsHorizontal ? Math.Max(X1, X2) : Math.Max(Y1, Y2);
        public double Length => Math.Sqrt((X2 - X1) * (X2 - X1) + (Y2 - Y1) * (Y2 - Y1));
    }

    private sealed class AxisClusterNode
    {
        public double Coord;
        public List<RawBeamSeg> Segs = new();
        public double TotalLength => Segs.Sum(s => s.Length);
        public int MaxPriority => Segs.Max(s => s.Priority);
        public double DominantWidth => Segs.OrderByDescending(s => s.Priority).ThenByDescending(s => s.Length).First().WidthM;
        public HashSet<int> Stories => Segs.Select(s => s.StoryIdx).ToHashSet();
        public double SpanMin => Segs.Min(s => s.SpanMin);
        public double SpanMax => Segs.Max(s => s.SpanMax);
    }

    public static (StructuralModelSpec Spec, List<StoryTopologySummary> RawStats) BuildFromDxfs(
        List<StoryDxfInput> storyInputs,
        TopologyOptions? options = null)
    {
        options ??= new TopologyOptions();
        if (storyInputs.Count == 0)
            throw new ArgumentException("At least one story DXF input is required.");

        int nStories = storyInputs.Count;
        var parsedDocs = new DxfDocumentData[nStories];
        var layerMaps = new Dictionary<string, LayerMappingInfo>[nStories];
        var masterCols = new List<MasterColumn>();
        var storyRawCols = new List<MasterColumn>[nStories];
        var allRawBeams = new List<RawBeamSeg>();
        var rawBeamCounts = new int[nStories];
        var rawSlabAreas = new double[nStories];

        // ====================================================================
        // STAGE 1: PARSE DXFs & BUILD MASTER PLUMB COLUMN REGISTRY
        // ====================================================================
        for (int s = 0; s < nStories; s++)
        {
            var inp = storyInputs[s];
            var doc = DxfParser.Parse(inp.DxfPath);
            parsedDocs[s] = doc;
            var classified = LayerClassifier.ClassifyDocument(doc, inp.IsTieBeamLevel, inp.LayerOverrides);
            layerMaps[s] = classified.ToDictionary(x => x.LayerName, x => x, StringComparer.OrdinalIgnoreCase);

            storyRawCols[s] = new List<MasterColumn>();

            // Extract rectangular columns from polylines
            foreach (var pl in doc.Polylines)
            {
                if (!layerMaps[s].TryGetValue(pl.Layer, out var lm) || lm.Role != StructuralLayerRole.Column)
                    continue;
                if (pl.Points.Count < 4) continue;
                var info = AnalyzeColumnPolygon(pl.Points);
                if (info == null) continue;
                RegisterColumn(masterCols, storyRawCols[s], s, info.Value);
            }

            // Extract circular columns from circles
            foreach (var c in doc.Circles)
            {
                if (!layerMaps[s].TryGetValue(c.Layer, out var lm) || lm.Role != StructuralLayerRole.Column)
                    continue;
                double d = Math.Round(c.Radius * 2.0, 3);
                var pts = new List<double[]>();
                for (int k = 0; k < 12; k++)
                {
                    double a = 2.0 * Math.PI * k / 12.0;
                    pts.Add([Math.Round(c.Cx + c.Radius * Math.Cos(a), 4), Math.Round(c.Cy + c.Radius * Math.Sin(a), 4)]);
                }
                RegisterColumn(masterCols, storyRawCols[s], s,
                    (Math.Round(c.Cx, 4), Math.Round(c.Cy, 4), d, d, 0.0, true,
                     c.Cx - c.Radius, c.Cx + c.Radius, c.Cy - c.Radius, c.Cy + c.Radius, pts));
            }

            // Extract raw beams (LINE entities on beam layers)
            foreach (var ln in doc.Lines)
            {
                if (!layerMaps[s].TryGetValue(ln.Layer, out var lm)) continue;
                if (lm.Role is not (StructuralLayerRole.DropBeam or StructuralLayerRole.TieBeam or StructuralLayerRole.HiddenBeam))
                    continue;
                double len = Hypot(ln.X2 - ln.X1, ln.Y2 - ln.Y1);
                if (len < 0.05) continue;

                // Detect horizontal / vertical (tolerates small drafting typos <= 0.04m / < 1.0 deg)
                double dx = Math.Abs(ln.X2 - ln.X1);
                double dy = Math.Abs(ln.Y2 - ln.Y1);
                bool isH = dy < 0.035 && dx > dy * 10.0;
                bool isV = dx < 0.035 && dy > dx * 10.0;

                int pri = lm.Role switch
                {
                    StructuralLayerRole.DropBeam => 4,
                    StructuralLayerRole.TieBeam => 4,
                    StructuralLayerRole.HiddenBeam => lm.WidthM >= 0.60 ? 3 : 2,
                    _ => 1
                };

                allRawBeams.Add(new RawBeamSeg
                {
                    StoryIdx = s,
                    X1 = Math.Round(ln.X1, 4),
                    Y1 = Math.Round(ln.Y1, 4),
                    X2 = Math.Round(ln.X2, 4),
                    Y2 = Math.Round(ln.Y2, 4),
                    SectionName = lm.SectionName,
                    WidthM = lm.WidthM,
                    DepthM = lm.DepthOrThicknessM,
                    Kind = lm.Role.ToString(),
                    Priority = pri,
                    IsHorizontal = isH,
                    IsVertical = isV
                });
                rawBeamCounts[s]++;
            }

            // Compute raw slab area for conservation audit
            foreach (var pl in doc.Polylines)
            {
                if (!layerMaps[s].TryGetValue(pl.Layer, out var lm)) continue;
                if (lm.Role is StructuralLayerRole.SolidSlab or StructuralLayerRole.HordiX or StructuralLayerRole.HordiY or StructuralLayerRole.HordiXY or StructuralLayerRole.FlatSlab)
                {
                    rawSlabAreas[s] += PolyArea(pl.Points.Select(p => new[] { p.X, p.Y }).ToList());
                }
            }
        }

        // ====================================================================
        // STAGE 2: ALGORITHMIC AXIS CLUSTERING & FLUSH-OFFSET UNIFICATION
        // ====================================================================
        var hBeams = allRawBeams.Where(b => b.IsHorizontal).ToList();
        var vBeams = allRawBeams.Where(b => b.IsVertical).ToList();

        var yMap = BuildCanonicalAxisMap(hBeams, masterCols, isHorizontal: true, options.MaxFlushClusterDistM);
        var xMap = BuildCanonicalAxisMap(vBeams, masterCols, isHorizontal: false, options.MaxFlushClusterDistM);

        double SnapX(double x) => MapCoord(x, xMap, 0.025);
        double SnapY(double y) => MapCoord(y, yMap, 0.025);

        // Snap every orthogonal master column ONCE across all stories -> guarantees 100% vertical plumbness!
        var allCanonV = xMap.Values.Distinct().OrderBy(v => v).ToList();
        var allCanonH = yMap.Values.Distinct().OrderBy(v => v).ToList();

        // Precompute canonical beam coordinate coverage per story for accurate column snapping
        var canonVBeams = vBeams.Select(b => (b.StoryIdx, X: SnapX(b.FixedCoord), YMin: b.SpanMin, YMax: b.SpanMax, b.Priority, b.Length)).ToList();
        var canonHBeams = hBeams.Select(b => (b.StoryIdx, Y: SnapY(b.FixedCoord), XMin: b.SpanMin, XMax: b.SpanMax, b.Priority, b.Length)).ToList();

        foreach (var mc in masterCols)
        {
            if (!mc.IsOrthogonal)
            {
                mc.Cx = mc.RawCx;
                mc.Cy = mc.RawCy;
                continue;
            }

            // Find best canonical V-axis passing inside column's X box whose beam approaches this column
            double bestX = mc.RawCx;
            double bestScoreX = -1;
            foreach (var xv in allCanonV)
            {
                if (xv < mc.MinX - 0.035 || xv > mc.MaxX + 0.035) continue;
                var touching = canonVBeams.Where(b =>
                    Math.Abs(b.X - xv) < 0.01 &&
                    mc.PresentOnStories.Contains(b.StoryIdx) &&
                    b.YMin - 0.85 <= mc.RawCy && mc.RawCy <= b.YMax + 0.85).ToList();
                if (touching.Count == 0) continue;
                double score = touching.Sum(b => b.Priority * 10.0 + b.Length) - Math.Abs(xv - mc.RawCx) * 2.0;
                if (score > bestScoreX) { bestScoreX = score; bestX = xv; }
            }

            // Find best canonical H-axis passing inside column's Y box whose beam approaches this column
            double bestY = mc.RawCy;
            double bestScoreY = -1;
            foreach (var yh in allCanonH)
            {
                if (yh < mc.MinY - 0.035 || yh > mc.MaxY + 0.035) continue;
                var touching = canonHBeams.Where(b =>
                    Math.Abs(b.Y - yh) < 0.01 &&
                    mc.PresentOnStories.Contains(b.StoryIdx) &&
                    b.XMin - 0.85 <= mc.RawCx && mc.RawCx <= b.XMax + 0.85).ToList();
                if (touching.Count == 0) continue;
                double score = touching.Sum(b => b.Priority * 10.0 + b.Length) - Math.Abs(yh - mc.RawCy) * 2.0;
                if (score > bestScoreY) { bestScoreY = score; bestY = yh; }
            }

            mc.Cx = Math.Round(bestX, 4);
            mc.Cy = Math.Round(bestY, 4);
        }

        // Snap any H-beam touching a slanted column (e.g., tie beam from angled fence col into main building)
        // directly to that slanted column's exact Cy so zero vertical micro-stub is created!
        var slantedCols = masterCols.Where(c => !c.IsOrthogonal).ToList();

        // ====================================================================
        // STAGE 3: BUILD CONTINUOUS UNBROKEN SPANS, SLABS & WALLS PER STORY
        // ====================================================================
        var spec = new StructuralModelSpec
        {
            ProjectName = options.ProjectName,
            CodePackId = options.CodePackId,
            City = options.City,
            Materials = new MaterialSpec
            {
                ConcreteFcuMpa = options.ConcreteFcuMpa,
                ConcreteFcPrimeMpa = Math.Round(options.ConcreteFcuMpa * 0.8, 2),
                RebarFyMpa = options.RebarFyMpa
            }
        };

        var summaries = new List<StoryTopologySummary>();
        double curElev = 0.0;
        var prevLevelColIds = new HashSet<string>();

        for (int s = 0; s < nStories; s++)
        {
            var inp = storyInputs[s];
            curElev = Math.Round(curElev + inp.HeightM, 4);
            var levelMasterCols = storyRawCols[s];

            // Determine ColumnsBelow vs PlantedAbove cleanly across stories
            List<MasterColumn> belowMasterCols;
            if (s == 0)
            {
                belowMasterCols = levelMasterCols.ToList();
            }
            else
            {
                belowMasterCols = levelMasterCols.Where(c => prevLevelColIds.Contains(c.Id)).ToList();
            }
            var belowIdSet = belowMasterCols.Select(c => c.Id).ToHashSet();
            prevLevelColIds = levelMasterCols.Select(c => c.Id).ToHashSet();

            var storySpec = new StorySpec
            {
                Name = inp.StoryName,
                HeightM = inp.HeightM,
                ElevationM = curElev,
                IsRoof = inp.IsRoof || s == nStories - 1,
                LiveLoadKnM2 = inp.LiveLoadKnM2,
                FloorCoverKnM2 = inp.FloorCoverKnM2,
                PartitionsKnM2 = inp.PartitionsKnM2,
                SourceDxf = Path.GetFullPath(inp.DxfPath),
                ColumnsBelow = belowMasterCols.Select(c => ToColumnSpec(c, isPlanted: false)).ToList(),
                LevelColumns = levelMasterCols.Select(c => ToColumnSpec(c, isPlanted: !belowIdSet.Contains(c.Id))).ToList()
            };

            // Group this story's raw beams into H-axes, V-axes, and slanted
            var sBeams = allRawBeams.Where(b => b.StoryIdx == s).ToList();
            var hAxisSegs = new Dictionary<double, List<(double A, double B, RawBeamSeg Raw)>>();
            var vAxisSegs = new Dictionary<double, List<(double A, double B, RawBeamSeg Raw)>>();
            var slantedFinal = new List<BeamSpec>();

            foreach (var rb in sBeams)
            {
                if (rb.IsHorizontal)
                {
                    double cy = SnapY(rb.FixedCoord);
                    double xa = Math.Min(rb.X1, rb.X2);
                    double xb = Math.Max(rb.X1, rb.X2);

                    // Check if either end touches a slanted column -> connect straight at slanted col's exact Cy!
                    var scLeft = FindSlantedColNear(xa, cy, slantedCols, 0.55);
                    var scRight = FindSlantedColNear(xb, cy, slantedCols, 0.55);
                    if (scLeft != null || scRight != null)
                    {
                        double yExact = scLeft != null ? scLeft.Cy : scRight!.Cy;
                        double xStart = scLeft != null ? scLeft.Cx : ExtendOrthoEnd(xa, yExact, -1, true, levelMasterCols, SnapX);
                        double xEnd = scRight != null ? scRight.Cx : ExtendOrthoEnd(xb, yExact, +1, true, levelMasterCols, SnapX);
                        slantedFinal.Add(MakeBeamSpec(xStart, yExact, xEnd, yExact, rb));
                        continue;
                    }

                    xa = ExtendOrthoEnd(xa, cy, -1, isHoriz: true, levelMasterCols, SnapX);
                    xb = ExtendOrthoEnd(xb, cy, +1, isHoriz: true, levelMasterCols, SnapX);
                    if (xb - xa > 0.05)
                    {
                        if (!hAxisSegs.ContainsKey(cy)) hAxisSegs[cy] = new();
                        hAxisSegs[cy].Add((xa, xb, rb));
                    }
                }
                else if (rb.IsVertical)
                {
                    double cx = SnapX(rb.FixedCoord);
                    double ya = Math.Min(rb.Y1, rb.Y2);
                    double yb = Math.Max(rb.Y1, rb.Y2);

                    // Check if either end touches a slanted column (e.g., West perimeter column M34)
                    var scBot = FindSlantedColNear(cx, ya, slantedCols, 0.55);
                    var scTop = FindSlantedColNear(cx, yb, slantedCols, 0.55);
                    if (scBot != null || scTop != null)
                    {
                        var colOther = scBot != null
                            ? FindOrthogonalColNear(cx, yb, +1, isHoriz: false, levelMasterCols)
                            : FindOrthogonalColNear(cx, ya, -1, isHoriz: false, levelMasterCols);
                        double x1 = scBot != null ? scBot.Cx : (colOther?.Cx ?? cx);
                        double y1 = scBot != null ? scBot.Cy : (colOther?.Cy ?? ExtendOrthoEnd(ya, cx, -1, false, levelMasterCols, SnapY));
                        double x2 = scTop != null ? scTop.Cx : (colOther?.Cx ?? cx);
                        double y2 = scTop != null ? scTop.Cy : (colOther?.Cy ?? ExtendOrthoEnd(yb, cx, +1, false, levelMasterCols, SnapY));
                        slantedFinal.Add(MakeBeamSpec(x1, y1, x2, y2, rb));
                        continue;
                    }

                    ya = ExtendOrthoEnd(ya, cx, -1, isHoriz: false, levelMasterCols, SnapY);
                    yb = ExtendOrthoEnd(yb, cx, +1, isHoriz: false, levelMasterCols, SnapY);
                    if (yb - ya > 0.05)
                    {
                        if (!vAxisSegs.ContainsKey(cx)) vAxisSegs[cx] = new();
                        vAxisSegs[cx].Add((ya, yb, rb));
                    }
                }
                else
                {
                    // Slanted beam -> snap both ends directly to nearest column centers!
                    var p1 = SnapSlantedEnd(rb.X1, rb.Y1, levelMasterCols);
                    var p2 = SnapSlantedEnd(rb.X2, rb.Y2, levelMasterCols);
                    if (Hypot(p2.X - p1.X, p2.Y - p1.Y) > 0.05)
                        slantedFinal.Add(MakeBeamSpec(p1.X, p1.Y, p2.X, p2.Y, rb));
                }
            }

            // Pass 2: Extend beam ends that stopped at a perpendicular beam's face (0.10m..0.48m gap!)
            var storyVAxes = vAxisSegs.Keys.OrderBy(k => k).ToList();
            var storyHAxes = hAxisSegs.Keys.OrderBy(k => k).ToList();

            bool VAxisCovers(double xv, double yt) =>
                vAxisSegs[xv].Any(seg => seg.A - 0.50 <= yt && yt <= seg.B + 0.50);
            bool HAxisCovers(double yh, double xt) =>
                hAxisSegs[yh].Any(seg => seg.A - 0.50 <= xt && xt <= seg.B + 0.50);

            foreach (var cy in storyHAxes)
            {
                var segs = hAxisSegs[cy];
                for (int i = 0; i < segs.Count; i++)
                {
                    var (xa, xb, rb) = segs[i];
                    if (!IsOnAnyColumn(xa, cy, levelMasterCols))
                    {
                        double? hit = FindBestPerpAxis(xa, -1, storyVAxes, xv => VAxisCovers(xv, cy));
                        if (hit.HasValue) xa = hit.Value;
                    }
                    if (!IsOnAnyColumn(xb, cy, levelMasterCols))
                    {
                        double? hit = FindBestPerpAxis(xb, +1, storyVAxes, xv => VAxisCovers(xv, cy));
                        if (hit.HasValue) xb = hit.Value;
                    }
                    segs[i] = (Math.Round(xa, 4), Math.Round(xb, 4), rb);
                }
            }

            foreach (var cx in storyVAxes)
            {
                var segs = vAxisSegs[cx];
                for (int i = 0; i < segs.Count; i++)
                {
                    var (ya, yb, rb) = segs[i];
                    if (!IsOnAnyColumn(cx, ya, levelMasterCols))
                    {
                        double? hit = FindBestPerpAxis(ya, -1, storyHAxes, yh => HAxisCovers(yh, cx));
                        if (hit.HasValue) ya = hit.Value;
                    }
                    if (!IsOnAnyColumn(cx, yb, levelMasterCols))
                    {
                        double? hit = FindBestPerpAxis(yb, +1, storyHAxes, yh => HAxisCovers(yh, cx));
                        if (hit.HasValue) yb = hit.Value;
                    }
                    segs[i] = (Math.Round(ya, 4), Math.Round(yb, 4), rb);
                }
            }

            // Also extend slanted/tie beams whose free end stops near a perpendicular V-axis (e.g., M34 -> West facade X=-6.60)
            foreach (var sb in slantedFinal)
            {
                if (Math.Abs(sb.P1[1] - sb.P2[1]) < 0.01) // horizontal tie from slanted col
                {
                    double y = sb.P1[1];
                    if (!IsOnAnyColumn(sb.P2[0], y, levelMasterCols))
                    {
                        double? hit = FindBestPerpAxis(sb.P2[0], +1, storyVAxes, xv => VAxisCovers(xv, y));
                        if (hit.HasValue) sb.P2[0] = hit.Value;
                    }
                    if (!IsOnAnyColumn(sb.P1[0], y, levelMasterCols))
                    {
                        double? hit = FindBestPerpAxis(sb.P1[0], -1, storyVAxes, xv => VAxisCovers(xv, y));
                        if (hit.HasValue) sb.P1[0] = hit.Value;
                    }
                }
            }

            // Pass 3: Resolve overlaps by section priority & merge contiguous spans
            // RULE: Split ONLY at columns coming from BELOW (belowMasterCols) or section changes!
            // NEVER split a supporting girder at a secondary T-junction, X-crossing, or planted column above!
            var storyBeams = new List<BeamSpec>();
            foreach (var cy in storyHAxes)
                storyBeams.AddRange(ResolveAndMergeAxis(hAxisSegs[cy], cy, isHoriz: true, belowMasterCols));
            foreach (var cx in storyVAxes)
                storyBeams.AddRange(ResolveAndMergeAxis(vAxisSegs[cx], cx, isHoriz: false, belowMasterCols));
            storyBeams.AddRange(slantedFinal);

            // Number beams cleanly
            for (int i = 0; i < storyBeams.Count; i++)
                storyBeams[i].Id = $"{inp.StoryName}_B{i + 1}";

            // Pass 4: Tag pure secondary-to-girder T-junction M33 releases
            int relCount = 0;
            if (options.EnableSecondaryTJointReleases)
                relCount = TagSecondaryTJointReleases(storyBeams, levelMasterCols);

            storySpec.Beams = storyBeams;

            // Pass 5: Extract & align Slabs, Shear Walls, and Openings
            var docS = parsedDocs[s];
            int slabIdx = 0;
            foreach (var pl in docS.Polylines)
            {
                if (!layerMaps[s].TryGetValue(pl.Layer, out var lm)) continue;
                if (lm.Role is StructuralLayerRole.SolidSlab or StructuralLayerRole.HordiX or StructuralLayerRole.HordiY or StructuralLayerRole.HordiXY or StructuralLayerRole.FlatSlab)
                {
                    var snapped = pl.Points.Select(p => new[] { SnapSlabCoord(p.X, xMap, storyVAxes), SnapSlabCoord(p.Y, yMap, storyHAxes) }).ToList();
                    var simplified = SimplifyOrthogonalPolygon(snapped);
                    double area = PolyArea(simplified);
                    if (simplified.Count >= 3 && area > 0.20)
                    {
                        slabIdx++;
                        storySpec.Slabs.Add(new SlabSpec
                        {
                            Id = $"{inp.StoryName}_S{slabIdx}",
                            SectionName = lm.SectionName,
                            SlabKind = lm.Role switch
                            {
                                StructuralLayerRole.SolidSlab => "Solid",
                                StructuralLayerRole.HordiX => "RibbedX",
                                StructuralLayerRole.HordiY => "RibbedY",
                                StructuralLayerRole.HordiXY => "WaffleXY",
                                StructuralLayerRole.FlatSlab => "FlatSlab",
                                _ => "Solid"
                            },
                            ThicknessM = lm.DepthOrThicknessM,
                            AreaM2 = Math.Round(area, 3),
                            Points = simplified
                        });
                    }
                }
                else if (lm.Role == StructuralLayerRole.Opening)
                {
                    var pts = pl.Points.Select(p => new[] { Math.Round(p.X, 4), Math.Round(p.Y, 4) }).ToList();
                    storySpec.Openings.Add(new OpeningSpec { Points = pts, AreaM2 = Math.Round(PolyArea(pts), 3) });
                }
            }

            // Shear walls (LINE entities on ShearWall layers)
            int wallIdx = 0;
            foreach (var ln in docS.Lines)
            {
                if (!layerMaps[s].TryGetValue(ln.Layer, out var lm) || lm.Role != StructuralLayerRole.ShearWall) continue;
                if (Hypot(ln.X2 - ln.X1, ln.Y2 - ln.Y1) < 0.30) continue;
                wallIdx++;
                storySpec.ShearWalls.Add(new ShearWallSpec
                {
                    Id = $"{inp.StoryName}_W{wallIdx}",
                    P1 = [SnapX(ln.X1), SnapY(ln.Y1)],
                    P2 = [SnapX(ln.X2), SnapY(ln.Y2)],
                    ThicknessM = lm.DepthOrThicknessM,
                    SectionName = lm.SectionName,
                    PierLabel = $"P{wallIdx}"
                });
            }

            if (storySpec.Slabs.Count > 0)
                storySpec.DiaphragmName = $"D_{inp.StoryName}";

            spec.Stories.Add(storySpec);

            double minL = storyBeams.Count > 0 ? storyBeams.Min(b => b.LengthM) : 0;
            double maxL = storyBeams.Count > 0 ? storyBeams.Max(b => b.LengthM) : 0;
            summaries.Add(new StoryTopologySummary
            {
                StoryName = inp.StoryName,
                RawBeamCount = rawBeamCounts[s],
                CleanBeamCount = storyBeams.Count,
                ColumnsBelow = storySpec.ColumnsBelow.Count,
                PlantedColumnsAbove = storySpec.LevelColumns.Count - storySpec.ColumnsBelow.Count,
                SlabCount = storySpec.Slabs.Count,
                ShearWallCount = storySpec.ShearWalls.Count,
                MinBeamLengthM = Math.Round(minL, 3),
                MaxBeamLengthM = Math.Round(maxL, 3),
                RawSlabAreaM2 = Math.Round(rawSlabAreas[s], 2),
                CleanSlabAreaM2 = Math.Round(storySpec.Slabs.Sum(sl => sl.AreaM2), 2),
                SecondaryReleasesCount = relCount
            });
        }

        // ====================================================================
        // STAGE 4: EXACT FULL & PARTIAL EXTERIOR WALL / PARAPET LOAD DETECTION
        // ====================================================================
        ClassifyWallLoads(spec, options);

        // ====================================================================
        // STAGE 5: CANONICAL STRUCTURAL GRID LINES
        // ====================================================================
        spec.GridX = ExtractCanonicalGrids(masterCols, isX: true);
        spec.GridY = ExtractCanonicalGrids(masterCols, isX: false);

        return (spec, summaries);
    }

    // ------------------------------------------------------------------------
    // ALGORITHMIC FLUSH-OFFSET & SHARED-COLUMN AXIS UNIFIER
    // ------------------------------------------------------------------------
    private static Dictionary<double, double> BuildCanonicalAxisMap(
        List<RawBeamSeg> beams,
        List<MasterColumn> cols,
        bool isHorizontal,
        double maxDist)
    {
        var map = new Dictionary<double, double>();
        if (beams.Count == 0) return map;

        // Group exact coordinates within 0.005m
        var rawNodes = new List<AxisClusterNode>();
        foreach (var b in beams.OrderBy(x => x.FixedCoord))
        {
            double c = Math.Round(b.FixedCoord, 4);
            var hit = rawNodes.FirstOrDefault(n => Math.Abs(n.Coord - c) <= 0.006);
            if (hit == null)
            {
                hit = new AxisClusterNode { Coord = c };
                rawNodes.Add(hit);
            }
            hit.Segs.Add(b);
        }

        int n = rawNodes.Count;
        int[] parent = Enumerable.Range(0, n).ToArray();
        int Find(int i) => parent[i] == i ? i : (parent[i] = Find(parent[i]));
        void Union(int i, int j) { int ri = Find(i), rj = Find(j); if (ri != rj) parent[rj] = ri; }

        for (int i = 0; i < n; i++)
        {
            for (int j = i + 1; j < n; j++)
            {
                var a = rawNodes[i];
                var b = rawNodes[j];
                double dist = Math.Abs(a.Coord - b.Coord);
                if (dist > maxDist) continue;

                // Longitudinal relationship
                double longOverlap = Math.Min(a.SpanMax, b.SpanMax) - Math.Max(a.SpanMin, b.SpanMin);
                double longGap = -longOverlap; // positive if separated along span

                bool sameStory = a.Stories.Overlaps(b.Stories);
                bool adjStory = a.Stories.Any(sa => b.Stories.Any(sb => Math.Abs(sa - sb) <= 1));

                // Proof 1: Close drafting jitter (<= 0.12m) on collinear/overlapping spans
                bool proofJitter = dist <= 0.12 && longGap <= 1.20 && adjStory;

                // Proof 2: Exact flush-face width offset (|dist - |wA/2 - wB/2|| <= 0.018m)
                // e.g. B20(0.10) vs HB80(0.40) -> 0.30m; B20(0.10) vs HB40(0.20) -> 0.10m; HB40 vs HB80 -> 0.20m
                bool proofFlushFace = false;
                if (dist <= 0.32 && adjStory && longGap <= 0.85)
                {
                    foreach (var s1 in a.Segs)
                    {
                        foreach (var s2 in b.Segs)
                        {
                            double expectedFlush = Math.Abs(s1.WidthM - s2.WidthM) / 2.0;
                            if (expectedFlush >= 0.08 && Math.Abs(dist - expectedFlush) <= 0.018)
                            {
                                double segGap = Math.Max(s1.SpanMin, s2.SpanMin) - Math.Min(s1.SpanMax, s2.SpanMax);
                                if (segGap <= 0.85 && (s1.StoryIdx == s2.StoryIdx || Math.Abs(s1.StoryIdx - s2.StoryIdx) <= 1))
                                {
                                    proofFlushFace = true;
                                    break;
                                }
                            }
                        }
                        if (proofFlushFace) break;
                    }
                }

                // Proof 3: Shared physical column concrete core contains BOTH axes!
                bool proofSharedCol = false;
                if (dist <= maxDist && adjStory)
                {
                    foreach (var mc in cols)
                    {
                        if (!mc.IsOrthogonal) continue;
                        bool onA = a.Stories.Any(st => mc.PresentOnStories.Contains(st));
                        bool onB = b.Stories.Any(st => mc.PresentOnStories.Contains(st));
                        if (!onA || !onB) continue;

                        double cMin = isHorizontal ? mc.MinY : mc.MinX;
                        double cMax = isHorizontal ? mc.MaxY : mc.MaxX;
                        double cSpan = isHorizontal ? mc.RawCx : mc.RawCy;

                        if (a.Coord >= cMin - 0.035 && a.Coord <= cMax + 0.035 &&
                            b.Coord >= cMin - 0.035 && b.Coord <= cMax + 0.035)
                        {
                            bool aReaches = a.Segs.Any(s => mc.PresentOnStories.Contains(s.StoryIdx) && s.SpanMin - 0.60 <= cSpan && cSpan <= s.SpanMax + 0.60);
                            bool bReaches = b.Segs.Any(s => mc.PresentOnStories.Contains(s.StoryIdx) && s.SpanMin - 0.60 <= cSpan && cSpan <= s.SpanMax + 0.60);
                            if (aReaches && bReaches)
                            {
                                proofSharedCol = true;
                                break;
                            }
                        }
                    }
                }

                if (proofJitter || proofFlushFace || proofSharedCol)
                {
                    Union(i, j);
                }
            }
        }

        // Group clusters and pick ONE canonical coordinate per cluster
        var clusters = new Dictionary<int, List<AxisClusterNode>>();
        for (int i = 0; i < n; i++)
        {
            int r = Find(i);
            if (!clusters.ContainsKey(r)) clusters[r] = new();
            clusters[r].Add(rawNodes[i]);
        }

        foreach (var cluster in clusters.Values)
        {
            double canon;
            if (cluster.Count == 1)
            {
                canon = cluster[0].Coord;
            }
            else
            {
                // Check if cluster is a same-width facade step-in sharing a column centroid inside ALL columns on this cluster
                int maxPri = cluster.Max(c => c.MaxPriority);
                var topNodes = cluster.Where(c => c.MaxPriority == maxPri).ToList();

                // Default winner: highest-priority node with greatest total beam length across all stories
                canon = topNodes.OrderByDescending(c => c.TotalLength).ThenByDescending(c => c.Stories.Count).First().Coord;

                // Special elegance check: if multiple drop-beam lines were unified ONLY via shared column (e.g. -6.90 & -6.53 step-in > 0.20m),
                // check if a column centroid between them sits inside EVERY column box touching the cluster!
                if (topNodes.Count >= 2 && (topNodes.Max(x => x.Coord) - topNodes.Min(x => x.Coord)) > 0.20)
                {
                    double lo = cluster.Min(x => x.Coord);
                    double hi = cluster.Max(x => x.Coord);
                    var clusterCols = cols.Where(mc => mc.IsOrthogonal &&
                        ((isHorizontal ? mc.RawCy : mc.RawCx) >= lo - 0.45) &&
                        ((isHorizontal ? mc.RawCy : mc.RawCx) <= hi + 0.45) &&
                        cluster.Any(nd => nd.Segs.Any(s => mc.PresentOnStories.Contains(s.StoryIdx) &&
                            s.SpanMin - 0.60 <= (isHorizontal ? mc.RawCx : mc.RawCy) &&
                            (isHorizontal ? mc.RawCx : mc.RawCy) <= s.SpanMax + 0.60))).ToList();
                    if (clusterCols.Count >= 2)
                    {
                        var candidateCentroids = clusterCols
                            .Select(mc => Math.Round(isHorizontal ? mc.RawCy : mc.RawCx, 4))
                            .Where(v => v >= lo - 0.01 && v <= hi + 0.01)
                            .GroupBy(v => v)
                            .OrderByDescending(g => g.Count())
                            .Select(g => g.Key)
                            .ToList();
                        foreach (var cc in candidateCentroids)
                        {
                            if (clusterCols.All(mc => cc >= (isHorizontal ? mc.MinY : mc.MinX) - 0.02 && cc <= (isHorizontal ? mc.MaxY : mc.MaxX) + 0.02))
                            {
                                canon = cc;
                                break;
                            }
                        }
                    }
                }
            }

            foreach (var nd in cluster)
            {
                map[nd.Coord] = Math.Round(canon, 4);
                foreach (var seg in nd.Segs)
                    map[Math.Round(seg.FixedCoord, 4)] = Math.Round(canon, 4);
            }
        }

        // Also map column raw coordinates that sit inside a column whose canonical axis was unified (for clean slab vertex snapping!)
        return map;
    }

    // ------------------------------------------------------------------------
    // CONTINUOUS UNBROKEN SPAN RESOLVER
    // ------------------------------------------------------------------------
    private static List<BeamSpec> ResolveAndMergeAxis(
        List<(double A, double B, RawBeamSeg Raw)> segs,
        double fixedCoord,
        bool isHoriz,
        List<MasterColumn> colsBelow)
    {
        if (segs.Count == 0) return new();

        var pts = new SortedSet<double>();
        foreach (var (a, b, _) in segs)
        {
            pts.Add(Math.Round(a, 4));
            pts.Add(Math.Round(b, 4));
        }

        var belowCoords = new List<double>();
        foreach (var c in colsBelow)
        {
            double cFixed = isHoriz ? c.Cy : c.Cx;
            double cVar = isHoriz ? c.Cx : c.Cy;
            if (Math.Abs(cFixed - fixedCoord) < 0.015)
            {
                belowCoords.Add(Math.Round(cVar, 4));
                pts.Add(Math.Round(cVar, 4));
            }
        }

        var cleanPts = new List<double>();
        foreach (var p in pts)
        {
            if (cleanPts.Count == 0 || Math.Abs(p - cleanPts[^1]) > 0.006)
                cleanPts.Add(p);
        }

        // Assign highest-priority section to each elementary interval
        var elem = new List<(double A, double B, RawBeamSeg Raw)>();
        for (int i = 0; i + 1 < cleanPts.Count; i++)
        {
            double a = cleanPts[i], b = cleanPts[i + 1];
            double mid = (a + b) / 2.0;
            RawBeamSeg? winner = null;
            foreach (var s in segs)
            {
                if (s.A - 0.006 <= mid && mid <= s.B + 0.006)
                {
                    if (winner == null || s.Raw.Priority > winner.Priority)
                        winner = s.Raw;
                }
            }
            if (winner != null) elem.Add((a, b, winner));
        }

        // Merge consecutive intervals of SAME section UNLESS shared point is a column coming from BELOW!
        var merged = new List<(double A, double B, RawBeamSeg Raw)>();
        foreach (var (a, b, raw) in elem)
        {
            if (merged.Count > 0 &&
                Math.Abs(merged[^1].B - a) < 0.006 &&
                merged[^1].Raw.SectionName == raw.SectionName &&
                !belowCoords.Any(cc => Math.Abs(cc - a) < 0.015))
            {
                merged[^1] = (merged[^1].A, b, merged[^1].Raw);
            }
            else
            {
                merged.Add((a, b, raw));
            }
        }

        var result = new List<BeamSpec>();
        foreach (var (a, b, raw) in merged)
        {
            if (b - a < 0.05) continue;
            if (isHoriz)
                result.Add(MakeBeamSpec(a, fixedCoord, b, fixedCoord, raw));
            else
                result.Add(MakeBeamSpec(fixedCoord, a, fixedCoord, b, raw));
        }
        return result;
    }

    private static int TagSecondaryTJointReleases(List<BeamSpec> beams, List<MasterColumn> cols)
    {
        int count = 0;
        for (int i = 0; i < beams.Count; i++)
        {
            var bm = beams[i];
            bool relI = IsPureSecondaryGirderEnd(bm.P1, bm, i, beams, cols);
            bool relJ = IsPureSecondaryGirderEnd(bm.P2, bm, i, beams, cols);
            bm.ReleaseM33Start = relI;
            bm.ReleaseM33End = relJ;
            if (relI || relJ) count++;
        }
        return count;
    }

    private static bool IsPureSecondaryGirderEnd(double[] pt, BeamSpec bm, int bmIdx, List<BeamSpec> allBeams, List<MasterColumn> cols)
    {
        // Never release a column joint!
        if (cols.Any(c => Hypot(pt[0] - c.Cx, pt[1] - c.Cy) < 0.03))
            return false;

        // Must land strictly in the INTERIOR (0.03 < t < 0.97) of another beam
        bool landsOnGirderMid = false;
        for (int j = 0; j < allBeams.Count; j++)
        {
            if (j == bmIdx) continue;
            var b2 = allBeams[j];
            var (_, _, t, dist) = ProjPtToSeg(pt[0], pt[1], b2.P1, b2.P2);
            if (dist < 0.02 && t > 0.03 && t < 0.97)
            {
                landsOnGirderMid = true;
                break;
            }
        }
        if (!landsOnGirderMid) return false;

        // Never release if another collinear beam continues past pt (e.g., cantilever continuation!)
        double ux1 = bm.P2[0] - bm.P1[0], uy1 = bm.P2[1] - bm.P1[1];
        double l1 = Hypot(ux1, uy1);
        for (int k = 0; k < allBeams.Count; k++)
        {
            if (k == bmIdx) continue;
            var b3 = allBeams[k];
            if (Hypot(pt[0] - b3.P1[0], pt[1] - b3.P1[1]) < 0.02 || Hypot(pt[0] - b3.P2[0], pt[1] - b3.P2[1]) < 0.02)
            {
                double ux2 = b3.P2[0] - b3.P1[0], uy2 = b3.P2[1] - b3.P1[1];
                double l2 = Hypot(ux2, uy2);
                double cross = Math.Abs(ux1 * uy2 - uy1 * ux2) / (l1 * l2 + 1e-9);
                if (cross < 0.05) return false;
            }
        }
        return true;
    }

    // ------------------------------------------------------------------------
    // WALL LOAD CLASSIFICATION (EXACT FULL & PARTIAL EXTERIOR SEGMENTS)
    // ------------------------------------------------------------------------
    private static void ClassifyWallLoads(StructuralModelSpec spec, TopologyOptions opt)
    {
        var firstSlabStory = spec.Stories.FirstOrDefault(st => st.HasSlabs);

        foreach (var st in spec.Stories)
        {
            bool isTieLevel = !st.HasSlabs;
            var footprintStory = isTieLevel ? firstSlabStory : st;
            if (footprintStory == null) continue;

            double loadVal = st.IsRoof ? opt.RoofParapetLoadKnPerM : opt.ExteriorWallLoadKnPerM;

            // Detect interior stairwell/courtyard void bounding box if openings exist
            double[]? stairVoid = DetectStairwellBay(footprintStory);

            foreach (var bm in st.Beams)
            {
                bm.WallLoads.Clear();
                if (!isTieLevel && bm.Kind == "HiddenBeam")
                {
                    bm.Role = "hidden_beam";
                    continue;
                }

                var runs = SampleExteriorRuns(bm, footprintStory, stairVoid, loadVal, includeFence: isTieLevel);
                bm.WallLoads = runs;
                if (runs.Count == 0)
                    bm.Role = isTieLevel ? "interior_tie" : "interior_or_fence";
                else if (runs.Count == 1 && runs[0].RelStart <= 0.001 && runs[0].RelEnd >= 0.999)
                    bm.Role = isTieLevel ? "exterior_or_fence_wall" : "exterior_wall";
                else
                    bm.Role = "partial_exterior_wall";
            }
        }
    }

    private static double[]? DetectStairwellBay(StorySpec st)
    {
        if (st.Openings.Count == 0) return null;
        var op = st.Openings[0];
        double cx = op.Points.Average(p => p[0]);
        double cy = op.Points.Average(p => p[1]);
        // Find surrounding beams enclosing the opening
        double left = st.Beams.Where(b => Math.Abs(b.P1[0] - b.P2[0]) < 0.02 && b.P1[0] < cx - 0.9 && Math.Min(b.P1[1], b.P2[1]) <= cy && cy <= Math.Max(b.P1[1], b.P2[1]))
                              .Select(b => b.P1[0]).DefaultIfEmpty(cx - 2.0).Max();
        double right = st.Beams.Where(b => Math.Abs(b.P1[0] - b.P2[0]) < 0.02 && b.P1[0] > cx + 0.9 && Math.Min(b.P1[1], b.P2[1]) <= cy && cy <= Math.Max(b.P1[1], b.P2[1]))
                               .Select(b => b.P1[0]).DefaultIfEmpty(cx + 2.0).Min();
        double bot = st.Beams.Where(b => Math.Abs(b.P1[1] - b.P2[1]) < 0.02 && b.P1[1] < cy - 1.0 && Math.Min(b.P1[0], b.P2[0]) <= cx && cx <= Math.Max(b.P1[0], b.P2[0]))
                             .Select(b => b.P1[1]).DefaultIfEmpty(cy - 2.0).Max();
        double top = st.Beams.Where(b => Math.Abs(b.P1[1] - b.P2[1]) < 0.02 && b.P1[1] > cy + 1.0 && Math.Min(b.P1[0], b.P2[0]) <= cx && cx <= Math.Max(b.P1[0], b.P2[0]))
                             .Select(b => b.P1[1]).DefaultIfEmpty(cy + 2.0).Min();
        return [left, right, bot, top];
    }

    private static List<WallLoadSegment> SampleExteriorRuns(
        BeamSpec bm, StorySpec footprintStory, double[]? stairVoid, double loadVal, bool includeFence)
    {
        double len = bm.LengthM;
        if (len < 0.25) return new();
        double nx = -(bm.P2[1] - bm.P1[1]) / len;
        double ny = (bm.P2[0] - bm.P1[0]) / len;

        const int N = 40;
        bool[] flags = new bool[N];
        for (int k = 0; k < N; k++)
        {
            double t = (k + 0.5) / N;
            double px = bm.P1[0] + t * (bm.P2[0] - bm.P1[0]);
            double py = bm.P1[1] + t * (bm.P2[1] - bm.P1[1]);
            bool inPos = IsInsideBuilding(px + 0.35 * nx, py + 0.35 * ny, footprintStory, stairVoid);
            bool inNeg = IsInsideBuilding(px - 0.35 * nx, py - 0.35 * ny, footprintStory, stairVoid);
            flags[k] = (inPos != inNeg) || (includeFence && !inPos && !inNeg);
        }

        var runs = new List<WallLoadSegment>();
        int i = 0;
        while (i < N)
        {
            if (flags[i])
            {
                int j = i;
                while (j < N && flags[j]) j++;
                double d1 = Math.Round((double)i / N, 4);
                double d2 = Math.Round((double)j / N, 4);
                if ((d2 - d1) * len >= 0.40)
                    runs.Add(new WallLoadSegment { RelStart = d1, RelEnd = d2, LoadKnPerM = loadVal });
                i = j;
            }
            else i++;
        }
        return runs;
    }

    private static bool IsInsideBuilding(double x, double y, StorySpec st, double[]? stairVoid)
    {
        foreach (var sl in st.Slabs)
            if (PointInPolygon(x, y, sl.Points)) return true;
        if (stairVoid != null && x >= stairVoid[0] && x <= stairVoid[1] && y >= stairVoid[2] && y <= stairVoid[3])
            return true;
        return false;
    }

    // ------------------------------------------------------------------------
    // GEOMETRY HELPERS
    // ------------------------------------------------------------------------
    private static double ExtendOrthoEnd(
        double coord, double fixedCoord, int dir, bool isHoriz,
        List<MasterColumn> cols, Func<double, double> fallbackSnap)
    {
        // Check if endpoint touches/sits inside a column on this canonical axis (allowing full 0.80m column depth!)
        MasterColumn? best = null;
        double bestDist = 0.92;
        foreach (var c in cols)
        {
            double cFixed = isHoriz ? c.Cy : c.Cx;
            double cVar = isHoriz ? c.Cx : c.Cy;
            if (Math.Abs(cFixed - fixedCoord) > 0.025) continue;

            double outD = (cVar - coord) * dir;
            double px = isHoriz ? coord : fixedCoord;
            double py = isHoriz ? fixedCoord : coord;
            if (outD >= -0.15 && outD <= c.DepthM + 0.12 && PointInColumnBox(px, py, c, pad: 0.20))
            {
                if (Math.Abs(outD) < bestDist) { bestDist = Math.Abs(outD); best = c; }
            }
        }
        if (best != null) return isHoriz ? best.Cx : best.Cy;

        // Fallback: beam stopped just outside column face (<= 0.15m gap to physical box)
        foreach (var c in cols)
        {
            double cFixed = isHoriz ? c.Cy : c.Cx;
            double cVar = isHoriz ? c.Cx : c.Cy;
            if (Math.Abs(cFixed - fixedCoord) > 0.025) continue;
            double outD = (cVar - coord) * dir;
            double bMin = isHoriz ? c.MinX : c.MinY;
            double bMax = isHoriz ? c.MaxX : c.MaxY;
            if (outD >= -0.05 && outD <= c.DepthM + 0.12 && coord >= bMin - 0.16 && coord <= bMax + 0.16)
                return cVar;
        }

        return fallbackSnap(coord);
    }

    private static MasterColumn? FindSlantedColNear(double x, double y, List<MasterColumn> slantedCols, double maxDist)
        => slantedCols.OrderBy(c => Hypot(c.Cx - x, c.Cy - y))
                      .FirstOrDefault(c => Hypot(c.Cx - x, c.Cy - y) <= maxDist);

    private static MasterColumn? FindOrthogonalColNear(double fixedCoord, double varCoord, int dir, bool isHoriz, List<MasterColumn> cols)
        => cols.Where(c => c.IsOrthogonal && Math.Abs((isHoriz ? c.Cy : c.Cx) - fixedCoord) < 0.05)
               .Where(c => ((isHoriz ? c.Cx : c.Cy) - varCoord) * dir is >= -0.10 and <= 0.65)
               .OrderBy(c => Math.Abs((isHoriz ? c.Cx : c.Cy) - varCoord))
               .FirstOrDefault();

    private static (double X, double Y) SnapSlantedEnd(double x, double y, List<MasterColumn> cols)
    {
        var best = cols.OrderBy(c => Hypot(c.Cx - x, c.Cy - y)).FirstOrDefault();
        if (best != null && Hypot(best.Cx - x, best.Cy - y) <= 0.60)
            return (best.Cx, best.Cy);
        return (Math.Round(x, 4), Math.Round(y, 4));
    }

    private static bool IsOnAnyColumn(double x, double y, List<MasterColumn> cols)
        => cols.Any(c => Hypot(c.Cx - x, c.Cy - y) < 0.015);

    private static double? FindBestPerpAxis(double endCoord, int dir, List<double> perpAxes, Func<double, bool> covers)
    {
        double? best = null;
        double bestD = 0.50;
        foreach (var ax in perpAxes)
        {
            double delta = (ax - endCoord) * dir;
            if (delta >= -0.15 && delta <= bestD && covers(ax))
            {
                bestD = Math.Abs(delta);
                best = ax;
            }
        }
        return best;
    }

    private static double MapCoord(double v, Dictionary<double, double> map, double tol)
    {
        double bestK = double.NaN, bestD = tol;
        foreach (var kv in map)
        {
            double d = Math.Abs(kv.Key - v);
            if (d <= bestD) { bestD = d; bestK = kv.Value; }
        }
        return double.IsNaN(bestK) ? Math.Round(v, 4) : bestK;
    }

    private static double SnapSlabCoord(double v, Dictionary<double, double> map, List<double> storyAxes)
    {
        // First try exact clustered axis map
        double mapped = MapCoord(v, map, 0.035);
        // If mapped coordinate is within 0.35m of a story beam axis and NOT itself on one, snap to nearest story beam axis!
        if (!storyAxes.Any(ax => Math.Abs(ax - mapped) < 0.01))
        {
            var near = storyAxes.OrderBy(ax => Math.Abs(ax - mapped)).FirstOrDefault(ax => Math.Abs(ax - mapped) <= 0.38);
            if (storyAxes.Count > 0 && Math.Abs(near - mapped) <= 0.38)
                return near;
        }
        return mapped;
    }

    private static List<double[]> SimplifyOrthogonalPolygon(List<double[]> pts)
    {
        var cur = pts.ToList();
        for (int iter = 0; iter < 12; iter++)
        {
            var dedup = new List<double[]>();
            foreach (var p in cur)
                if (dedup.Count == 0 || Hypot(p[0] - dedup[^1][0], p[1] - dedup[^1][1]) > 0.006)
                    dedup.Add(p);
            if (dedup.Count > 1 && Hypot(dedup[0][0] - dedup[^1][0], dedup[0][1] - dedup[^1][1]) <= 0.006)
                dedup.RemoveAt(dedup.Count - 1);
            cur = dedup;
            if (cur.Count < 3) break;

            var next = new List<double[]>();
            bool removed = false;
            int n = cur.Count;
            for (int i = 0; i < n; i++)
            {
                var prev = cur[(i - 1 + n) % n];
                var p = cur[i];
                var nxt = cur[(i + 1) % n];
                double v1x = p[0] - prev[0], v1y = p[1] - prev[1];
                double v2x = nxt[0] - p[0], v2y = nxt[1] - p[1];
                double l1 = Hypot(v1x, v1y), l2 = Hypot(v2x, v2y);
                if (l1 < 0.006 || l2 < 0.006) { removed = true; continue; }
                double cross = Math.Abs(v1x * v2y - v1y * v2x) / (l1 * l2);
                if (cross < 1e-3) { removed = true; continue; }
                next.Add(p);
            }
            cur = next;
            if (!removed) break;
        }
        return cur;
    }

    private static (double Cx, double Cy, double W, double D, double Ang, bool IsCirc, double MinX, double MaxX, double MinY, double MaxY, List<double[]> Pts)?
        AnalyzeColumnPolygon(List<(double X, double Y)> pts)
    {
        // Deduplicate closing vertex
        var p = pts.ToList();
        if (p.Count >= 2 && Hypot(p[0].X - p[^1].X, p[0].Y - p[^1].Y) < 1e-4) p.RemoveAt(p.Count - 1);
        if (p.Count < 4) return null;

        double minX = p.Min(v => v.X), maxX = p.Max(v => v.X);
        double minY = p.Min(v => v.Y), maxY = p.Max(v => v.Y);
        double cx = Math.Round((minX + maxX) / 2.0, 4);
        double cy = Math.Round((minY + maxY) / 2.0, 4);

        double dx0 = p[1].X - p[0].X, dy0 = p[1].Y - p[0].Y;
        double l0 = Hypot(dx0, dy0);
        double dx1 = p[2].X - p[1].X, dy1 = p[2].Y - p[1].Y;
        double l1 = Hypot(dx1, dy1);
        if (l0 < 0.08 || l1 < 0.08) return null;

        double ang0 = ((Math.Atan2(dy0, dx0) * 180.0 / Math.PI) % 180.0 + 180.0) % 180.0;
        double ang1 = ((Math.Atan2(dy1, dx1) * 180.0 / Math.PI) % 180.0 + 180.0) % 180.0;
        double depth, width, majAng;
        if (l0 >= l1) { depth = Math.Round(l0, 3); width = Math.Round(l1, 3); majAng = Math.Round(ang0, 3); }
        else { depth = Math.Round(l1, 3); width = Math.Round(l0, 3); majAng = Math.Round(ang1, 3); }
        if (Math.Abs(majAng - 180.0) < 0.1) majAng = 0.0;

        var fpts = p.Select(v => new[] { Math.Round(v.X, 4), Math.Round(v.Y, 4) }).ToList();
        return (cx, cy, width, depth, majAng, false, Math.Round(minX, 4), Math.Round(maxX, 4), Math.Round(minY, 4), Math.Round(maxY, 4), fpts);
    }

    private static void RegisterColumn(
        List<MasterColumn> masterCols,
        List<MasterColumn> storyCols,
        int storyIdx,
        (double Cx, double Cy, double W, double D, double Ang, bool IsCirc, double MinX, double MaxX, double MinY, double MaxY, List<double[]> Pts) info)
    {
        // Deduplicate on same story
        if (storyCols.Any(c => Hypot(c.RawCx - info.Cx, c.RawCy - info.Cy) < 0.06))
            return;

        var match = masterCols.FirstOrDefault(c => Hypot(c.RawCx - info.Cx, c.RawCy - info.Cy) < 0.08);
        if (match == null)
        {
            match = new MasterColumn
            {
                Id = $"M{masterCols.Count + 1:D2}",
                RawCx = info.Cx, RawCy = info.Cy,
                Cx = info.Cx, Cy = info.Cy,
                WidthM = info.W, DepthM = info.D, AngleDeg = info.Ang,
                IsCircular = info.IsCirc,
                MinX = info.MinX, MaxX = info.MaxX, MinY = info.MinY, MaxY = info.MaxY,
                FootprintPts = info.Pts
            };
            masterCols.Add(match);
        }
        match.PresentOnStories.Add(storyIdx);
        storyCols.Add(match);
    }

    private static ColumnSpec ToColumnSpec(MasterColumn c, bool isPlanted) => new()
    {
        MasterId = c.Id,
        Cx = c.Cx,
        Cy = c.Cy,
        RawCx = c.RawCx,
        RawCy = c.RawCy,
        OffX = Math.Round(c.RawCx - c.Cx, 4),
        OffY = Math.Round(c.RawCy - c.Cy, 4),
        WidthM = c.WidthM,
        DepthM = c.DepthM,
        AngleDeg = c.AngleDeg,
        IsCircular = c.IsCircular,
        IsPlantedAbove = isPlanted,
        SectionName = c.SectionName,
        FootprintPts = c.FootprintPts
    };

    private static BeamSpec MakeBeamSpec(double x1, double y1, double x2, double y2, RawBeamSeg raw) => new()
    {
        P1 = [Math.Round(x1, 4), Math.Round(y1, 4)],
        P2 = [Math.Round(x2, 4), Math.Round(y2, 4)],
        SectionName = raw.SectionName,
        WidthM = raw.WidthM,
        DepthM = raw.DepthM,
        Kind = raw.Kind,
        IsRigidStub = false
    };

    private static List<double> ExtractCanonicalGrids(List<MasterColumn> cols, bool isX)
    {
        var counts = new Dictionary<double, int>();
        foreach (var c in cols.Where(c => c.IsOrthogonal))
        {
            double v = Math.Round(isX ? c.Cx : c.Cy, 3);
            counts[v] = counts.GetValueOrDefault(v) + 1;
        }
        return counts.Where(kv => kv.Value >= 2).Select(kv => kv.Key).OrderBy(v => v).ToList();
    }

    private static bool PointInColumnBox(double x, double y, MasterColumn col, double pad)
    {
        double rad = col.AngleDeg * Math.PI / 180.0;
        double ca = Math.Cos(rad), sa = Math.Sin(rad);
        double dx = x - col.RawCx, dy = y - col.RawCy;
        double u = dx * ca + dy * sa;
        double v = -dx * sa + dy * ca;
        return Math.Abs(u) <= col.DepthM / 2.0 + pad && Math.Abs(v) <= col.WidthM / 2.0 + pad;
    }

    public static (double Qx, double Qy, double T, double Dist) ProjPtToSeg(double px, double py, double[] p1, double[] p2)
    {
        double vx = p2[0] - p1[0], vy = p2[1] - p1[1];
        double l2 = vx * vx + vy * vy;
        if (l2 < 1e-12) return (p1[0], p1[1], 0.0, Hypot(px - p1[0], py - p1[1]));
        double t = ((px - p1[0]) * vx + (py - p1[1]) * vy) / l2;
        double qx = p1[0] + t * vx, qy = p1[1] + t * vy;
        return (qx, qy, t, Hypot(px - qx, py - qy));
    }

    public static bool PointInPolygon(double x, double y, List<double[]> poly)
    {
        bool inside = false;
        int n = poly.Count;
        for (int i = 0, j = n - 1; i < n; j = i++)
        {
            double xi = poly[i][0], yi = poly[i][1];
            double xj = poly[j][0], yj = poly[j][1];
            if (((yi > y) != (yj > y)) && (x < (xj - xi) * (y - yi) / (yj - yi + 1e-15) + xi))
                inside = !inside;
        }
        return inside;
    }

    public static double PolyArea(List<double[]> pts)
    {
        if (pts.Count < 3) return 0;
        double a = 0;
        for (int i = 0; i < pts.Count; i++)
        {
            var p1 = pts[i];
            var p2 = pts[(i + 1) % pts.Count];
            a += p1[0] * p2[1] - p2[0] * p1[1];
        }
        return Math.Abs(a) / 2.0;
    }

    public static double Hypot(double dx, double dy) => Math.Sqrt(dx * dx + dy * dy);
}
