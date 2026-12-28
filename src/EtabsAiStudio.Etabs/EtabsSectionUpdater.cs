using ETABSv1;
using EtabsAiStudio.Core.Codes;
using EtabsAiStudio.Core.Replay;

namespace EtabsAiStudio.Etabs;

public sealed class SectionUpgradeRequest
{
    /// <summary>Specific ETABS frame UniqueNames to reassign (takes precedence if non-empty).</summary>
    public List<string> FrameNames { get; set; } = new();
    /// <summary>Optional bulk match: reassign all frames currently using this section name.</summary>
    public string? OldSectionName { get; set; }
    /// <summary>Optional story filter when matching by OldSectionName (e.g. "TIE_BEAMS" or "GROUND_ROOF").</summary>
    public string? StoryFilter { get; set; }
    /// <summary>Target concrete section name (created automatically if it does not exist yet).</summary>
    public string NewSectionName { get; set; } = "";
    /// <summary>Section width b (m). Ignored for circular sections.</summary>
    public double WidthM { get; set; }
    /// <summary>Section depth h or circular diameter D (m).</summary>
    public double DepthM { get; set; }
    public bool IsCircular { get; set; }
    /// <summary>True for columns (applies RigidZone=Yes + Column modifiers), false for beams (applies Beam modifiers with J=1.0).</summary>
    public bool IsColumn { get; set; } = true;
    /// <summary>Optional concrete material name; auto-detected from existing model if omitted.</summary>
    public string? ConcreteMaterial { get; set; }
}

public sealed class UpdatedFrameEntry
{
    public string FrameName { get; set; } = "";
    public string Story { get; set; } = "";
    public string OldSection { get; set; } = "";
    public string NewSection { get; set; } = "";
}

