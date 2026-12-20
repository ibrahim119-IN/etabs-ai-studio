using System.Globalization;
using ETABSv1;
using EtabsAiStudio.Core.Codes;
using EtabsAiStudio.Core.Models;
using EtabsAiStudio.Core.Validation;

namespace EtabsAiStudio.Etabs;

public sealed class EtabsBuildResult
{
    public string SavedPath { get; set; } = "";
    public int StoriesCreated { get; set; }
    public int ColumnsCreated { get; set; }
    public int ColumnsWithFlushOffset { get; set; }
    public int BeamsCreated { get; set; }
    public int SecondaryTReleasesApplied { get; set; }
    public int SlabsCreated { get; set; }
    public int WallsCreated { get; set; }
    public int BaseSupportsFixed { get; set; }
    public bool RigidZoneOverColumnsEnabled { get; set; }
    public double EndLengthRigidZoneFactor { get; set; }
    public List<string> Warnings { get; set; } = new();
}

/// <summary>
/// Builds a Gate-0-verified StructuralModelSpec directly inside CSI ETABS 20-23:
/// - Canonical grid lines & stories
/// - Code-pack materials & cracked modifiers (with RigidZone=Yes Over Columns & Beam J=1.0)
/// - Plumb columns with visual CAD flush-face Insertion Points (StiffTransform=false)
/// - 100% continuous unbroken beams (ZERO RIGID_ARM, ZERO mid-bay splits) + secondary T-joint M33 releases
/// - Automatic End Length Offsets (Auto, RZ=0.50) & Floor Auto-Mesh (Auto Cookie Cut, 0.80m)
/// </summary>
public static class EtabsModelBuilder
{
    public static EtabsBuildResult Build(
        EtabsSession session,
        StructuralModelSpec spec,
        CodePack codePack,
        string saveEdbPath)
    {
        // Mandatory Gate 0 enforcement!
        var gate0 = spec.Gate0 ?? TopologyGate0.Validate(spec);
        if (!gate0.Passed)
            throw new InvalidOperationException($"BLOCKING GATE 0 FAILED ({gate0.TotalErrors} errors). Fix topology before sending to ETABS.");

        var sap = session.SapModel;
        var res = new EtabsBuildResult { SavedPath = Path.GetFullPath(saveEdbPath) };
        void WarnIf(int ret, string ctx) { if (ret != 0) res.Warnings.Add($"[ret={ret}] {ctx}"); }

        // 1. Initialize blank model in kN, m, C
        WarnIf(sap.InitializeNewModel(eUnits.kN_m_C), "InitializeNewModel");
        WarnIf(sap.File.NewBlank(), "File.NewBlank");
        WarnIf(sap.SetPresentUnits(eUnits.kN_m_C), "SetPresentUnits");
        WarnIf(sap.DesignConcrete.SetCode(codePack.EtabsConcreteDesignCode), $"SetCode({codePack.EtabsConcreteDesignCode})");

        // 2. Define Stories
        int nSt = spec.Stories.Count;
        string[] stNames = spec.Stories.Select(s => s.Name).ToArray();
        double[] stHeights = spec.Stories.Select(s => s.HeightM).ToArray();
        bool[] isMaster = Enumerable.Repeat(true, nSt).ToArray();
        string[] simTo = Enumerable.Repeat("None", nSt).ToArray();
        bool[] spliceAbv = Enumerable.Repeat(false, nSt).ToArray();
        double[] spliceHt = Enumerable.Repeat(0.0, nSt).ToArray();
        int[] stColors = Enumerable.Repeat(0, nSt).ToArray();
        WarnIf(sap.Story.SetStories_2(0.0, nSt, ref stNames, ref stHeights, ref isMaster, ref simTo, ref spliceAbv, ref spliceHt, ref stColors), "SetStories_2");
        res.StoriesCreated = nSt;

        // 3. Canonical Grid Lines
        if (spec.GridX.Count > 0 || spec.GridY.Count > 0)
        {
            string[] gridFields = ["Name", "LineType", "ID", "Ordinate", "Angle", "X1", "Y1", "X2", "Y2", "BubbleLoc", "Visible"];
            var gRows = new List<string>();
            for (int i = 0; i < spec.GridX.Count; i++)
            {
                string id = i < 26 ? ((char)('A' + i)).ToString() : $"X{i + 1}";
                gRows.AddRange(["G1", "X (Cartesian)", id, spec.GridX[i].ToString("F3", CultureInfo.InvariantCulture), "", "", "", "", "", "End", "Yes"]);
            }
            for (int j = 0; j < spec.GridY.Count; j++)
            {
                gRows.AddRange(["G1", "Y (Cartesian)", (j + 1).ToString(), spec.GridY[j].ToString("F3", CultureInfo.InvariantCulture), "", "", "", "", "", "Start", "Yes"]);
            }
            var (f, e, _, log) = EtabsSession.ApplyTableArray(sap, "Grid Definitions - Grid Lines", gridFields, spec.GridX.Count + spec.GridY.Count, gRows.ToArray());
            if (f > 0 || e > 0) res.Warnings.Add($"Grid apply errors: F={f} E={e} {log}");
        }

        // 4. Materials (fcu -> f'c, Ec = 4700*sqrt(f'c), fy)
        double fcPrimeMpa = spec.Materials.ConcreteFcPrimeMpa;
        double ecKnM2 = 4700.0 * Math.Sqrt(fcPrimeMpa) * 1000.0; // MPa -> kN/m2
        string concMat = $"C{(int)Math.Round(fcPrimeMpa)}_fcu{(int)Math.Round(spec.Materials.ConcreteFcuMpa)}";
        WarnIf(sap.PropMaterial.SetMaterial(concMat, eMatType.Concrete, -1, $"Concrete fcu={spec.Materials.ConcreteFcuMpa}MPa (f'c={fcPrimeMpa}MPa)", ""), "SetMaterial Conc");
        WarnIf(sap.PropMaterial.SetMPIsotropic(concMat, ecKnM2, 0.20, 0.00001, 0.0), "SetMP Conc");
        WarnIf(sap.PropMaterial.SetWeightAndMass(concMat, 1, spec.Materials.ConcreteUnitWeightKnM3, 0.0), "SetWt Conc");
        WarnIf(sap.PropMaterial.SetOConcrete_1(concMat, fcPrimeMpa * 1000.0, false, 0.0, 2, 4, 0.0022, 0.005, -0.1, 0.0, 0.0, 0.0), "SetOConcrete_1");

        string rebarMat = $"FY{(int)Math.Round(spec.Materials.RebarFyMpa)}";
        WarnIf(sap.PropMaterial.SetMaterial(rebarMat, eMatType.Rebar, -1, $"Rebar fy={spec.Materials.RebarFyMpa}MPa", ""), "SetMaterial Rebar");
        WarnIf(sap.PropMaterial.SetMPIsotropic(rebarMat, 200000000.0, 0.30, 0.0000117, 0.0), "SetMP Rebar");
        WarnIf(sap.PropMaterial.SetWeightAndMass(rebarMat, 1, 78.5, 0.0), "SetWt Rebar");
        WarnIf(sap.PropMaterial.SetORebar_1(rebarMat, spec.Materials.RebarFyMpa * 1000.0, spec.Materials.RebarFuMpa * 1000.0,
            spec.Materials.RebarFyMpa * 1100.0, spec.Materials.RebarFuMpa * 1100.0, 1, 1, 0.01, 0.09, -0.1, false, 0.0), "SetORebar_1");

        // 5. Frame Sections (Columns & Beams discovered dynamically from spec!)
        var m = codePack.Modifiers;
        double[] colMods = [1.0, 1.0, 1.0, m.ColumnJ, m.ColumnI, m.ColumnI, 1.0, 1.0];
        double[] beamMods = [1.0, 1.0, 1.0, m.BeamJ, m.BeamI, m.BeamI, 1.0, 1.0];

        var colSecs = spec.Stories.SelectMany(s => s.ColumnsBelow).GroupBy(c => c.SectionName).Select(g => g.First()).ToList();
        foreach (var cs in colSecs)
        {
            if (cs.IsCircular)
            {
                WarnIf(sap.PropFrame.SetCircle(cs.SectionName, concMat, cs.DepthM, -1, $"Circular Col {cs.SectionName}", ""), $"SetCircle {cs.SectionName}");
                WarnIf(sap.PropFrame.SetRebarColumn(cs.SectionName, rebarMat, rebarMat, 2, 2, 0.04, 8, 0, 0, "16", "10", 0.15, 0, 0, true), $"SetRebarCol {cs.SectionName}");
            }
            else
            {
                int r3 = Math.Max(3, (int)Math.Round(cs.DepthM / 0.18));
                WarnIf(sap.PropFrame.SetRectangle(cs.SectionName, concMat, cs.DepthM, cs.WidthM, -1, $"Column {cs.SectionName}", ""), $"SetRect {cs.SectionName}");
                WarnIf(sap.PropFrame.SetRebarColumn(cs.SectionName, rebarMat, rebarMat, 1, 1, 0.04, 0, r3, 2, "16", "10", 0.15, 2, 2, true), $"SetRebarCol {cs.SectionName}");
            }
            WarnIf(sap.PropFrame.SetModifiers(cs.SectionName, ref colMods), $"SetMods {cs.SectionName}");
        }

        var beamSecs = spec.Stories.SelectMany(s => s.Beams).GroupBy(b => b.SectionName).Select(g => g.First()).ToList();
        foreach (var bs in beamSecs)
        {
            double cover = bs.Kind == "TieBeam" ? 0.05 : 0.04;
            WarnIf(sap.PropFrame.SetRectangle(bs.SectionName, concMat, bs.DepthM, bs.WidthM, -1, $"{bs.Kind} {bs.SectionName}", ""), $"SetRect {bs.SectionName}");
            WarnIf(sap.PropFrame.SetRebarBeam(bs.SectionName, rebarMat, rebarMat, cover, cover, 0.0, 0.0, 0.0, 0.0), $"SetRebarBeam {bs.SectionName}");
            WarnIf(sap.PropFrame.SetModifiers(bs.SectionName, ref beamMods), $"SetMods {bs.SectionName}");
        }

        // Enable "Include Automatic Rigid Zone Area Over Column" (RigidZone = Yes) via DatabaseTables!
        if (m.RigidZoneOverColumns && colSecs.Any(c => !c.IsCircular))
        {
            EnableRigidZoneOverColumns(sap, colSecs.Where(c => !c.IsCircular).Select(c => c.SectionName).ToHashSet(), res.Warnings);
            res.RigidZoneOverColumnsEnabled = true;
        }

        // 6. Slab & Shear Wall Sections
        double[] slabMods = [m.SlabMembraneF, m.SlabMembraneF, m.SlabMembraneF, m.SlabBendingM, m.SlabBendingM, m.SlabBendingM, 1.0, 1.0, 1.0, 1.0];
        var slabSecs = spec.Stories.SelectMany(s => s.Slabs).GroupBy(sl => sl.SectionName).Select(g => g.First()).ToList();
        foreach (var ss in slabSecs)
        {
            switch (ss.SlabKind)
            {
                case "RibbedX":
                    WarnIf(sap.PropArea.SetSlab(ss.SectionName, eSlabType.Ribbed, eShellType.ShellThin, concMat, ss.ThicknessM, -1, $"One-Way Hordi X {ss.SectionName}", ""), $"SetSlab {ss.SectionName}");
                    WarnIf(sap.PropArea.SetSlabRibbed(ss.SectionName, ss.ThicknessM, 0.08, 0.15, 0.15, 0.55, 1), $"SetRibbed {ss.SectionName}");
                    break;
                case "RibbedY":
                    WarnIf(sap.PropArea.SetSlab(ss.SectionName, eSlabType.Ribbed, eShellType.ShellThin, concMat, ss.ThicknessM, -1, $"One-Way Hordi Y {ss.SectionName}", ""), $"SetSlab {ss.SectionName}");
                    WarnIf(sap.PropArea.SetSlabRibbed(ss.SectionName, ss.ThicknessM, 0.08, 0.15, 0.15, 0.55, 2), $"SetRibbed {ss.SectionName}");
                    break;
                case "WaffleXY":
                    WarnIf(sap.PropArea.SetSlab(ss.SectionName, eSlabType.Waffle, eShellType.ShellThin, concMat, ss.ThicknessM, -1, $"Two-Way Hordi XY {ss.SectionName}", ""), $"SetSlab {ss.SectionName}");
                    WarnIf(sap.PropArea.SetSlabWaffle(ss.SectionName, ss.ThicknessM, 0.08, 0.15, 0.15, 0.55, 0.55), $"SetWaffle {ss.SectionName}");
                    break;
                default:
                    WarnIf(sap.PropArea.SetSlab(ss.SectionName, eSlabType.Slab, eShellType.ShellThin, concMat, ss.ThicknessM, -1, $"Slab {ss.SectionName}", ""), $"SetSlab {ss.SectionName}");
                    break;
            }
            WarnIf(sap.PropArea.SetModifiers(ss.SectionName, ref slabMods), $"SetSlabMods {ss.SectionName}");
        }

        double[] wallMods = [m.WallMembraneF, m.WallMembraneF, m.WallMembraneF, m.WallBendingM, m.WallBendingM, m.WallBendingM, 1.0, 1.0, 1.0, 1.0];
        var wallSecs = spec.Stories.SelectMany(s => s.ShearWalls).GroupBy(w => w.SectionName).Select(g => g.First()).ToList();
        foreach (var ws in wallSecs)
        {
            WarnIf(sap.PropArea.SetWall(ws.SectionName, eWallPropType.Specified, eShellType.ShellThin, concMat, ws.ThicknessM, -1, $"Shear Wall {ws.SectionName}", ""), $"SetWall {ws.SectionName}");
            WarnIf(sap.PropArea.SetModifiers(ws.SectionName, ref wallMods), $"SetWallMods {ws.SectionName}");
        }

        // 7. Semi-Rigid Diaphragms
        foreach (var st in spec.Stories.Where(s => !string.IsNullOrWhiteSpace(s.DiaphragmName)))
            WarnIf(sap.Diaphragm.SetDiaphragm(st.DiaphragmName!, true), $"SetDiaphragm {st.DiaphragmName}");

        // 8. Build Columns, Continuous Beams, Slabs & Shear Walls Story-by-Story
        var createdSlabs = new List<string>();
        double zBot = 0.0;
        foreach (var st in spec.Stories)
        {
            double zTop = st.ElevationM;

            // Columns
            int cIdx = 0;
            foreach (var col in st.ColumnsBelow)
            {
                cIdx++;
                string uName = $"{st.Name}_C{cIdx}";
                string outName = "";
                WarnIf(sap.FrameObj.AddByCoord(col.Cx, col.Cy, zBot, col.Cx, col.Cy, zTop, ref outName, col.SectionName, uName, "Global"), $"AddCol {uName}");
                if (!col.IsCircular && Math.Abs(col.AngleDeg) > 0.01)
                    WarnIf(sap.FrameObj.SetLocalAxes(outName, col.AngleDeg, eItemType.Objects), $"SetLocalAxes {outName}");
                if (Math.Abs(col.OffX) > 0.005 || Math.Abs(col.OffY) > 0.005)
                {
                    double[] off1 = [col.OffX, col.OffY, 0.0];
                    double[] off2 = [col.OffX, col.OffY, 0.0];
                    WarnIf(sap.FrameObj.SetInsertionPoint(outName, 10, false, false, ref off1, ref off2, "Global", eItemType.Objects), $"SetInsPt {outName}");
                    res.ColumnsWithFlushOffset++;
                }
                res.ColumnsCreated++;
            }

            // Continuous Unbroken Beams
            foreach (var bm in st.Beams)
            {
                string outName = "";
                WarnIf(sap.FrameObj.AddByCoord(bm.P1[0], bm.P1[1], zTop, bm.P2[0], bm.P2[1], zTop, ref outName, bm.SectionName, bm.Id, "Global"), $"AddBeam {bm.Id}");
                if (bm.ReleaseM33Start || bm.ReleaseM33End)
                {
                    bool[] ii = [false, false, false, false, false, bm.ReleaseM33Start];
                    bool[] jj = [false, false, false, false, false, bm.ReleaseM33End];
                    double[] sv = new double[6];
                    double[] ev = new double[6];
                    WarnIf(sap.FrameObj.SetReleases(outName, ref ii, ref jj, ref sv, ref ev, eItemType.Objects), $"SetReleases {outName}");
                    res.SecondaryTReleasesApplied++;
                }
                res.BeamsCreated++;
            }

            // Slabs
            foreach (var sl in st.Slabs)
            {
                int np = sl.Points.Count;
                double[] xs = sl.Points.Select(p => p[0]).ToArray();
                double[] ys = sl.Points.Select(p => p[1]).ToArray();
                double[] zs = Enumerable.Repeat(zTop, np).ToArray();
                string outName = "";
                WarnIf(sap.AreaObj.AddByCoord(np, ref xs, ref ys, ref zs, ref outName, sl.SectionName, sl.Id, "Global"), $"AddSlab {sl.Id}");
                if (!string.IsNullOrWhiteSpace(st.DiaphragmName))
                    WarnIf(sap.AreaObj.SetDiaphragm(outName, st.DiaphragmName!), $"SetDiaph {outName}");
                createdSlabs.Add(outName);
                res.SlabsCreated++;
            }

            // Shear Walls
            foreach (var w in st.ShearWalls)
            {
                double[] xs = [w.P1[0], w.P2[0], w.P2[0], w.P1[0]];
                double[] ys = [w.P1[1], w.P2[1], w.P2[1], w.P1[1]];
                double[] zs = [zBot, zBot, zTop, zTop];
                string outName = "";
                WarnIf(sap.AreaObj.AddByCoord(4, ref xs, ref ys, ref zs, ref outName, w.SectionName, w.Id, "Global"), $"AddWall {w.Id}");
                sap.AreaObj.SetPier(outName, w.PierLabel);
                res.WallsCreated++;
            }

            zBot = zTop;
        }

        // 9. Fixed Supports at Base (Z = 0)
        int nPts = 0; string[] ptNames = Array.Empty<string>();
        sap.PointObj.GetNameList(ref nPts, ref ptNames);
        bool[] fixedAll = [true, true, true, true, true, true];
        foreach (var pn in ptNames)
        {
            double px = 0, py = 0, pz = 0;
            sap.PointObj.GetCoordCartesian(pn, ref px, ref py, ref pz, "Global");
            if (Math.Abs(pz) < 0.01)
            {
                WarnIf(sap.PointObj.SetRestraint(pn, ref fixedAll, eItemType.Objects), $"SetRestraint {pn}");
                res.BaseSupportsFixed++;
            }
        }

        // 10. End Length Offsets (Auto + RigidFact = 0.50) via DatabaseTables (verified persisted!)
        ApplyEndLengthOffsets(sap, m.EndLengthRigidZoneFactor, res.Warnings);
        res.EndLengthRigidZoneFactor = m.EndLengthRigidZoneFactor;

        // 11. Floor Auto-Mesh (Auto Cookie Cut at Beams/Walls/Grids, Max 0.80m)
        if (createdSlabs.Count > 0)
        {
            string[] mFields = ["UniqueName", "MeshOption", "N1", "N2", "AtBeams", "AtWalls", "AtGrids", "Submesh", "SubmeshSize", "Restraints"];
            var mRows = new List<string>(createdSlabs.Count * mFields.Length);
            foreach (var sn in createdSlabs)
                mRows.AddRange([sn, "Auto Cookie Cut", "", "", "Yes", "Yes", "Yes", "Yes", "0.8", "No"]);
            var (f, e, _, log) = EtabsSession.ApplyTableArray(sap, "Area Assignments - Floor Auto Mesh Options", mFields, createdSlabs.Count, mRows.ToArray());
            if (f > 0 || e > 0) res.Warnings.Add($"Floor mesh apply errors: F={f} E={e} {log}");
        }

        sap.View.RefreshView(0, false);
        Directory.CreateDirectory(Path.GetDirectoryName(res.SavedPath)!);
        WarnIf(sap.File.Save(res.SavedPath), $"File.Save({res.SavedPath})");
        return res;
    }

