using System.Net;
using System.Text;
using EtabsAiStudio.Core.Models;

namespace EtabsAiStudio.Core.Reporting;

/// <summary>
/// Generates a clean, transparent Engineering Structural QA &amp; Code Compliance Report (v2.1.0)
/// in both Markdown (.md) and standalone printable HTML (.html).
/// Displays Audit Safety Mode, active ETABS design codes, Cd/Ie source, discovered seismic case names,
/// Shear Wall &amp; Steel Frame Design checks, and Punching Shear N/C accounting with ZERO false passes.
/// </summary>
public static class QaReportGenerator
{
    public static (string MarkdownPath, string HtmlPath) Generate(
        EtabsQaAuditReport audit,
        StructuralModelSpec? spec,
        string outputDir,
        List<string>? planImagePaths = null)
    {
        Directory.CreateDirectory(outputDir);
        string mdPath = Path.Combine(outputDir, "Structural_QA_Report.md");
        string htmlPath = Path.Combine(outputDir, "Structural_QA_Report.html");

        File.WriteAllText(mdPath, BuildMarkdown(audit, spec), Encoding.UTF8);
        File.WriteAllText(htmlPath, BuildHtml(audit, spec, planImagePaths), Encoding.UTF8);
        return (mdPath, htmlPath);
    }

    private static string SafeModelLabel(string rawPath)
        => string.IsNullOrWhiteSpace(rawPath) ? "ETABS_Model.edb" : Path.GetFileName(rawPath);