public sealed class SectionUpgradeResult
{
    public string SavedPath { get; set; } = "";
    public string? BackupPath { get; set; }
    public int SectionsCreated { get; set; }
    public int FramesUpdated { get; set; }
    public bool RigidZoneOverColumnsEnabled { get; set; }
    public List<UpdatedFrameEntry> UpdatedFrames { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
}

/// <summary>
/// Engineer-approved Concrete Column & Beam Section Upgrade Engine (MCP Tool #10: etabs_update_sections).
/// Unlocks the model safely, defines upgraded sections with full code-pack stiffness modifiers
/// (RigidZone=Yes on rectangular columns, Beam J=1.0 per ACI/SBC), reassigns specified failed frames
/// or bulk section groups, saves cleanly, and emits live 'modified' events to build-events/1.
/// </summary>
public static class EtabsSectionUpdater
{
    public static SectionUpgradeResult UpdateSections(
        EtabsSession session,
        CodePack codePack,
        List<SectionUpgradeRequest> upgrades,
        string? savePath = null,
        EventLogWriter? ev = null)
    {
        if (upgrades == null || upgrades.Count == 0)
            throw new ArgumentException("At least one section upgrade request is required.");

        var sap = session.SapModel;
        sap.SetPresentUnits(eUnits.kN_m_C);
        if (sap.GetModelIsLocked()) sap.SetModelIsLocked(false);

        string activePath = sap.GetModelFilename(true);
        string targetPath = string.IsNullOrWhiteSpace(savePath)
            ? activePath
            : Path.GetFullPath(savePath);

        string? backupPath = null;
        if (!string.IsNullOrWhiteSpace(targetPath) && File.Exists(targetPath))
        {
            string bDir = Path.GetDirectoryName(targetPath)!;
            string bStem = Path.GetFileNameWithoutExtension(targetPath);
            string bExt = Path.GetExtension(targetPath);
            backupPath = Path.Combine(bDir, $"{bStem}.backup_{DateTime.Now:yyyyMMdd_HHmmss}{bExt}");
            File.Copy(targetPath, backupPath, overwrite: true);
        }

        var res = new SectionUpgradeResult { SavedPath = targetPath, BackupPath = backupPath };
        void WarnIf(int ret, string ctx) { if (ret != 0) res.Warnings.Add($"[ret={ret}] {ctx}"); }

        ev?.PhaseStart("Engineer-Approved Section Upgrades", "CODE-ENG", "ALL");

        // Auto-discover existing Concrete & Rebar materials from the active model
        string defaultConc = DiscoverMaterialByType(sap, eMatType.Concrete) ?? "C28_fcu35";
        string defaultRebar = DiscoverMaterialByType(sap, eMatType.Rebar) ?? "FY420";

        int nExistSec = 0; string[] existSecArr = Array.Empty<string>();
        sap.PropFrame.GetNameList(ref nExistSec, ref existSecArr);
        var existingSections = new HashSet<string>(existSecArr ?? [], StringComparer.OrdinalIgnoreCase);

        var m = codePack.Modifiers;
        double[] colMods = [1.0, 1.0, 1.0, m.ColumnJ, m.ColumnI, m.ColumnI, 1.0, 1.0];
        double[] beamMods = [1.0, 1.0, 1.0, m.BeamJ, m.BeamI, m.BeamI, 1.0, 1.0];
        var newRectColSections = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Preload frame metadata (story + current section + coordinates)
        int nF = 0; string[] allFrames = Array.Empty<string>();
        sap.FrameObj.GetNameList(ref nF, ref allFrames);
        var frameStoryMap = BuildFrameStoryMap(sap);

        foreach (var req in upgrades)
        {
            if (string.IsNullOrWhiteSpace(req.NewSectionName))
                throw new ArgumentException("Upgrade request is missing 'newSectionName'.");

            // 1. Define target section if it doesn't exist yet
            if (!existingSections.Contains(req.NewSectionName))
            {
                if (req.DepthM <= 0.05 || (!req.IsCircular && req.WidthM <= 0.05))
                    throw new ArgumentException($"Section '{req.NewSectionName}' does not exist in model; specify valid 'widthM' and 'depthM' in meters.");

                string concMat = string.IsNullOrWhiteSpace(req.ConcreteMaterial) ? defaultConc : req.ConcreteMaterial!;
                if (req.IsColumn)
                {
                    if (req.IsCircular)
                    {
                        WarnIf(sap.PropFrame.SetCircle(req.NewSectionName, concMat, req.DepthM, -1, $"Upgraded Col {req.NewSectionName}", ""), $"SetCircle {req.NewSectionName}");
                        WarnIf(sap.PropFrame.SetRebarColumn(req.NewSectionName, defaultRebar, defaultRebar, 2, 2, 0.04, 8, 0, 0, "16", "10", 0.15, 0, 0, true), $"SetRebarCol {req.NewSectionName}");
                    }
                    else
                    {
                        int r3 = Math.Max(3, (int)Math.Round(req.DepthM / 0.18));
                        WarnIf(sap.PropFrame.SetRectangle(req.NewSectionName, concMat, req.DepthM, req.WidthM, -1, $"Upgraded Col {req.NewSectionName}", ""), $"SetRect {req.NewSectionName}");
                        WarnIf(sap.PropFrame.SetRebarColumn(req.NewSectionName, defaultRebar, defaultRebar, 1, 1, 0.04, 0, r3, 2, "16", "10", 0.15, 2, 2, true), $"SetRebarCol {req.NewSectionName}");
                        newRectColSections.Add(req.NewSectionName);
                    }
                    WarnIf(sap.PropFrame.SetModifiers(req.NewSectionName, ref colMods), $"SetMods {req.NewSectionName}");
                }
                else
                {
                    WarnIf(sap.PropFrame.SetRectangle(req.NewSectionName, concMat, req.DepthM, req.WidthM, -1, $"Upgraded Beam {req.NewSectionName}", ""), $"SetRect {req.NewSectionName}");
                    WarnIf(sap.PropFrame.SetRebarBeam(req.NewSectionName, defaultRebar, defaultRebar, 0.04, 0.04, 0.0, 0.0, 0.0, 0.0), $"SetRebarBeam {req.NewSectionName}");
                    WarnIf(sap.PropFrame.SetModifiers(req.NewSectionName, ref beamMods), $"SetMods {req.NewSectionName}");
                }
                existingSections.Add(req.NewSectionName);
                res.SectionsCreated++;
            }

            // 2. Resolve target frames to reassign
            var targets = new List<string>();
            if (req.FrameNames != null && req.FrameNames.Count > 0)
            {
                targets.AddRange(req.FrameNames.Distinct(StringComparer.OrdinalIgnoreCase));
            }
            else if (!string.IsNullOrWhiteSpace(req.OldSectionName))
            {
                foreach (var fn in allFrames)
                {
                    string curSec = "", sAuto = "";
                    sap.FrameObj.GetSection(fn, ref curSec, ref sAuto);
                    if (!curSec.Equals(req.OldSectionName, StringComparison.OrdinalIgnoreCase)) continue;

                    string story = frameStoryMap.GetValueOrDefault(fn, "");
                    if (!string.IsNullOrWhiteSpace(req.StoryFilter) &&
                        !story.Equals(req.StoryFilter, StringComparison.OrdinalIgnoreCase))
                        continue;

                    targets.Add(fn);
                }
            }

            // 3. Reassign each target frame and emit live Event Log record
            foreach (var fn in targets)
            {
                string oldSec = "", sAuto = "";
                sap.FrameObj.GetSection(fn, ref oldSec, ref sAuto);
                int ret = sap.FrameObj.SetSection(fn, req.NewSectionName);
                if (ret != 0)
                {
                    res.Warnings.Add($"SetSection({fn} -> {req.NewSectionName}) returned {ret}");
                    continue;
                }

                string story = frameStoryMap.GetValueOrDefault(fn, "ALL");
                res.FramesUpdated++;
                res.UpdatedFrames.Add(new UpdatedFrameEntry
                {
                    FrameName = fn,
                    Story = story,
                    OldSection = oldSec,
                    NewSection = req.NewSectionName
                });

                // Geometry for live replay highlight
                object? geom = null;
                string p1 = "", p2 = "";
                if (sap.FrameObj.GetPoints(fn, ref p1, ref p2) == 0)
                {
                    double x1 = 0, y1 = 0, z1 = 0, x2 = 0, y2 = 0, z2 = 0;
                    sap.PointObj.GetCoordCartesian(p1, ref x1, ref y1, ref z1, "Global");
                    sap.PointObj.GetCoordCartesian(p2, ref x2, ref y2, ref z2, "Global");
                    geom = req.IsColumn
                        ? EventLogWriter.GeomPoint(x1, y1, req.WidthM > 0 ? req.WidthM : 0.30, req.DepthM > 0 ? req.DepthM : 0.70)
                        : EventLogWriter.GeomLine(x1, y1, x2, y2, req.WidthM > 0 ? req.WidthM : 0.25, req.DepthM > 0 ? req.DepthM : 0.60);
                }

                ev?.Modified(req.IsColumn ? "column" : "beam", "CODE-ENG", story, fn, oldSec, req.NewSectionName, geom);
            }
        }

        // Ensure RigidZone=Yes on all newly defined rectangular concrete column sections!
        if (codePack.Modifiers.RigidZoneOverColumns && newRectColSections.Count > 0)
        {
            EtabsModelBuilder.EnableRigidZoneOverColumns(sap, newRectColSections, res.Warnings);
            res.RigidZoneOverColumnsEnabled = true;
        }

        ev?.Chat("CODE-ENG", "QA-AUDIT",
            $"Applied engineer-approved section upgrades: {res.SectionsCreated} new sections, {res.FramesUpdated} frames updated (RigidZone=Yes preserved).");
        ev?.PhaseEnd();

        sap.View.RefreshView(0, false);
        if (!string.IsNullOrWhiteSpace(targetPath))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
            WarnIf(sap.File.Save(targetPath), $"File.Save({targetPath})");
        }

