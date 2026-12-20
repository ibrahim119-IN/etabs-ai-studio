using EtabsAiStudio.Core.Dxf;
using Xunit;

namespace EtabsAiStudio.Tests;

public sealed class DxfAndClassifierTests
{
    [Fact]
    public void LayerClassifier_DetectsCommonStructuralConventions()
    {
        var drop = LayerClassifier.ClassifyLayer("DXF B 20x60");
        Assert.Equal(StructuralLayerRole.DropBeam, drop.Role);
        Assert.Equal("B20x60", drop.SectionName);
        Assert.Equal(0.20, drop.WidthM, 3);
        Assert.Equal(0.60, drop.DepthOrThicknessM, 3);

        var tie = LayerClassifier.ClassifyLayer("DXF B 20x60", isTieBeamLevel: true);
        Assert.Equal(StructuralLayerRole.TieBeam, tie.Role);
        Assert.Equal("TB20x60", tie.SectionName);

        var hb80 = LayerClassifier.ClassifyLayer("DXF HB 80x40");
        Assert.Equal(StructuralLayerRole.HiddenBeam, hb80.Role);
        Assert.Equal("HB80x40", hb80.SectionName);
        Assert.Equal(0.80, hb80.WidthM, 3);
        Assert.Equal(0.40, hb80.DepthOrThicknessM, 3);

        var hb40 = LayerClassifier.ClassifyLayer("DXF HB 40x40");
        Assert.Equal(StructuralLayerRole.HiddenBeam, hb40.Role);
        Assert.Equal("HB40x40", hb40.SectionName);

        Assert.Equal(StructuralLayerRole.Column, LayerClassifier.ClassifyLayer("DXF Col").Role);
        Assert.Equal(StructuralLayerRole.HordiX, LayerClassifier.ClassifyLayer("DXF X-DIR").Role);
        Assert.Equal(StructuralLayerRole.HordiY, LayerClassifier.ClassifyLayer("DXF Y-DIR").Role);
        Assert.Equal(StructuralLayerRole.HordiXY, LayerClassifier.ClassifyLayer("DXF XY-DIR").Role);
        Assert.Equal(StructuralLayerRole.SolidSlab, LayerClassifier.ClassifyLayer("DXF Solid 15").Role);
        Assert.Equal(StructuralLayerRole.ShearWall, LayerClassifier.ClassifyLayer("S-WALL-25").Role);
        Assert.Equal(StructuralLayerRole.Opening, LayerClassifier.ClassifyLayer("DXF Opening").Role);
    }

    [Fact]
    public void DxfParser_ParsesLinesPolylinesAndAutoScalesMillimeters()
    {
        string tmp = Path.Combine(Path.GetTempPath(), $"etabs_test_mm_{Guid.NewGuid():N}.dxf");
        try
        {
            File.WriteAllText(tmp, """
0
SECTION
2
HEADER
9
$INSUNITS
70
4
0
ENDSEC
0
SECTION
2
ENTITIES
0
LINE
8
DXF B 20x60
10
0
20
0
11
6000
21
0
0
LWPOLYLINE
8
DXF Col
90
4
70
1
10
-100
20
-400
10
100
20
-400
10
100
20
400
10
-100
20
400
0
ENDSEC
0
EOF
""");
            var doc = DxfParser.Parse(tmp);
            Assert.Equal("millimeters", doc.DetectedUnitName);
            Assert.Equal(0.001, doc.UnitScaleToMeters, 6);
            Assert.Single(doc.Lines);
            Assert.Equal(6.0, doc.Lines[0].X2, 3);
            Assert.Single(doc.Polylines);
            Assert.Equal(0.1, doc.Polylines[0].Points[1].X, 3);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }
}
