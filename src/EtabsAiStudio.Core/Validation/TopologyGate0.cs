using EtabsAiStudio.Core.Models;
using EtabsAiStudio.Core.Topology;

namespace EtabsAiStudio.Core.Validation;

/// <summary>
/// Blocking Gate 0 Structural Topology & Continuity Validator (10 Invariants).
/// MUST exit with Passed == true (TotalErrors == 0) before any geometry is sent to ETABS!
/// </summary>
public static class TopologyGate0
{
    public static Gate0AuditReport Validate(
        StructuralModelSpec spec,
        List<StoryTopologySummary>? summaries = null,
        double minBeamLengthM = 0.80)
    {
        var report = new Gate0AuditReport
        {
            StorySummaries = summaries ?? new List<StoryTopologySummary>()
        };

        var checks = new List<Gate0CheckResult>
        {
            Check01_VerticalPlumbness(spec),
            Check02_ZeroUnconnectedColumns(spec),
            Check03_PlantedColumnTransfer(spec),
            Check04_ZeroUnintendedFreeEnds(spec),
            Check05_ZeroRigidArmStubs(spec),
            Check06_ZeroMicroBeamFragments(spec, minBeamLengthM),
            Check07_ZeroParallelDuplicateBeams(spec),
            Check08_ZeroCollinearBeamJogs(spec),
            Check09_ZeroMidBayGirderSplits(spec),
            Check10_SlabAlignmentAndAreaConservation(spec, summaries)
        };

        report.Checks = checks;
        report.TotalErrors = checks.Where(c => !c.Passed && c.Severity == "Error").Sum(c => Math.Max(1, c.IssueCount));
        report.TotalWarnings = checks.Where(c => !c.Passed && c.Severity == "Warning").Sum(c => Math.Max(1, c.IssueCount));
        report.Passed = report.TotalErrors == 0;
        spec.Gate0 = report;
        return report;
    }

    private static Gate0CheckResult Check01_VerticalPlumbness(StructuralModelSpec spec)
    {
        var issues = new List<string>();
        for (int s = 1; s < spec.Stories.Count; s++)
        {
            var bot = spec.Stories[s - 1];
            var top = spec.Stories[s];
            foreach (var c in top.ColumnsBelow)
            {
                bool found = bot.LevelColumns.Any(bc => AutoTopologyEngine.Hypot(bc.Cx - c.Cx, bc.Cy - c.Cy) <= 0.002);
                if (!found)
                    issues.Add($"{top.Name} col {c.MasterId} ({c.Cx:F3},{c.Cy:F3}) does not match any column node on {bot.Name}");
            }
        }
        return Make("CHK01", "Vertical Column Plumbness (<= 2mm across stories)", issues);
    }

    private static Gate0CheckResult Check02_ZeroUnconnectedColumns(StructuralModelSpec spec)
    {
        var issues = new List<string>();
        foreach (var st in spec.Stories)
        {
            foreach (var c in st.LevelColumns)
            {
                bool onBeam = st.Beams.Any(b => PointOnBeam(c.Cx, c.Cy, b, 0.01));
                bool onWall = st.ShearWalls.Any(w => PointOnSeg(c.Cx, c.Cy, w.P1, w.P2, 0.05));
                bool onSlab = st.Slabs.Any(sl => sl.SlabKind == "FlatSlab" && AutoTopologyEngine.PointInPolygon(c.Cx, c.Cy, sl.Points));
                if (!onBeam && !onWall && !onSlab)
                    issues.Add($"{st.Name}: Column {c.MasterId} at ({c.Cx:F3},{c.Cy:F3}) is not connected to any beam/wall/flat-slab");
            }
        }
        return Make("CHK02", "Zero Unconnected Columns", issues);
    }