        return res;
    }

    private static string? DiscoverMaterialByType(cSapModel sap, eMatType targetType)
    {
        int n = 0; string[] mats = Array.Empty<string>();
        if (sap.PropMaterial.GetNameList(ref n, ref mats, targetType) == 0 && n > 0)
        {
            // Prefer user-defined C28/FY420 over built-in ETABS defaults like 4000Psi
            var preferred = mats.FirstOrDefault(m =>
                m.StartsWith("C", StringComparison.OrdinalIgnoreCase) ||
                m.StartsWith("FY", StringComparison.OrdinalIgnoreCase) ||
                m.StartsWith("FC", StringComparison.OrdinalIgnoreCase));
            return preferred ?? mats[0];
        }
        return null;
    }

    private static Dictionary<string, string> BuildFrameStoryMap(cSapModel sap)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // Quick lookup from Column/Beam assignment tables if available
        foreach (string tbl in new[] { "Column Object Connectivity", "Beam Object Connectivity" })
        {
            foreach (var r in EtabsSession.GetTableRows(sap, tbl))
            {
                string fn = r.GetValueOrDefault("UniqueName", "");
                string st = r.GetValueOrDefault("Story", "");
                if (!string.IsNullOrWhiteSpace(fn) && !string.IsNullOrWhiteSpace(st))
                    map[fn] = st;
            }
        }
        return map;
    }
}