    public static string BuildMarkdown(EtabsQaAuditReport a, StructuralModelSpec? spec)
    {
        string verdict = string.IsNullOrWhiteSpace(a.OverallStatus)
            ? (a.OverallPassed ? "PASS" : "INCOMPLETE / NOT FULLY VERIFIED")
            : a.OverallStatus;

        var sb = new StringBuilder();
        sb.AppendLine("# Structural Engineering QA & Code Compliance Report");
        sb.AppendLine();
        sb.AppendLine($"- **Model:** `{SafeModelLabel(string.IsNullOrWhiteSpace(a.OriginalModelPath) ? a.ModelPath : a.OriginalModelPath)}`");
        sb.AppendLine($"- **Audit Safety Mode:** `{a.AuditMode}` | **Original Model Untouched:** `{(a.OriginalModelUntouched ? "YES" : "NO")}` | **Model Modified:** `{(a.ModelModified ? "YES" : "NO")}` | **Model Saved:** `{(a.ModelSaved ? "YES" : "NO")}`");
        if (!string.IsNullOrWhiteSpace(a.BackupPath))
            sb.AppendLine($"- **Automatic Backup Created:** `{SafeModelLabel(a.BackupPath)}`");
        sb.AppendLine($"- **ETABS Version:** `{a.EtabsVersion}`");
        sb.AppendLine($"- **Code Pack:** `{a.CodePackName}` (`{a.City}`)");
        if (!string.IsNullOrWhiteSpace(a.ActiveConcreteDesignCode) || !string.IsNullOrWhiteSpace(a.ActiveSteelDesignCode))
            sb.AppendLine($"- **Active ETABS Design Codes:** Concrete=`{a.ActiveConcreteDesignCode}`, ShearWall=`{a.ActiveShearWallDesignCode}`, Steel=`{(string.IsNullOrWhiteSpace(a.ActiveSteelDesignCode) ? "N/A" : a.ActiveSteelDesignCode)}`");
        sb.AppendLine($"- **Generated (UTC):** `{a.GeneratedAtUtc:yyyy-MM-dd HH:mm:ss}`");
        sb.AppendLine($"- **Analysis Status:** `{(a.AnalysisPassed ? "PASS" : (a.HasIncompleteChecks ? "INCOMPLETE" : "FAIL"))}`");
        sb.AppendLine($"- **Design Status:** `{(a.DesignPassed ? "PASS" : "REVIEW REQUIRED / INCOMPLETE")}`");
        sb.AppendLine($"- **Overall Structural Verdict:** `{verdict}`");
        sb.AppendLine();

        sb.AppendLine("## 1. Model Geometry, Stiffness & Continuity Integrity");
        sb.AppendLine("| Metric | Value | Status |");
        sb.AppendLine("|---|---:|---|");
        sb.AppendLine($"| Stories / Conc Cols / Conc Beams / Steel Frames / Slabs / Walls / Openings | {a.Geometry.StoryCount} / {a.Geometry.ConcreteColumnCount} ({a.Geometry.ColumnCount} tot) / {a.Geometry.ConcreteBeamCount} ({a.Geometry.BeamCount} tot) / {a.Geometry.SteelFrameCount} / {a.Geometry.SlabCount} / {a.Geometry.WallCount} / {a.Geometry.OpeningCount} | INFO |");
        sb.AppendLine($"| Artificial `RIGID_ARM` Stubs | {a.Geometry.RigidArmStubCount} | {(a.Geometry.RigidArmStubCount == 0 ? "PASS" : "FAIL")} |");
        sb.AppendLine($"| Micro-Beam Fragments (< 0.70 m) | {a.Geometry.ShortBeamUnder70CmCount} | {(a.Geometry.ShortBeamUnder70CmCount == 0 ? "PASS" : "WARN")} |");
        sb.AppendLine($"| Rigid Zone Over Columns | {(a.Geometry.RigidZoneOverColumnsEnabled ? "Enabled (Yes)" : "Disabled (No)")} | {(a.Geometry.RigidZoneOverColumnsEnabled ? "PASS" : "WARN")} |");
        sb.AppendLine($"| Frame Auto Mesh (AtIntJoints & AtIntersect) | {(a.Geometry.FrameAutoMeshEnabled ? "Enabled (Yes)" : "Not Verified")} | {(a.Geometry.FrameAutoMeshEnabled ? "PASS" : "WARN")} |");
        sb.AppendLine($"| Iterative P-Delta Analysis | {(a.Geometry.PDeltaEnabled ? "Enabled (Yes)" : "Disabled")} | {(a.Geometry.PDeltaEnabled ? "PASS" : "WARN")} |");
        sb.AppendLine($"| End Length Offsets Rigid Zone Factor | {a.Geometry.EndLengthRigidZoneFactor:F2} | {(a.Geometry.EndLengthRigidZoneFactor > 0 ? "PASS" : "WARN")} |");
        sb.AppendLine($"| ETABS Analysis Warnings / Errors | {a.AnalysisWarningOrErrorCount} | {(a.AnalysisWarningOrErrorCount == 0 ? "PASS" : "FAIL")} |");
        sb.AppendLine();

        if (spec?.Gate0 != null)
        {
            sb.AppendLine("## 2. Gate 0 Pre-ETABS Topology Checks (10 Invariants)");
            sb.AppendLine("| Code | Check | Issues | Status |");
            sb.AppendLine("|---|---|---:|---|");
            foreach (var c in spec.Gate0.Checks)
                sb.AppendLine($"| `{c.Code}` | {c.Name} | {c.IssueCount} | {(c.Passed ? "PASS" : "FAIL")} |");
            sb.AppendLine();
        }

        string sxName = string.IsNullOrWhiteSpace(a.SeismicScaling.StaticXCaseName) ? "Static-X" : a.SeismicScaling.StaticXCaseName;
        string syName = string.IsNullOrWhiteSpace(a.SeismicScaling.StaticYCaseName) ? "Static-Y" : a.SeismicScaling.StaticYCaseName;
        string dxName = string.IsNullOrWhiteSpace(a.SeismicScaling.DynamicXCaseName) ? "RS-X" : a.SeismicScaling.DynamicXCaseName;
        string dyName = string.IsNullOrWhiteSpace(a.SeismicScaling.DynamicYCaseName) ? "RS-Y" : a.SeismicScaling.DynamicYCaseName;

        sb.AppendLine("## 3. Modal & Seismic Verification");
        sb.AppendLine($"- **Fundamental Periods:** `T1 = {a.Modal.T1Seconds:F3} s`, `T2 = {a.Modal.T2Seconds:F3} s`, `T3 = {a.Modal.T3Seconds:F3} s` (`{a.Modal.ModesComputed}` modes)");
        sb.AppendLine($"- **Cumulative Mass Participation:** `SumUX = {a.Modal.CumulativeUx * 100:F2}%`, `SumUY = {a.Modal.CumulativeUy * 100:F2}%`, `SumRZ = {a.Modal.CumulativeRz * 100:F2}%` (Limit `>= {a.Modal.MinRequired * 100:F0}%` -> **{a.Modal.Status}**)");
        sb.AppendLine($"- **Base Shear Scaling ({a.SeismicScaling.Status}):** `{sxName} = {a.SeismicScaling.StaticEqxKn:F2} kN` vs `{dxName} = {a.SeismicScaling.DynamicRsxKn:F2} kN` (SF=`{a.SeismicScaling.FinalScaleFactorX:F4}`), `{syName} = {a.SeismicScaling.StaticEqyKn:F2} kN` vs `{dyName} = {a.SeismicScaling.DynamicRsyKn:F2} kN` (SF=`{a.SeismicScaling.FinalScaleFactorY:F4}`)");
        if (!string.IsNullOrWhiteSpace(a.SeismicScaling.Notes))
            sb.AppendLine($"  - *Note:* {a.SeismicScaling.Notes}");
        sb.AppendLine();

        if (a.BaseReactions.Count > 0)
        {
            sb.AppendLine("## 4. Base Reactions & Vertical Equilibrium");
            sb.AppendLine("| Load Case / Combo | FX (kN) | FY (kN) | FZ (kN) |");
            sb.AppendLine("|---|---:|---:|---:|");
            foreach (var r in a.BaseReactions)
                sb.AppendLine($"| `{r.OutputCase}` | {r.FxKn:F2} | {r.FyKn:F2} | {r.FzKn:F2} |");
            sb.AppendLine();
        }

        sb.AppendLine($"## 5. Story Drifts (Inelastic = Elastic × Cd / Ie | Status: `{a.DriftStatus}`)");
        sb.AppendLine($"- **Factors Used:** `Cd = {a.CdUsed:F2}`, `Ie = {a.IeUsed:F2}` (Source: `{a.CdSource}`)");
        if (a.StoryDrifts.Count > 0)
        {
            sb.AppendLine("| Story | Governing Case | Dir | Elastic Drift | Inelastic Drift | Limit | Status |");
            sb.AppendLine("|---|---|---|---:|---:|---:|---|");
            foreach (var d in a.StoryDrifts)
                sb.AppendLine($"| `{d.Story}` | `{d.GoverningCase}` | {d.Direction} | {d.ElasticDrift:F5} | {d.InelasticDrift:F5} | {d.Limit:F3} | {(d.Passed ? "PASS" : "FAIL")} |");
        }
        else
        {
            sb.AppendLine($"- *No matching seismic story drift rows found — check status: `{a.DriftStatus}`.*");
        }
        sb.AppendLine();

        if (a.TorsionalChecks.Count > 0)
        {
            sb.AppendLine("## 6. Torsional Irregularity (Max / Avg Drift)");
            sb.AppendLine("| Story | Case | Dir | Max Drift | Avg Drift | Ratio | Classification |");
            sb.AppendLine("|---|---|---|---:|---:|---:|---|");
            foreach (var t in a.TorsionalChecks)
                sb.AppendLine($"| `{t.Story}` | `{t.LoadCase}` | {t.Direction} | {t.MaxDrift:F5} | {t.AvgDrift:F5} | {t.Ratio:F2} | {t.Classification} |");
            sb.AppendLine();
        }

        if (a.PeakDeflections.Count > 0)
        {
            sb.AppendLine("## 7. Peak Serviceability Vertical Deflections");
            sb.AppendLine("| Story | Joint | X (m) | Y (m) | Uz (mm) |");
            sb.AppendLine("|---|---|---:|---:|---:|");
            foreach (var p in a.PeakDeflections)
                sb.AppendLine($"| `{p.Story}` | `{p.Joint}` | {p.X:F2} | {p.Y:F2} | {p.UzMm:F2} |");
            sb.AppendLine();
        }

        if (a.PlantedColumns.Count > 0)
        {
            sb.AppendLine("## 8. Planted Column Axial Load Transfer");
            sb.AppendLine("| Story Above | Column | X (m) | Y (m) | Service Axial P (kN) | Load Path |");
            sb.AppendLine("|---|---|---:|---:|---:|---|");
            foreach (var pc in a.PlantedColumns)
                sb.AppendLine($"| `{pc.Story}` | `{pc.UniqueName}` | {pc.X:F2} | {pc.Y:F2} | {pc.ServiceAxialKn:F2} | {(pc.LoadTransferred ? "TRANSFERRED" : "CHECK")} |");
            sb.AppendLine();
        }

        sb.AppendLine("## 9. Structural Design Summary (Concrete, Shear Walls, Steel & Punching)");
        sb.AppendLine("| Discipline | Code | Evaluated / Expected | Passed | Failed | N/C | Status |");
        sb.AppendLine("|---|---|---:|---:|---:|---:|---|");
        sb.AppendLine($"| Concrete Columns | `{a.ColumnDesign.DesignCodeUsed}` | {a.ColumnDesign.Total} / {a.ColumnDesign.ExpectedElementCount} | {a.ColumnDesign.Passed} | {a.ColumnDesign.Failed} | 0 | **{a.ColumnDesign.Status}** |");
        sb.AppendLine($"| Concrete Beams | `{a.BeamDesign.DesignCodeUsed}` | {a.BeamDesign.Total} / {a.BeamDesign.ExpectedElementCount} | {a.BeamDesign.Passed} | {a.BeamDesign.Failed} | 0 | **{a.BeamDesign.Status}** |");
        sb.AppendLine($"| Shear Wall Piers | `{a.ShearWallDesign.DesignCodeUsed}` | {a.ShearWallDesign.Total} / {a.ShearWallDesign.ExpectedElementCount} | {a.ShearWallDesign.Passed} | {a.ShearWallDesign.Failed} | 0 | **{a.ShearWallDesign.Status}** |");
        sb.AppendLine($"| Steel Frames | `{a.SteelFrameDesign.DesignCodeUsed}` | {a.SteelFrameDesign.Total} / {a.SteelFrameDesign.ExpectedElementCount} | {a.SteelFrameDesign.Passed} | {a.SteelFrameDesign.Failed} | 0 | **{a.SteelFrameDesign.Status}** |");
        sb.AppendLine($"| Punching Shear | Slab-Column | {a.PunchingShear.Total} | {a.PunchingShear.Passed} | {a.PunchingShear.Failed} | {a.PunchingShear.NotCalculated} | **{a.PunchingShear.Status}** (max {a.PunchingShear.MaxRatio:F2}) |");
        sb.AppendLine();

        AppendFailureTable(sb, "### Concrete Columns Requiring Section Upgrade", a.ColumnDesign.Failures, 30);
        AppendFailureTable(sb, "### Concrete Beams Requiring Review (Top 25)", a.BeamDesign.Failures, 25);
        AppendFailureTable(sb, "### Shear Wall Piers Requiring Review", a.ShearWallDesign.Failures, 25);
        AppendFailureTable(sb, "### Steel Frames Requiring Review", a.SteelFrameDesign.Failures, 25);

        if (a.PunchingShear.Failures.Count > 0)
        {
            sb.AppendLine("### Punching Shear Joints Over Limit");
            sb.AppendLine("| Story | Joint | D/C Ratio | Status |");
            sb.AppendLine("|---|---|---:|---|");
            foreach (var ps in a.PunchingShear.Failures.Take(20))
                sb.AppendLine($"| `{ps.Story}` | `{ps.PointName}` | {ps.Ratio:F3} | {ps.Status} |");
            sb.AppendLine();
        }
        if (a.PunchingShear.NotCalculatedPoints.Count > 0)
        {
            sb.AppendLine($"- **Punching Shear N/C (Not Calculated) Joints ({a.PunchingShear.NotCalculated}):** `{string.Join(", ", a.PunchingShear.NotCalculatedPoints.Take(20))}`");
            sb.AppendLine();
        }

        if (a.Recommendations.Count > 0)
        {
            sb.AppendLine("## 10. Engineering Recommendations");
            foreach (var rec in a.Recommendations)
                sb.AppendLine($"- {rec}");
        }

        return sb.ToString();
    }