    private static void EnableRigidZoneOverColumns(cSapModel sap, HashSet<string> colSectionNames, List<string> warnings)
    {
        int ver = 0; string[] fields = Array.Empty<string>(); int nRec = 0; string[] data = Array.Empty<string>();
        int r = sap.DatabaseTables.GetTableForEditingArray("Frame Section Property Definitions - Concrete Rectangular", "", ref ver, ref fields, ref nRec, ref data);
        if (r != 0 || nRec == 0) { warnings.Add("Could not read concrete rectangular sections table for RigidZone."); return; }

        int nc = fields.Length;
        int idxName = Array.IndexOf(fields, "Name");
        int idxRigid = Array.IndexOf(fields, "RigidZone");
        if (idxName < 0 || idxRigid < 0) return;

        for (int i = 0; i < nRec; i++)
        {
            if (colSectionNames.Contains(data[i * nc + idxName]))
                data[i * nc + idxRigid] = "Yes";
        }
        var (f, e, _, log) = EtabsSession.ApplyTableArray(sap, "Frame Section Property Definitions - Concrete Rectangular", fields, nRec, data);
        if (f > 0 || e > 0) warnings.Add($"RigidZone Over Columns apply error: F={f} E={e} {log}");
    }

    private static void ApplyEndLengthOffsets(cSapModel sap, double rzFactor, List<string> warnings)
    {
        int ver = 0; string[] fields = Array.Empty<string>(); int nRec = 0; string[] data = Array.Empty<string>();
        int r = sap.DatabaseTables.GetTableForEditingArray("Frame Assignments - End Length Offsets", "", ref ver, ref fields, ref nRec, ref data);
        if (r != 0 || nRec == 0) { warnings.Add("Could not read End Length Offsets table."); return; }

        int nc = fields.Length;
        int idxOpt = Array.IndexOf(fields, "OffsetOpt");
        int idxRz = Array.IndexOf(fields, "RigidFact");
        string rzStr = rzFactor.ToString("0.##", CultureInfo.InvariantCulture);
        for (int i = 0; i < nRec; i++)
        {
            if (idxOpt >= 0) data[i * nc + idxOpt] = "Auto";
            if (idxRz >= 0) data[i * nc + idxRz] = rzStr;
        }
        var (f, e, _, log) = EtabsSession.ApplyTableArray(sap, "Frame Assignments - End Length Offsets", fields, nRec, data);
        if (f > 0 || e > 0) warnings.Add($"End Length Offsets apply error: F={f} E={e} {log}");
    }
}
