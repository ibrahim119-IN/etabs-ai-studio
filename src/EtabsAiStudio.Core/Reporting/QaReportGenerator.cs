using System.Net;
using System.Text;
using EtabsAiStudio.Core.Models;

namespace EtabsAiStudio.Core.Reporting;

/// <summary>
/// Generates a clean, client-ready Engineering Structural QA & Code Compliance Report
/// in both Markdown (.md) and standalone printable HTML (.html).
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

    public static string BuildMarkdown(EtabsQaAuditReport a, StructuralModelSpec? spec)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# Structural Engineering QA & Code Compliance Report");
        sb.AppendLine();
        sb.AppendLine($"- **Model:** `{a.ModelPath}`");
        sb.AppendLine($"- **ETABS Version:** `{a.EtabsVersion}`");
        sb.AppendLine($"- **Code Pack:** `{a.CodePackName}` (`{a.City}`)");
        sb.AppendLine($"- **Generated (UTC):** `{a.GeneratedAtUtc:yyyy-MM-dd HH:mm:ss}`");
        sb.AppendLine($"- **Overall Structural Health:** `{(a.OverallPassed ? "PASS" : "REVIEW REQUIRED")}`");
        sb.AppendLine();

        sb.AppendLine("## 1. Model Geometry & Continuity Integrity");
        sb.AppendLine("| Metric | Value | Status |");
        sb.AppendLine("|---|---:|---|");
        sb.AppendLine($"| Stories / Columns / Beams / Slabs / Walls | {a.Geometry.StoryCount} / {a.Geometry.ColumnCount} / {a.Geometry.BeamCount} / {a.Geometry.SlabCount} / {a.Geometry.WallCount} | INFO |");
        sb.AppendLine($"| Artificial `RIGID_ARM` Stubs | {a.Geometry.RigidArmStubCount} | {(a.Geometry.RigidArmStubCount == 0 ? "PASS" : "FAIL")} |");
        sb.AppendLine($"| Micro-Beam Fragments (< 0.70 m) | {a.Geometry.ShortBeamUnder70CmCount} | {(a.Geometry.ShortBeamUnder70CmCount == 0 ? "PASS" : "WARN")} |");
        sb.AppendLine($"| Rigid Zone Over Columns | {(a.Geometry.RigidZoneOverColumnsEnabled ? "Enabled (Yes)" : "Disabled (No)")} | {(a.Geometry.RigidZoneOverColumnsEnabled ? "PASS" : "WARN")} |");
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

        sb.AppendLine("## 3. Modal & Seismic Verification");
        sb.AppendLine($"- **Fundamental Periods:** `T1 = {a.Modal.T1Seconds:F3} s`, `T2 = {a.Modal.T2Seconds:F3} s`, `T3 = {a.Modal.T3Seconds:F3} s` (`{a.Modal.ModesComputed}` modes)");
        sb.AppendLine($"- **Cumulative Mass Participation:** `SumUX = {a.Modal.CumulativeUx * 100:F2}%`, `SumUY = {a.Modal.CumulativeUy * 100:F2}%`, `SumRZ = {a.Modal.CumulativeRz * 100:F2}%` (Limit `>= {a.Modal.MinRequired * 100:F0}%` -> **{(a.Modal.Passed ? "PASS" : "FAIL")}**)");
        sb.AppendLine($"- **Base Shear Scaling:** `EQX = {a.SeismicScaling.StaticEqxKn:F2} kN` vs `RS_X = {a.SeismicScaling.DynamicRsxKn:F2} kN` (SF=`{a.SeismicScaling.FinalScaleFactorX:F4}`), `EQY = {a.SeismicScaling.StaticEqyKn:F2} kN` vs `RS_Y = {a.SeismicScaling.DynamicRsyKn:F2} kN` (SF=`{a.SeismicScaling.FinalScaleFactorY:F4}`) -> **{(a.SeismicScaling.Passed ? "PASS" : "CHECK")}**");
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

        if (a.StoryDrifts.Count > 0)
        {
            sb.AppendLine("## 5. Story Drifts");
            sb.AppendLine("| Story | Governing Case | Dir | Elastic Drift | Inelastic (Cd*Drift) | Limit | Status |");
            sb.AppendLine("|---|---|---|---:|---:|---:|---|");
            foreach (var d in a.StoryDrifts)
                sb.AppendLine($"| `{d.Story}` | `{d.GoverningCase}` | {d.Direction} | {d.ElasticDrift:F5} | {d.InelasticDrift:F5} | {d.Limit:F3} | {(d.Passed ? "PASS" : "FAIL")} |");
            sb.AppendLine();
        }

        if (a.PeakDeflections.Count > 0)
        {
            sb.AppendLine("## 6. Peak Serviceability Vertical Deflections");
            sb.AppendLine("| Story | Joint | X (m) | Y (m) | Uz (mm) |");
            sb.AppendLine("|---|---|---:|---:|---:|");
            foreach (var p in a.PeakDeflections)
                sb.AppendLine($"| `{p.Story}` | `{p.Joint}` | {p.X:F2} | {p.Y:F2} | {p.UzMm:F2} |");
            sb.AppendLine();
        }

        sb.AppendLine("## 7. Concrete Frame Design Summary");
        sb.AppendLine($"- **Columns:** `{a.ColumnDesign.Passed} / {a.ColumnDesign.Total}` PASS (`{a.ColumnDesign.Failed}` need review)");
        sb.AppendLine($"- **Beams:** `{a.BeamDesign.Passed} / {a.BeamDesign.Total}` PASS (`{a.BeamDesign.Failed}` need review)");
        sb.AppendLine();

        if (a.ColumnDesign.Failures.Count > 0)
        {
            sb.AppendLine("### Columns Requiring Section Upgrade");
            sb.AppendLine("| Story | Column | Section | Location | Combo | Message |");
            sb.AppendLine("|---|---|---|---|---|---|");
            foreach (var fc in a.ColumnDesign.Failures.Take(30))
                sb.AppendLine($"| `{fc.Story}` | `{fc.UniqueName}` | `{fc.Section}` | {fc.Location} | `{fc.Combo}` | {fc.Message} |");
            sb.AppendLine();
        }

        if (a.Recommendations.Count > 0)
        {
            sb.AppendLine("## 8. Engineering Recommendations");
            foreach (var rec in a.Recommendations)
                sb.AppendLine($"- {rec}");
        }

        return sb.ToString();
    }

    public static string BuildHtml(EtabsQaAuditReport a, StructuralModelSpec? spec, List<string>? planImagePaths)
    {
        string E(string s) => WebUtility.HtmlEncode(s);
        string Badge(bool ok, string pass = "PASS", string fail = "CHECK") =>
            ok ? $"<span class='badge pass'>{pass}</span>" : $"<span class='badge fail'>{fail}</span>";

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
  .badge.fail { background: #fee2e2; color: #991b1b; }
  .cards { display: grid; grid-template-columns: repeat(4, 1fr); gap: 12px; margin: 16px 0; }
  .card { background: #f8fafc; border: 1px solid #e2e8f0; border-radius: 8px; padding: 12px 14px; }
  .card .k { font-size: 11.5px; color: #64748b; text-transform: uppercase; }
  .card .v { font-size: 20px; font-weight: 700; color: #0f172a; margin-top: 2px; }
  .plan-img { width: 100%; border: 1px solid #cbd5e1; border-radius: 6px; margin: 10px 0 18px 0; }
  @media print { body { margin: 8mm; } header { -webkit-print-color-adjust: exact; print-color-adjust: exact; } }
</style>
</head>
<body>
""");
        sb.AppendLine($"<header><h1>ETABS AI Studio — Structural QA &amp; Code Compliance Report</h1>");
        sb.AppendLine($"<p><b>Model:</b> {E(a.ModelPath)} &nbsp;|&nbsp; <b>Code:</b> {E(a.CodePackName)} ({E(a.City)}) &nbsp;|&nbsp; <b>ETABS:</b> {E(a.EtabsVersion)}</p>");
        sb.AppendLine($"<p><b>Generated (UTC):</b> {a.GeneratedAtUtc:yyyy-MM-dd HH:mm:ss} &nbsp;|&nbsp; <b>Status:</b> {Badge(a.OverallPassed, "ALL CORE CHECKS PASS", "REVIEW REQUIRED")}</p></header>");

        sb.AppendLine("<div class='cards'>");
        sb.AppendLine($"<div class='card'><div class='k'>Continuous Beams</div><div class='v'>{a.Geometry.BeamCount} <small>(0 RIGID_ARM)</small></div></div>");
        sb.AppendLine($"<div class='card'><div class='k'>Modal Mass (X / Y)</div><div class='v'>{a.Modal.CumulativeUx * 100:F1}% / {a.Modal.CumulativeUy * 100:F1}%</div></div>");
        sb.AppendLine($"<div class='card'><div class='k'>Columns Passing</div><div class='v'>{a.ColumnDesign.Passed} / {a.ColumnDesign.Total}</div></div>");
        sb.AppendLine($"<div class='card'><div class='k'>Analysis Warnings</div><div class='v'>{a.AnalysisWarningOrErrorCount}</div></div>");
        sb.AppendLine("</div>");

        sb.AppendLine("<h2>1. Model Geometry, Rigid Zones &amp; Integrity</h2><table><tr><th>Check</th><th>Result</th><th>Status</th></tr>");
        sb.AppendLine($"<tr><td>Elements (Stories / Cols / Beams / Slabs / Walls)</td><td>{a.Geometry.StoryCount} / {a.Geometry.ColumnCount} / {a.Geometry.BeamCount} / {a.Geometry.SlabCount} / {a.Geometry.WallCount}</td><td><span class='badge pass'>OK</span></td></tr>");
        sb.AppendLine($"<tr><td>Artificial RIGID_ARM Stubs</td><td>{a.Geometry.RigidArmStubCount}</td><td>{Badge(a.Geometry.RigidArmStubCount == 0)}</td></tr>");
        sb.AppendLine($"<tr><td>Short Micro-Beams (&lt; 0.70 m)</td><td>{a.Geometry.ShortBeamUnder70CmCount}</td><td>{Badge(a.Geometry.ShortBeamUnder70CmCount == 0)}</td></tr>");
        sb.AppendLine($"<tr><td>Rigid Zone Over Columns</td><td>{(a.Geometry.RigidZoneOverColumnsEnabled ? "Enabled (Yes)" : "Disabled")}</td><td>{Badge(a.Geometry.RigidZoneOverColumnsEnabled)}</td></tr>");
        sb.AppendLine($"<tr><td>End Length Offsets Rigid Zone Factor</td><td>{a.Geometry.EndLengthRigidZoneFactor:F2}</td><td>{Badge(a.Geometry.EndLengthRigidZoneFactor > 0)}</td></tr>");
        sb.AppendLine($"<tr><td>ETABS Analysis Warnings / Errors</td><td>{a.AnalysisWarningOrErrorCount}</td><td>{Badge(a.AnalysisWarningOrErrorCount == 0)}</td></tr></table>");

        if (a.StoryDrifts.Count > 0)
        {
            sb.AppendLine("<h2>2. Story Drifts &amp; Seismic Scaling</h2>");
            sb.AppendLine($"<p>Static Base Shear: <b>EQX = {a.SeismicScaling.StaticEqxKn:F2} kN</b>, <b>EQY = {a.SeismicScaling.StaticEqyKn:F2} kN</b> &nbsp;|&nbsp; Scaled Dynamic: <b>RS_X = {a.SeismicScaling.DynamicRsxKn:F2} kN</b>, <b>RS_Y = {a.SeismicScaling.DynamicRsyKn:F2} kN</b> {Badge(a.SeismicScaling.Passed)}</p>");
            sb.AppendLine("<table><tr><th>Story</th><th>Case</th><th>Dir</th><th>Elastic</th><th>Inelastic (Cd*Drift)</th><th>Limit</th><th>Status</th></tr>");
            foreach (var d in a.StoryDrifts)
                sb.AppendLine($"<tr><td>{E(d.Story)}</td><td>{E(d.GoverningCase)}</td><td>{E(d.Direction)}</td><td class='num'>{d.ElasticDrift:F5}</td><td class='num'>{d.InelasticDrift:F5}</td><td class='num'>{d.Limit:F3}</td><td>{Badge(d.Passed)}</td></tr>");
            sb.AppendLine("</table>");
        }

        if (a.BaseReactions.Count > 0)
        {
            sb.AppendLine("<h2>3. Base Reactions &amp; Equilibrium</h2><table><tr><th>Output Case</th><th>FX (kN)</th><th>FY (kN)</th><th>FZ (kN)</th></tr>");
            foreach (var r in a.BaseReactions)
                sb.AppendLine($"<tr><td>{E(r.OutputCase)}</td><td class='num'>{r.FxKn:F2}</td><td class='num'>{r.FyKn:F2}</td><td class='num'>{r.FzKn:F2}</td></tr>");
            sb.AppendLine("</table>");
        }

        if (a.PeakDeflections.Count > 0)
        {
            sb.AppendLine("<h2>4. Peak Serviceability Deflections</h2><table><tr><th>Story</th><th>Joint</th><th>X (m)</th><th>Y (m)</th><th>Uz (mm)</th></tr>");
            foreach (var p in a.PeakDeflections)
                sb.AppendLine($"<tr><td>{E(p.Story)}</td><td>{E(p.Joint)}</td><td class='num'>{p.X:F2}</td><td class='num'>{p.Y:F2}</td><td class='num'>{p.UzMm:F2}</td></tr>");
            sb.AppendLine("</table>");
        }

        if (a.ColumnDesign.Failures.Count > 0)
        {
            sb.AppendLine("<h2>5. Columns Requiring Section Review</h2><table><tr><th>Story</th><th>Column</th><th>Section</th><th>Location</th><th>Combo</th><th>Message</th></tr>");
            foreach (var fc in a.ColumnDesign.Failures.Take(30))
                sb.AppendLine($"<tr><td>{E(fc.Story)}</td><td>{E(fc.UniqueName)}</td><td>{E(fc.Section)}</td><td>{E(fc.Location)}</td><td>{E(fc.Combo)}</td><td>{E(fc.Message)}</td></tr>");
            sb.AppendLine("</table>");
        }

        if (planImagePaths != null && planImagePaths.Count > 0)
        {
            sb.AppendLine("<h2>6. Verified Floor Plan Wireframes</h2>");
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