    private static void AppendFailureTable(StringBuilder sb, string heading, List<FailedFrameItem> items, int take)
    {
        if (items.Count == 0) return;
        sb.AppendLine(heading);
        sb.AppendLine("| Story | Member | Section | Location | Combo | Message |");
        sb.AppendLine("|---|---|---|---|---|---|");
        foreach (var f in items.Take(take))
            sb.AppendLine($"| `{f.Story}` | `{f.UniqueName}` | `{f.Section}` | {f.Location} | `{f.Combo}` | {f.Message} |");
        sb.AppendLine();
    }

    public static string BuildHtml(EtabsQaAuditReport a, StructuralModelSpec? spec, List<string>? planImagePaths)
    {
        string E(string s) => WebUtility.HtmlEncode(s ?? "");
        string StatusBadge(string status) => status switch
        {
            CheckStatus.Pass => "<span class='badge pass'>PASS</span>",
            CheckStatus.NotApplicable => "<span class='badge info'>N/A</span>",
            CheckStatus.Fail => "<span class='badge fail'>FAIL</span>",
            CheckStatus.Warning => "<span class='badge warn'>WARNING</span>",
            CheckStatus.NotCalculated => "<span class='badge warn'>N/C</span>",
            CheckStatus.NotEvaluated => "<span class='badge warn'>NOT EVALUATED</span>",
            _ => $"<span class='badge warn'>{E(status)}</span>"
        };
        string BoolBadge(bool ok, string pass = "PASS", string fail = "FAIL") =>
            ok ? $"<span class='badge pass'>{pass}</span>" : $"<span class='badge fail'>{fail}</span>";

        string verdict = string.IsNullOrWhiteSpace(a.OverallStatus)
            ? (a.OverallPassed ? "PASS" : "INCOMPLETE / NOT FULLY VERIFIED")
            : a.OverallStatus;

        var sb = new StringBuilder();
        sb.AppendLine("""
<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8"/>
<title>ETABS AI Studio — Structural QA Report</title>
<style>
  body { font-family: 'Segoe UI', system-ui, sans-serif; margin: 28px auto; max-width: 1120px; color: #1a202c; line-height: 1.5; }
  header { background: #121926; color: #fff; padding: 20px 26px; border-radius: 10px; margin-bottom: 24px; }
  header h1 { margin: 0 0 6px 0; font-size: 22px; }
  header p { margin: 2px 0; color: #cbd5e1; font-size: 13.5px; }
  h2 { border-bottom: 2px solid #e2e8f0; padding-bottom: 6px; margin-top: 26px; font-size: 17px; color: #0f172a; }
  table { width: 100%; border-collapse: collapse; margin: 12px 0 20px 0; font-size: 13px; }
  th, td { border: 1px solid #cbd5e1; padding: 7px 10px; text-align: left; }
  th { background: #f1f5f9; font-weight: 600; }
  td.num { text-align: right; font-family: Consolas, monospace; }
  .badge { display: inline-block; padding: 2px 9px; border-radius: 999px; font-weight: 600; font-size: 11.5px; }
  .badge.pass { background: #dcfce7; color: #166534; }
  .badge.warn { background: #fef3c7; color: #92400e; }
  .badge.fail { background: #fee2e2; color: #991b1b; }
  .badge.info { background: #e2e8f0; color: #334155; }
  .cards { display: grid; grid-template-columns: repeat(4, 1fr); gap: 12px; margin: 16px 0; }
  .card { background: #f8fafc; border: 1px solid #e2e8f0; border-radius: 8px; padding: 12px 14px; }
  .card .k { font-size: 11.5px; color: #64748b; text-transform: uppercase; }
  .card .v { font-size: 19px; font-weight: 700; color: #0f172a; margin-top: 2px; }
  .plan-img { width: 100%; border: 1px solid #cbd5e1; border-radius: 6px; margin: 10px 0 18px 0; }
  @media print { body { margin: 8mm; } header { -webkit-print-color-adjust: exact; print-color-adjust: exact; } }
</style>
</head>
<body>
""");
        sb.AppendLine("<header><h1>ETABS AI Studio v2.1.0 — Structural QA &amp; Code Compliance Report</h1>");
        sb.AppendLine($"<p><b>Model:</b> {E(SafeModelLabel(string.IsNullOrWhiteSpace(a.OriginalModelPath) ? a.ModelPath : a.OriginalModelPath))} &nbsp;|&nbsp; <b>Code:</b> {E(a.CodePackName)} ({E(a.City)}) &nbsp;|&nbsp; <b>ETABS:</b> {E(a.EtabsVersion)}</p>");
        sb.AppendLine($"<p><b>Safety Mode:</b> {E(a.AuditMode)} (Original Untouched: {(a.OriginalModelUntouched ? "YES" : "NO")}, Saved: {(a.ModelSaved ? "YES" : "NO")}) &nbsp;|&nbsp; <b>Cd/Ie:</b> {a.CdUsed:F2}/{a.IeUsed:F2} ({E(a.CdSource)})</p>");
        sb.AppendLine($"<p><b>Generated (UTC):</b> {a.GeneratedAtUtc:yyyy-MM-dd HH:mm:ss} &nbsp;|&nbsp; <b>Analysis:</b> {BoolBadge(a.AnalysisPassed, "PASS", a.HasIncompleteChecks ? "INCOMPLETE" : "FAIL")} &nbsp;|&nbsp; <b>Design:</b> {BoolBadge(a.DesignPassed, "PASS", "REVIEW / INCOMPLETE")} &nbsp;|&nbsp; <b>Verdict:</b> <span class='badge {(a.OverallPassed ? "pass" : (verdict == "FAIL" ? "fail" : "warn"))}'>{E(verdict)}</span></p></header>");

        sb.AppendLine("<div class='cards'>");
        sb.AppendLine($"<div class='card'><div class='k'>Audit Safety</div><div class='v'>{E(a.AuditMode)}</div></div>");
        sb.AppendLine($"<div class='card'><div class='k'>Modal Mass (X / Y)</div><div class='v'>{a.Modal.CumulativeUx * 100:F1}% / {a.Modal.CumulativeUy * 100:F1}%</div></div>");
        sb.AppendLine($"<div class='card'><div class='k'>Conc Cols / Beams</div><div class='v'>{a.ColumnDesign.Passed}/{a.ColumnDesign.Total} &bull; {a.BeamDesign.Passed}/{a.BeamDesign.Total}</div></div>");
        sb.AppendLine($"<div class='card'><div class='k'>Walls / Steel / Punch</div><div class='v'>{E(a.ShearWallDesign.Status)} &bull; {E(a.SteelFrameDesign.Status)}</div></div>");
        sb.AppendLine("</div>");

        sb.AppendLine("<h2>1. Model Geometry, Stiffness &amp; Integrity</h2><table><tr><th>Check</th><th>Result</th><th>Status</th></tr>");
        sb.AppendLine($"<tr><td>Elements (Stories / Conc Cols / Conc Beams / Steel / Slabs / Walls / Openings)</td><td>{a.Geometry.StoryCount} / {a.Geometry.ConcreteColumnCount} / {a.Geometry.ConcreteBeamCount} / {a.Geometry.SteelFrameCount} / {a.Geometry.SlabCount} / {a.Geometry.WallCount} / {a.Geometry.OpeningCount}</td><td><span class='badge info'>INFO</span></td></tr>");
        sb.AppendLine($"<tr><td>Artificial RIGID_ARM Stubs</td><td>{a.Geometry.RigidArmStubCount}</td><td>{BoolBadge(a.Geometry.RigidArmStubCount == 0)}</td></tr>");
        sb.AppendLine($"<tr><td>Rigid Zone Over Columns</td><td>{(a.Geometry.RigidZoneOverColumnsEnabled ? "Enabled (Yes)" : "Disabled")}</td><td>{BoolBadge(a.Geometry.RigidZoneOverColumnsEnabled, "PASS", "WARN")}</td></tr>");
        sb.AppendLine($"<tr><td>Frame Auto Mesh (AtIntJoints / AtIntersect)</td><td>{(a.Geometry.FrameAutoMeshEnabled ? "Enabled (Yes)" : "Not Verified")}</td><td>{BoolBadge(a.Geometry.FrameAutoMeshEnabled, "PASS", "WARN")}</td></tr>");
        sb.AppendLine($"<tr><td>Iterative P-Delta Analysis</td><td>{(a.Geometry.PDeltaEnabled ? "Enabled (Yes)" : "Disabled")}</td><td>{BoolBadge(a.Geometry.PDeltaEnabled, "PASS", "WARN")}</td></tr>");
        sb.AppendLine($"<tr><td>ETABS Analysis Warnings / Errors</td><td>{a.AnalysisWarningOrErrorCount}</td><td>{BoolBadge(a.AnalysisWarningOrErrorCount == 0)}</td></tr></table>");

        sb.AppendLine($"<h2>2. Story Drifts (Cd={a.CdUsed:F2} / Ie={a.IeUsed:F2} [{E(a.CdSource)}]) &amp; Seismic Scaling</h2>");
        sb.AppendLine($"<p>Seismic Scaling: {StatusBadge(a.SeismicScaling.Status)} &nbsp;|&nbsp; Drift Status: {StatusBadge(a.DriftStatus)} &nbsp;|&nbsp; {E(a.SeismicScaling.Notes)}</p>");
        if (a.StoryDrifts.Count > 0)
        {
            sb.AppendLine("<table><tr><th>Story</th><th>Case</th><th>Dir</th><th>Elastic</th><th>Inelastic</th><th>Limit</th><th>Status</th></tr>");
            foreach (var d in a.StoryDrifts)
                sb.AppendLine($"<tr><td>{E(d.Story)}</td><td>{E(d.GoverningCase)}</td><td>{E(d.Direction)}</td><td class='num'>{d.ElasticDrift:F5}</td><td class='num'>{d.InelasticDrift:F5}</td><td class='num'>{d.Limit:F3}</td><td>{BoolBadge(d.Passed)}</td></tr>");
            sb.AppendLine("</table>");
        }

        sb.AppendLine("<h2>3. Structural Design Summary (All Disciplines)</h2>");
        sb.AppendLine("<table><tr><th>Discipline</th><th>Code</th><th>Evaluated / Expected</th><th>Passed</th><th>Failed</th><th>N/C</th><th>Status</th></tr>");
        sb.AppendLine($"<tr><td>Concrete Columns</td><td>{E(a.ColumnDesign.DesignCodeUsed)}</td><td class='num'>{a.ColumnDesign.Total} / {a.ColumnDesign.ExpectedElementCount}</td><td class='num'>{a.ColumnDesign.Passed}</td><td class='num'>{a.ColumnDesign.Failed}</td><td class='num'>0</td><td>{StatusBadge(a.ColumnDesign.Status)}</td></tr>");
        sb.AppendLine($"<tr><td>Concrete Beams</td><td>{E(a.BeamDesign.DesignCodeUsed)}</td><td class='num'>{a.BeamDesign.Total} / {a.BeamDesign.ExpectedElementCount}</td><td class='num'>{a.BeamDesign.Passed}</td><td class='num'>{a.BeamDesign.Failed}</td><td class='num'>0</td><td>{StatusBadge(a.BeamDesign.Status)}</td></tr>");
        sb.AppendLine($"<tr><td>Shear Wall Piers</td><td>{E(a.ShearWallDesign.DesignCodeUsed)}</td><td class='num'>{a.ShearWallDesign.Total} / {a.ShearWallDesign.ExpectedElementCount}</td><td class='num'>{a.ShearWallDesign.Passed}</td><td class='num'>{a.ShearWallDesign.Failed}</td><td class='num'>0</td><td>{StatusBadge(a.ShearWallDesign.Status)}</td></tr>");
        sb.AppendLine($"<tr><td>Steel Frames</td><td>{E(a.SteelFrameDesign.DesignCodeUsed)}</td><td class='num'>{a.SteelFrameDesign.Total} / {a.SteelFrameDesign.ExpectedElementCount}</td><td class='num'>{a.SteelFrameDesign.Passed}</td><td class='num'>{a.SteelFrameDesign.Failed}</td><td class='num'>0</td><td>{StatusBadge(a.SteelFrameDesign.Status)}</td></tr>");
        sb.AppendLine($"<tr><td>Punching Shear</td><td>Slab-Column</td><td class='num'>{a.PunchingShear.Total}</td><td class='num'>{a.PunchingShear.Passed}</td><td class='num'>{a.PunchingShear.Failed}</td><td class='num'>{a.PunchingShear.NotCalculated}</td><td>{StatusBadge(a.PunchingShear.Status)}</td></tr>");
        sb.AppendLine("</table>");

        if (a.TorsionalChecks.Count > 0)
        {
            sb.AppendLine("<h2>4. Torsional Irregularity (Max / Avg Drift)</h2><table><tr><th>Story</th><th>Case</th><th>Dir</th><th>Max Drift</th><th>Avg Drift</th><th>Ratio</th><th>Classification</th></tr>");
            foreach (var t in a.TorsionalChecks)
                sb.AppendLine($"<tr><td>{E(t.Story)}</td><td>{E(t.LoadCase)}</td><td>{E(t.Direction)}</td><td class='num'>{t.MaxDrift:F5}</td><td class='num'>{t.AvgDrift:F5}</td><td class='num'>{t.Ratio:F2}</td><td>{StatusBadge(t.Classification == "Regular" ? CheckStatus.Pass : CheckStatus.Warning)} {E(t.Classification)}</td></tr>");
            sb.AppendLine("</table>");
        }

        if (a.PlantedColumns.Count > 0)
        {
            sb.AppendLine("<h2>5. Planted Column Load Transfer</h2><table><tr><th>Story Above</th><th>Column</th><th>X (m)</th><th>Y (m)</th><th>Service Axial P (kN)</th><th>Status</th></tr>");
            foreach (var pc in a.PlantedColumns)
                sb.AppendLine($"<tr><td>{E(pc.Story)}</td><td>{E(pc.UniqueName)}</td><td class='num'>{pc.X:F2}</td><td class='num'>{pc.Y:F2}</td><td class='num'>{pc.ServiceAxialKn:F2}</td><td>{BoolBadge(pc.LoadTransferred, "TRANSFERRED", "CHECK")}</td></tr>");
            sb.AppendLine("</table>");
        }

        if (a.Recommendations.Count > 0)
        {
            sb.AppendLine("<h2>6. Engineering Recommendations</h2><ul>");
            foreach (var rec in a.Recommendations)
                sb.AppendLine($"<li>{E(rec)}</li>");
            sb.AppendLine("</ul>");
        }

        if (planImagePaths != null && planImagePaths.Count > 0)
        {
            sb.AppendLine("<h2>7. Verified Floor Plan Wireframes</h2>");
            foreach (var imgPath in planImagePaths.Where(File.Exists))
            {
                string b64 = Convert.ToBase64String(File.ReadAllBytes(imgPath));
                sb.AppendLine($"<h3>{E(Path.GetFileNameWithoutExtension(imgPath))}</h3>");
                sb.AppendLine($"<img class='plan-img' src='data:image/png;base64,{b64}'/>");
            }
        }

        sb.AppendLine("</body></html>");
        return sb.ToString();
    }
}