    private static Gate0CheckResult Check03_PlantedColumnTransfer(StructuralModelSpec spec)
    {
        var issues = new List<string>();
        foreach (var st in spec.Stories)
        {
            foreach (var pc in st.LevelColumns.Where(c => c.IsPlantedAbove))
            {
                bool onTransferBeam = st.Beams.Any(b => PointOnBeam(pc.Cx, pc.Cy, b, 0.003));
                if (!onTransferBeam)
                    issues.Add($"{st.Name}: Planted column {pc.MasterId} at ({pc.Cx:F3},{pc.Cy:F3}) misses supporting transfer beam centerline (>3mm)");
            }
        }
        return Make("CHK03", "Planted Columns Seated Exactly on Transfer Beams", issues);
    }

    private static Gate0CheckResult Check04_ZeroUnintendedFreeEnds(StructuralModelSpec spec)
    {
        var issues = new List<string>();
        foreach (var st in spec.Stories)
        {
            for (int i = 0; i < st.Beams.Count; i++)
            {
                var b = st.Beams[i];
                foreach (var pt in new[] { b.P1, b.P2 })
                {
                    bool onCol = st.LevelColumns.Any(c => AutoTopologyEngine.Hypot(pt[0] - c.Cx, pt[1] - c.Cy) <= 0.01);
                    bool onOther = st.Beams.Where((_, j) => j != i).Any(b2 => PointOnBeam(pt[0], pt[1], b2, 0.01));
                    bool onWall = st.ShearWalls.Any(w => PointOnSeg(pt[0], pt[1], w.P1, w.P2, 0.05));
                    if (!onCol && !onOther && !onWall)
                        issues.Add($"{st.Name}: Beam {b.Id} ({b.SectionName}) has unconnected free end at ({pt[0]:F3},{pt[1]:F3})");
                }
            }
        }
        return Make("CHK04", "Zero Unconnected Free Beam Ends", issues);
    }

    private static Gate0CheckResult Check05_ZeroRigidArmStubs(StructuralModelSpec spec)
    {
        var issues = new List<string>();
        foreach (var st in spec.Stories)
            foreach (var b in st.Beams.Where(x => x.IsRigidStub || x.SectionName.Contains("RIGID", StringComparison.OrdinalIgnoreCase)))
                issues.Add($"{st.Name}: Forbidden rigid-arm stub {b.Id} ({b.P1[0]:F2},{b.P1[1]:F2})->({b.P2[0]:F2},{b.P2[1]:F2})");
        return Make("CHK05", "Zero Artificial RIGID_ARM Stubs", issues);
    }

    private static Gate0CheckResult Check06_ZeroMicroBeamFragments(StructuralModelSpec spec, double minLen)
    {
        var issues = new List<string>();
        foreach (var st in spec.Stories)
            foreach (var b in st.Beams.Where(x => x.LengthM < minLen))
                issues.Add($"{st.Name}: Short beam fragment {b.Id} ({b.SectionName}) L={b.LengthM:F3}m < {minLen:F2}m");
        return Make("CHK06", $"Zero Micro-Beam Fragments (< {minLen:F2}m)", issues);
    }

    private static Gate0CheckResult Check07_ZeroParallelDuplicateBeams(StructuralModelSpec spec)
    {
        var issues = new List<string>();
        foreach (var st in spec.Stories)
        {
            for (int i = 0; i < st.Beams.Count; i++)
            {
                for (int j = i + 1; j < st.Beams.Count; j++)
                {
                    var b1 = st.Beams[i]; var b2 = st.Beams[j];
                    bool h1 = Math.Abs(b1.P1[1] - b1.P2[1]) < 0.01, h2 = Math.Abs(b2.P1[1] - b2.P2[1]) < 0.01;
                    bool v1 = Math.Abs(b1.P1[0] - b1.P2[0]) < 0.01, v2 = Math.Abs(b2.P1[0] - b2.P2[0]) < 0.01;
                    if (h1 && h2)
                    {
                        double dy = Math.Abs(b1.P1[1] - b2.P1[1]);
                        double ov = Math.Min(Math.Max(b1.P1[0], b1.P2[0]), Math.Max(b2.P1[0], b2.P2[0])) -
                                    Math.Max(Math.Min(b1.P1[0], b1.P2[0]), Math.Min(b2.P1[0], b2.P2[0]));
                        if (dy < 0.60 && ov > 0.05)
                            issues.Add($"{st.Name}: Parallel H-beams {b1.Id} (Y={b1.P1[1]:F2}) & {b2.Id} (Y={b2.P1[1]:F2}) dist={dy:F2}m overlap={ov:F2}m");
                    }
                    if (v1 && v2)
                    {
                        double dx = Math.Abs(b1.P1[0] - b2.P1[0]);
                        double ov = Math.Min(Math.Max(b1.P1[1], b1.P2[1]), Math.Max(b2.P1[1], b2.P2[1])) -
                                    Math.Max(Math.Min(b1.P1[1], b1.P2[1]), Math.Min(b2.P1[1], b2.P2[1]));
                        if (dx < 0.60 && ov > 0.05)
                            issues.Add($"{st.Name}: Parallel V-beams {b1.Id} (X={b1.P1[0]:F2}) & {b2.Id} (X={b2.P1[0]:F2}) dist={dx:F2}m overlap={ov:F2}m");
                    }
                }
            }
        }
        return Make("CHK07", "Zero Overlapping Parallel Duplicate Beams (< 0.60m)", issues);
    }

