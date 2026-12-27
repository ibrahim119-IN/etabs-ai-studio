using EtabsAiStudio.Core.Models;
using EtabsAiStudio.Core.Rendering;
using EtabsAiStudio.Core.Topology;
using EtabsAiStudio.Core.Validation;
using Xunit;

namespace EtabsAiStudio.Tests;

public sealed class AutoTopologyAndGate0Tests
{
    [Fact]
    public void AutoTopology_UnifiesFlushOffsetBeamsAndPreservesContinuousGirder()
    {
        // Build a synthetic 2-bay DXF with:
        // - Flush 20x80 corner columns (offset 30cm from beam line)
        // - B20x60 drop beam at Y=0.00 and flush HB80x40 at Y=-0.30 (30cm CAD flush offset!)
        // - Secondary vertical beam X=3.00 framing into mid-span of continuous girder Y=0.00 (MUST NOT split girder!)
        string tmp = Path.Combine(Path.GetTempPath(), $"etabs_synth_{Guid.NewGuid():N}.dxf");
        try
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("0\nSECTION\n2\nENTITIES");
            void AddCol(double cx, double cy, double w, double h)
            {
                double x1 = cx - w / 2, x2 = cx + w / 2, y1 = cy - h / 2, y2 = cy + h / 2;
                sb.AppendLine($"0\nLWPOLYLINE\n8\nDXF Col\n90\n4\n70\n1\n10\n{x1}\n20\n{y1}\n10\n{x2}\n20\n{y1}\n10\n{x2}\n20\n{y2}\n10\n{x1}\n20\n{y2}");
            }
            void AddLine(string layer, double x1, double y1, double x2, double y2)
                => sb.AppendLine($"0\nLINE\n8\n{layer}\n10\n{x1}\n20\n{y1}\n11\n{x2}\n21\n{y2}");
            void AddSlab(string layer, double x1, double y1, double x2, double y2)
                => sb.AppendLine($"0\nLWPOLYLINE\n8\n{layer}\n90\n4\n70\n1\n10\n{x1}\n20\n{y1}\n10\n{x2}\n20\n{y1}\n10\n{x2}\n20\n{y2}\n10\n{x1}\n20\n{y2}");

            // 6 columns: X=0, 6, 12; Y=0 (flush 20x80 vertical centered at -0.30) and Y=-5 (flush 20x80 vertical centered at -4.70)
            AddCol(0.0, -0.30, 0.20, 0.80);
            AddCol(6.0, -0.30, 0.20, 0.80);
            AddCol(12.0, -0.30, 0.20, 0.80);
            AddCol(0.0, -4.70, 0.20, 0.80);
            AddCol(6.0, -4.70, 0.20, 0.80);
            AddCol(12.0, -4.70, 0.20, 0.80);

            // Top line: B20x60 [0.1..5.9] at Y=0.00 + HB80x40 [6.1..11.9] at Y=-0.30 (30cm flush offset!)
            AddLine("DXF B 20x60", 0.1, 0.0, 5.9, 0.0);
            AddLine("DXF HB 80x40", 6.1, -0.30, 11.9, -0.30);
            // Bottom line: B20x60 at Y=-5.00
            AddLine("DXF B 20x60", 0.1, -5.0, 5.9, -5.0);
            AddLine("DXF B 20x60", 6.1, -5.0, 11.9, -5.0);
            // Vertical columns lines X=0, 6, 12
            AddLine("DXF B 20x60", 0.0, -4.3, 0.0, -0.7);
            AddLine("DXF B 20x60", 6.0, -4.3, 6.0, -0.7);
            AddLine("DXF B 20x60", 12.0, -4.3, 12.0, -0.7);
            // Secondary vertical beam at X=3.0 (mid-span!)
            AddLine("DXF B 20x60", 3.0, -4.9, 3.0, -0.1);

            // Slabs
            AddSlab("DXF XY-DIR", 0.0, -5.0, 3.0, 0.0);
            AddSlab("DXF XY-DIR", 3.0, -5.0, 6.0, 0.0);
            AddSlab("DXF Y-DIR", 6.0, -5.0, 12.0, -0.30);
            sb.AppendLine("0\nENDSEC\n0\nEOF");
            File.WriteAllText(tmp, sb.ToString());

            var (spec, summaries) = AutoTopologyEngine.BuildFromDxfs([
                new StoryDxfInput { StoryName = "GROUND_ROOF", HeightM = 4.0, DxfPath = tmp, IsRoof = true }
            ]);
            var gate0 = TopologyGate0.Validate(spec, summaries);

            Assert.True(gate0.Passed, string.Join("; ", gate0.Checks.Where(c => !c.Passed).SelectMany(c => c.Details)));
            var st = spec.Stories[0];
            // Supporting girder Y=0.00 (X=0..6) MUST NOT be split at X=3.00 -> length must be 6.00m!
            Assert.Contains(st.Beams, b => Math.Abs(b.P1[1]) < 0.01 && Math.Abs(b.P2[1]) < 0.01 && Math.Abs(b.LengthM - 6.0) < 0.01);
            // HB80x40 at Y=-0.30 MUST be unified cleanly onto Y=0.00!
            Assert.Contains(st.Beams, b => b.SectionName == "HB80x40" && Math.Abs(b.P1[1]) < 0.01 && Math.Abs(b.P2[1]) < 0.01);
            // Secondary beam X=3.00 MUST get automatic M33 pin releases at BOTH girder-supported ends!
            var secBeam = st.Beams.Single(b => Math.Abs(b.P1[0] - 3.0) < 0.01 && Math.Abs(b.P2[0] - 3.0) < 0.01);
            Assert.True(secBeam.ReleaseM33Start && secBeam.ReleaseM33End);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }

    [Fact]
    public void Gate0_BlocksForbiddenStubsJogsAndMidBaySplits()
    {
        var badSpec = new StructuralModelSpec
        {
            Stories =
            [
                new StorySpec
                {
                    Name = "STORY1", HeightM = 3.5, ElevationM = 3.5,
                    ColumnsBelow = [new ColumnSpec { MasterId = "M1", Cx = 0, Cy = 0 }, new ColumnSpec { MasterId = "M2", Cx = 6, Cy = 0 }],
                    LevelColumns = [new ColumnSpec { MasterId = "M1", Cx = 0, Cy = 0 }, new ColumnSpec { MasterId = "M2", Cx = 6, Cy = 0 }],
                    Beams =
                    [
                        // Mid-bay split with no column below at X=3!
                        new BeamSpec { Id = "B1", P1 = [0, 0], P2 = [3, 0], SectionName = "B20x60" },
                        new BeamSpec { Id = "B2", P1 = [3, 0], P2 = [6, 0], SectionName = "B20x60" },
                        // Artificial RIGID_ARM short stub!
                        new BeamSpec { Id = "B3", P1 = [0, 0], P2 = [0, 0.30], SectionName = "RIGID_ARM", IsRigidStub = true }
                    ]
                }
            ]
        };

        var gate0 = TopologyGate0.Validate(badSpec);
        Assert.False(gate0.Passed);
        Assert.False(gate0.Checks.Single(c => c.Code == "CHK05").Passed); // RIGID_ARM caught
        Assert.False(gate0.Checks.Single(c => c.Code == "CHK06").Passed); // Short <0.8m caught
        Assert.False(gate0.Checks.Single(c => c.Code == "CHK09").Passed); // Mid-bay split caught
    }

    [Fact]
    public void RealWorldVillaDxfs_AlgorithmicEnginePassesAll10Gate0Invariants()
    {
        string? dxfDir = Environment.GetEnvironmentVariable("ETABS_AI_TEST_DXF_DIR");
        if (string.IsNullOrWhiteSpace(dxfDir))
            return; // Skip gracefully on CI machines without ETABS_AI_TEST_DXF_DIR set
        string d0 = Path.Combine(dxfDir, "ground.dxf");
        string d1 = Path.Combine(dxfDir, "ground floor.dxf");
        string d2 = Path.Combine(dxfDir, "first.dxf");
        string d3 = Path.Combine(dxfDir, "roof.dxf");
        if (!File.Exists(d0) || !File.Exists(d1) || !File.Exists(d2) || !File.Exists(d3))
            return;

        var (spec, summaries) = AutoTopologyEngine.BuildFromDxfs(
        [
            new StoryDxfInput { StoryName = "TIE_BEAMS", HeightM = 1.50, DxfPath = d0, IsTieBeamLevel = true },
            new StoryDxfInput { StoryName = "GROUND_ROOF", HeightM = 4.00, DxfPath = d1 },
            new StoryDxfInput { StoryName = "FIRST_ROOF", HeightM = 3.70, DxfPath = d2 },
            new StoryDxfInput { StoryName = "UPPER_ROOF", HeightM = 3.40, DxfPath = d3, IsRoof = true }
        ],
        new TopologyOptions { ProjectName = "Villa_SBC301", CodePackId = "sbc-301-304", City = "Jeddah", ConcreteFcuMpa = 35.0 });

        var gate0 = TopologyGate0.Validate(spec, summaries, minBeamLengthM: 0.80);
        string diag = string.Join("\n", gate0.Checks.Where(c => !c.Passed).Select(c => $"{c.Code} ({c.Name}): {string.Join(" | ", c.Details)}"));
        Assert.True(gate0.Passed, $"Gate 0 failed on real Villa DXFs:\n{diag}");

        // Verify exact column counts (45 + 45 + 25 + 22 = 137) and planted columns (4 on GF + 2 on 1F)
        Assert.Equal(45, spec.Stories[0].ColumnsBelow.Count);
        Assert.Equal(45, spec.Stories[1].ColumnsBelow.Count);
        Assert.Equal(49, spec.Stories[1].LevelColumns.Count);
        Assert.Equal(25, spec.Stories[2].ColumnsBelow.Count);
        Assert.Equal(27, spec.Stories[2].LevelColumns.Count);
        Assert.Equal(22, spec.Stories[3].ColumnsBelow.Count);

        // Verify zero RIGID_ARM and zero short beams < 1.30m
        Assert.All(spec.Stories.SelectMany(s => s.Beams), b => Assert.True(b.LengthM >= 1.30, $"{b.Id} L={b.LengthM:F2}m"));

        // Verify SkiaSharp PNG rendering works cleanly
        string outDir = Path.Combine(Path.GetTempPath(), $"etabs_ai_renders_{Guid.NewGuid():N}");
        try
        {
            var imgs = PlanVisualizer.RenderAllStories(spec, outDir, 1200);
            Assert.Equal(4, imgs.Count);
            Assert.All(imgs, p => Assert.True(new FileInfo(p).Length > 10_000));
        }
        finally
        {
            if (Directory.Exists(outDir)) Directory.Delete(outDir, true);
        }
    }
}