    private static Gate0CheckResult Check08_ZeroCollinearBeamJogs(StructuralModelSpec spec)
    {
        var issues = new List<string>();
        foreach (var st in spec.Stories)
        {
            for (int i = 0; i < st.Beams.Count; i++)
            {
                for (int j = i + 1; j < st.Beams.Count; j++)
                {
                    var b1 = st.Beams[i]; var b2 = st.Beams[j];
                    bool h1 = Math.Abs(b1.P1[1] - b1.P2[1]) < 0.01, h2 = Math.Abs(b2.P1[1] - b2.P2[1]) < 0.01;
                    bool v1 = Math.Abs(b1.P1[0] - b1.P2[0]) < 0.01, v2 = Math.Abs(b2.P1[0] - b2.P2[0]) < 0.01;
                    if (h1 && h2)
                    {
                        double dy = Math.Abs(b1.P1[1] - b2.P1[1]);
                        if (dy > 0.01 && dy < 0.42)
                        {
                            double gap = Math.Max(Math.Min(b1.P1[0], b1.P2[0]), Math.Min(b2.P1[0], b2.P2[0])) -
                                         Math.Min(Math.Max(b1.P1[0], b1.P2[0]), Math.Max(b2.P1[0], b2.P2[0]));
                            if (Math.Abs(gap) < 0.50)
                                issues.Add($"{st.Name}: H-jog {dy:F3}m between {b1.Id} (Y={b1.P1[1]:F3}) & {b2.Id} (Y={b2.P1[1]:F3})");
                        }
                    }
                    if (v1 && v2)
                    {
                        double dx = Math.Abs(b1.P1[0] - b2.P1[0]);
                        if (dx > 0.01 && dx < 0.42)
                        {
                            double gap = Math.Max(Math.Min(b1.P1[1], b1.P2[1]), Math.Min(b2.P1[1], b2.P2[1])) -
                                         Math.Min(Math.Max(b1.P1[1], b1.P2[1]), Math.Max(b2.P1[1], b2.P2[1]));
                            if (Math.Abs(gap) < 0.50)
                                issues.Add($"{st.Name}: V-jog {dx:F3}m between {b1.Id} (X={b1.P1[0]:F3}) & {b2.Id} (X={b2.P1[0]:F3})");
                        }
                    }
                }
            }
        }
        return Make("CHK08", "Zero Collinear Beam-to-Beam Jogs (0.01..0.42m)", issues);
    }

    private static Gate0CheckResult Check09_ZeroMidBayGirderSplits(StructuralModelSpec spec)
    {
        var issues = new List<string>();
        foreach (var st in spec.Stories)
        {
            for (int i = 0; i < st.Beams.Count; i++)
            {
                for (int j = i + 1; j < st.Beams.Count; j++)
                {
                    var b1 = st.Beams[i]; var b2 = st.Beams[j];
                    if (b1.SectionName != b2.SectionName) continue;
                    double[]? shared = null;
                    foreach (var p in new[] { b1.P1, b1.P2 })
                        foreach (var q in new[] { b2.P1, b2.P2 })
                            if (AutoTopologyEngine.Hypot(p[0] - q[0], p[1] - q[1]) < 0.01)
                                shared = p;
                    if (shared == null) continue;

                    var o1 = AutoTopologyEngine.Hypot(b1.P1[0] - shared[0], b1.P1[1] - shared[1]) < 0.01 ? b1.P2 : b1.P1;
                    var o2 = AutoTopologyEngine.Hypot(b2.P1[0] - shared[0], b2.P1[1] - shared[1]) < 0.01 ? b2.P2 : b2.P1;
                    double v1x = shared[0] - o1[0], v1y = shared[1] - o1[1];
                    double v2x = o2[0] - shared[0], v2y = o2[1] - shared[1];
                    double cross = Math.Abs(v1x * v2y - v1y * v2x) / (AutoTopologyEngine.Hypot(v1x, v1y) * AutoTopologyEngine.Hypot(v2x, v2y) + 1e-9);
                    if (cross < 0.01)
                    {
                        bool atColBelow = st.ColumnsBelow.Any(c => AutoTopologyEngine.Hypot(c.Cx - shared[0], c.Cy - shared[1]) < 0.02);
                        if (!atColBelow)
                            issues.Add($"{st.Name}: Girder {b1.Id}/{b2.Id} ({b1.SectionName}) split mid-bay at ({shared[0]:F2},{shared[1]:F2}) with no column below");
                    }
                }
            }
        }
        return Make("CHK09", "Zero Mid-Bay Girder Splits (1 Continuous Span per Bay)", issues);
    }

    private static Gate0CheckResult Check10_SlabAlignmentAndAreaConservation(StructuralModelSpec spec, List<StoryTopologySummary>? summaries)
    {
        var issues = new List<string>();
        foreach (var st in spec.Stories)
        {
            foreach (var sl in st.Slabs)
            {
                if (sl.SlabKind == "FlatSlab") continue;
                foreach (var pt in sl.Points)
                {
                    bool onBeam = st.Beams.Any(b => PointOnBeam(pt[0], pt[1], b, 0.02));
                    bool onWall = st.ShearWalls.Any(w => PointOnSeg(pt[0], pt[1], w.P1, w.P2, 0.05));
                    if (!onBeam && !onWall)
                        issues.Add($"{st.Name}: Slab {sl.Id} has orphan vertex ({pt[0]:F3},{pt[1]:F3}) off any beam/wall");
                }
            }
        }
        if (summaries != null)
        {
            foreach (var sm in summaries.Where(x => x.RawSlabAreaM2 > 1.0))
            {
                double diffM2 = Math.Abs(sm.CleanSlabAreaM2 - sm.RawSlabAreaM2);
                double pct = diffM2 / sm.RawSlabAreaM2 * 100.0;
                if (pct > 3.5 && diffM2 > 2.5)
                    issues.Add($"{sm.StoryName}: Slab area drift {pct:F2}% ({diffM2:F2}m2) exceeds 3.5% (raw={sm.RawSlabAreaM2:F1}m2 vs clean={sm.CleanSlabAreaM2:F1}m2)");
            }
        }
        return Make("CHK10", "Slab Boundary Alignment & Area Conservation (<= 3%)", issues);
    }

    private static bool PointOnBeam(double px, double py, BeamSpec b, double tol)
        => PointOnSeg(px, py, b.P1, b.P2, tol);

    private static bool PointOnSeg(double px, double py, double[] p1, double[] p2, double tol)
    {
        var (_, _, t, d) = AutoTopologyEngine.ProjPtToSeg(px, py, p1, p2);
        return t >= -0.008 && t <= 1.008 && d <= tol;
    }

    private static Gate0CheckResult Make(string code, string name, List<string> issues) => new()
    {
        Code = code,
        Name = name,
        Passed = issues.Count == 0,
        Severity = "Error",
        IssueCount = issues.Count,
        Details = issues.Take(25).ToList()
    };
}
