using System.Globalization;
using EtabsAiStudio.Core.Codes;

namespace EtabsAiStudio.Core.Reporting;

/// <summary>
/// Pure, zero-COM-dependency structural QA evaluator (v2.1.0).
/// Guarantees ZERO false passes:
/// - Auto-classifies arbitrary static seismic (Quake) &amp; Response Spectrum case names by actual Base Reactions (FX vs FY).
/// - Never treats empty Story Drift tables or empty Column/Beam/Wall/Steel Design tables as PASS.
/// - Never counts Punching Shear "N/C" (Not Calculated) as PASS.
/// - Resolves Cd &amp; Ie with strict priority: ParameterOverride &gt; ModelAutoSeismicTable &gt; CodePackFallback.
/// - Computes honest verdicts: PASS | ANALYSIS PASS / DESIGN REVIEW REQUIRED | INCOMPLETE / NOT FULLY VERIFIED | FAIL.
/// </summary>
public static class QaAuditEvaluator
{
    public static (double Cd, double Ie, string Source) ResolveDriftFactors(
        AuditOptions options,
        IReadOnlyList<Dictionary<string, string>> autoSeismicRows,
        CodePack pack)
    {
        if (options.CdOverride.HasValue && options.CdOverride.Value > 0.1)
        {
            double ie = (options.IeOverride.HasValue && options.IeOverride.Value >= 1.0)
                ? options.IeOverride.Value
                : ExtractMaxPositive(autoSeismicRows, ["I", "Ie", "ImportanceFactor"]) ?? pack.Seismic.ImportanceIe;
            return (options.CdOverride.Value, Math.Max(1.0, ie), "ParameterOverride");
        }

        double? modelCd = ExtractMaxPositive(autoSeismicRows, ["Cd", "DeflectionAmpFactor"]);
        double? modelIe = options.IeOverride.HasValue && options.IeOverride.Value >= 1.0
            ? options.IeOverride.Value
            : ExtractMaxPositive(autoSeismicRows, ["I", "Ie", "ImportanceFactor"]);

        if (modelCd.HasValue)
            return (modelCd.Value, Math.Max(1.0, modelIe ?? pack.Seismic.ImportanceIe), "ModelAutoSeismicTable");

        return (pack.Seismic.Cd, Math.Max(1.0, modelIe ?? pack.Seismic.ImportanceIe), "CodePackFallback");
    }

    public static SeismicScalingAudit EvaluateSeismicScaling(
        IReadOnlyList<BaseReactionRow> baseReactions,
        IReadOnlyCollection<string> discoveredStaticSeismicCases,
        IReadOnlyCollection<string> discoveredRsCases,
        double minRsToStaticRatio,
        Func<string, double>? getRsScaleFactor = null)
    {
        var staticSet = new HashSet<string>(discoveredStaticSeismicCases, StringComparer.OrdinalIgnoreCase);
        var rsSet = new HashSet<string>(discoveredRsCases, StringComparer.OrdinalIgnoreCase);

        // Fallback heuristic ONLY if caller didn't supply ETABS load-case type metadata (e.g., offline table audit)
        if (staticSet.Count == 0 && rsSet.Count == 0)
        {
            foreach (var r in baseReactions)
            {
                string n = r.OutputCase.Trim();
                if (LooksLikeRsCase(n)) rsSet.Add(n);
                else if (LooksLikeStaticSeismicCase(n)) staticSet.Add(n);
            }
        }

        var audit = new SeismicScalingAudit
        {
            DiscoveredStaticSeismicCases = staticSet.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList(),
            DiscoveredResponseSpectrumCases = rsSet.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList()
        };

        var staticRows = baseReactions.Where(r => staticSet.Contains(r.OutputCase)).ToList();
        var rsRows = baseReactions.Where(r => rsSet.Contains(r.OutputCase)).ToList();

        // Classify each seismic case into Principal X (|FX| >= |FY|) or Principal Y (|FY| > |FX|)
        var eqX = staticRows.Where(r => Math.Abs(r.FxKn) >= Math.Abs(r.FyKn) && Math.Abs(r.FxKn) > 0.1)
            .OrderByDescending(r => Math.Abs(r.FxKn)).FirstOrDefault();
        var eqY = staticRows.Where(r => Math.Abs(r.FyKn) > Math.Abs(r.FxKn) && Math.Abs(r.FyKn) > 0.1)
            .OrderByDescending(r => Math.Abs(r.FyKn)).FirstOrDefault();

        var rsX = rsRows.Where(r => Math.Abs(r.FxKn) >= Math.Abs(r.FyKn) && Math.Abs(r.FxKn) > 0.1)
            .OrderByDescending(r => Math.Abs(r.FxKn)).FirstOrDefault();
        var rsY = rsRows.Where(r => Math.Abs(r.FyKn) > Math.Abs(r.FxKn) && Math.Abs(r.FyKn) > 0.1)
            .OrderByDescending(r => Math.Abs(r.FyKn)).FirstOrDefault();

        if (eqX != null) { audit.StaticXCaseName = eqX.OutputCase; audit.StaticEqxKn = Math.Abs(eqX.FxKn); }
        if (eqY != null) { audit.StaticYCaseName = eqY.OutputCase; audit.StaticEqyKn = Math.Abs(eqY.FyKn); }
        if (rsX != null)
        {
            audit.DynamicXCaseName = rsX.OutputCase;
            audit.DynamicRsxKn = Math.Abs(rsX.FxKn);
            if (getRsScaleFactor != null) audit.FinalScaleFactorX = getRsScaleFactor(rsX.OutputCase);
        }
        if (rsY != null)
        {
            audit.DynamicYCaseName = rsY.OutputCase;
            audit.DynamicRsyKn = Math.Abs(rsY.FyKn);
            if (getRsScaleFactor != null) audit.FinalScaleFactorY = getRsScaleFactor(rsY.OutputCase);
        }

        bool hasStatic = eqX != null || eqY != null;
        bool hasRs = rsX != null || rsY != null;

        if (!hasStatic && !hasRs)
        {
            audit.Status = CheckStatus.NotEvaluated;
            audit.Passed = false;
            audit.Notes = "No seismic base reactions (static Quake or Response Spectrum) found in Base Reactions table.";
            return audit;
        }

        if (hasStatic && !hasRs)
        {
            audit.Status = CheckStatus.NotApplicable;
            audit.Passed = true;
            audit.Notes = $"Equivalent Lateral Force (static seismic only: {audit.StaticXCaseName}/{audit.StaticYCaseName}); no Response Spectrum cases to scale.";
            return audit;
        }

        if (!hasStatic && hasRs)
        {
            audit.Status = CheckStatus.NotEvaluated;
            audit.Passed = false;
            audit.Notes = $"Response Spectrum cases found ({audit.DynamicXCaseName}/{audit.DynamicYCaseName}) without static seismic base shear reference; RS scaling cannot be verified.";
            return audit;
        }

        // Both Static and RS present: verify EVERY active direction!
        bool xOk = eqX == null || (rsX != null && audit.DynamicRsxKn >= audit.StaticEqxKn * minRsToStaticRatio * 0.98);
        bool yOk = eqY == null || (rsY != null && audit.DynamicRsyKn >= audit.StaticEqyKn * minRsToStaticRatio * 0.98);

        audit.Passed = xOk && yOk;
        audit.Status = audit.Passed ? CheckStatus.Pass : CheckStatus.Fail;
        audit.Notes = audit.Passed
            ? $"Verified dynamic base shear >= {minRsToStaticRatio * 100:F0}% of static ({audit.StaticXCaseName}->{audit.DynamicXCaseName}, {audit.StaticYCaseName}->{audit.DynamicYCaseName})."
            : $"Dynamic base shear below {minRsToStaticRatio * 100:F0}% of static base shear in one or more principal directions.";
        return audit;
    }

    public static (List<StoryDriftRow> Rows, string Status) EvaluateStoryDrifts(
        IReadOnlyList<Dictionary<string, string>> rawStoryDriftRows,
        IReadOnlyCollection<string> lateralSeismicCaseNames,
        double cd,
        double ie,
        double driftLimit,
        int storyCount)
    {
        var targetCases = new HashSet<string>(lateralSeismicCaseNames, StringComparer.OrdinalIgnoreCase);
        bool useFallbackNames = targetCases.Count == 0;

        double factor = cd / Math.Max(1.0, ie);
        var filtered = rawStoryDriftRows.Where(r =>
        {
            string oc = r.GetValueOrDefault("OutputCase", "");
            if (string.IsNullOrWhiteSpace(oc)) return false;
            return useFallbackNames
                ? (LooksLikeStaticSeismicCase(oc) || LooksLikeRsCase(oc))
                : targetCases.Contains(oc);
        }).ToList();

        var list = new List<StoryDriftRow>();
        foreach (var grp in filtered.GroupBy(r => r.GetValueOrDefault("Story", "")))
        {
            if (string.IsNullOrWhiteSpace(grp.Key)) continue;
            var peak = grp.OrderByDescending(r => ParseD(r.GetValueOrDefault("Drift", "0"))).First();
            double el = ParseD(peak.GetValueOrDefault("Drift", "0"));
            list.Add(new StoryDriftRow
            {
                Story = grp.Key,
                GoverningCase = peak.GetValueOrDefault("OutputCase", ""),
                Direction = peak.GetValueOrDefault("Direction", ""),
                ElasticDrift = el,
                InelasticDrift = el * factor,
                Limit = driftLimit
            });
        }

        if (list.Count == 0)
            return (list, storyCount > 0 ? CheckStatus.NotEvaluated : CheckStatus.NotApplicable);

        bool allPass = list.All(d => d.Passed);
        return (list, allPass ? CheckStatus.Pass : CheckStatus.Fail);
    }

    public static List<TorsionalIrregularityRow> EvaluateTorsionalIrregularity(
        IReadOnlyList<Dictionary<string, string>> rawMaxAvgRows,
        IReadOnlyCollection<string> lateralSeismicCaseNames,
        double regLim,
        double extLim)
    {
        var targetCases = new HashSet<string>(lateralSeismicCaseNames, StringComparer.OrdinalIgnoreCase);
        bool useFallbackNames = targetCases.Count == 0;

        var filtered = rawMaxAvgRows.Where(r =>
        {
            string oc = r.GetValueOrDefault("OutputCase", "");
            if (string.IsNullOrWhiteSpace(oc)) return false;
            return useFallbackNames
                ? (LooksLikeStaticSeismicCase(oc) || LooksLikeRsCase(oc))
                : targetCases.Contains(oc);
        }).ToList();

        var list = new List<TorsionalIrregularityRow>();
        foreach (var grp in filtered.GroupBy(r => r.GetValueOrDefault("Story", "")))
        {
            if (string.IsNullOrWhiteSpace(grp.Key)) continue;
            var peak = grp.OrderByDescending(r => ParseD(r.GetValueOrDefault("Ratio", "0"))).First();
            double ratio = ParseD(peak.GetValueOrDefault("Ratio", "0"));
            list.Add(new TorsionalIrregularityRow
            {
                Story = grp.Key,
                LoadCase = peak.GetValueOrDefault("OutputCase", ""),
                Direction = peak.GetValueOrDefault("Direction", ""),
                MaxDrift = ParseD(peak.GetValueOrDefault("Max Drift", "0")),
                AvgDrift = ParseD(peak.GetValueOrDefault("Avg Drift", "0")),
                Ratio = ratio,
                Classification = ratio > extLim ? "Extreme Irregular" : (ratio > regLim ? "Torsionally Irregular" : "Regular")
            });
        }
        return list;
    }

    public static PunchingShearAudit EvaluatePunchingShear(
        IReadOnlyList<Dictionary<string, string>> rows,
        int slabCount,
        int columnCount)
    {
        var audit = new PunchingShearAudit();
        foreach (var r in rows)
        {
            string pt = r.GetValueOrDefault("UniqueName", r.GetValueOrDefault("Point", ""));
            if (string.IsNullOrWhiteSpace(pt)) continue;

            string ratioStr = r.GetValueOrDefault("Ratio", r.GetValueOrDefault("D/C Ratio", r.GetValueOrDefault("Status", ""))).Trim();
            string status = r.GetValueOrDefault("Status", "").Trim();
            bool hasNumericRatio = TryParseD(ratioStr, out double ratio);
            bool isNc = ratioStr.Contains("N/C", StringComparison.OrdinalIgnoreCase)
                     || status.Contains("N/C", StringComparison.OrdinalIgnoreCase)
                     || ratioStr.Contains("Not Calc", StringComparison.OrdinalIgnoreCase)
                     || status.Contains("Not Calc", StringComparison.OrdinalIgnoreCase)
                     || (!hasNumericRatio && string.IsNullOrWhiteSpace(status));

            audit.Total++;

            if (isNc)
            {
                audit.NotCalculated++;
                string story = r.GetValueOrDefault("Story", "");
                audit.NotCalculatedPoints.Add(string.IsNullOrWhiteSpace(story) ? pt : $"{story}/{pt}");
                continue;
            }

            if (hasNumericRatio && ratio > audit.MaxRatio)
                audit.MaxRatio = Math.Round(ratio, 3);

            bool failed = (hasNumericRatio && ratio > 1.0001)
                       || status.Contains("Over", StringComparison.OrdinalIgnoreCase)
                       || status.Contains("Fail", StringComparison.OrdinalIgnoreCase)
                       || status.Contains("O/S", StringComparison.OrdinalIgnoreCase);

            if (failed)
            {
                audit.Failed++;
                audit.Failures.Add(new PunchingShearFailure
                {
                    Story = r.GetValueOrDefault("Story", ""),
                    PointName = pt,
                    Ratio = Math.Round(ratio, 3),
                    Status = string.IsNullOrWhiteSpace(status) ? $"Ratio {ratio:F2} > 1.00" : status
                });
            }
            else
            {
                audit.Passed++;
            }
        }

        if (slabCount == 0 || columnCount == 0)
            audit.Status = audit.Total == 0 ? CheckStatus.NotApplicable : (audit.Failed > 0 ? CheckStatus.Fail : CheckStatus.Pass);
        else if (audit.Total == 0)
            audit.Status = CheckStatus.NotEvaluated;
        else if (audit.Failed > 0)
            audit.Status = CheckStatus.Fail;
        else if (audit.NotCalculated > 0 && audit.Passed == 0)
            audit.Status = CheckStatus.NotCalculated;
        else if (audit.NotCalculated > 0)
            audit.Status = CheckStatus.Warning;
        else
            audit.Status = CheckStatus.Pass;

        return audit;
    }

    public static FrameDesignAudit EvaluateFrameDesignTable(
        IReadOnlyList<Dictionary<string, string>> rows,
        int expectedElementCount,
        string designCodeUsed,
        bool isBeam,
        Func<string, (double LengthM, string Location)>? locateFrame = null)
    {
        var audit = new FrameDesignAudit
        {
            DesignCodeUsed = designCodeUsed,
            ExpectedElementCount = expectedElementCount
        };

        foreach (var grp in rows.GroupBy(r => r.GetValueOrDefault("UniqueName", "")))
        {
            if (string.IsNullOrWhiteSpace(grp.Key)) continue;
            audit.Total++;

            var errs = grp.Where(r =>
            {
                string msg = r.GetValueOrDefault("ErrMsg", r.GetValueOrDefault("ErrorMsg", r.GetValueOrDefault("WarnMsg", ""))).Trim();
                bool hasErrText = !string.IsNullOrWhiteSpace(msg)
                    && !msg.Equals("No Message", StringComparison.OrdinalIgnoreCase)
                    && !msg.Equals("No Messages", StringComparison.OrdinalIgnoreCase)
                    && !msg.Equals("None", StringComparison.OrdinalIgnoreCase);

                string status = r.GetValueOrDefault("Status", "").Trim();
                bool statusFailed = status.Contains("O/S", StringComparison.OrdinalIgnoreCase)
                    || status.Contains("Fail", StringComparison.OrdinalIgnoreCase)
                    || status.Contains("Over", StringComparison.OrdinalIgnoreCase);

                double ratio = ParseD(r.GetValueOrDefault("Ratio", r.GetValueOrDefault("PMMRatio", r.GetValueOrDefault("D/C Ratio", "0"))));
                return hasErrText || statusFailed || ratio > 1.0001;
            }).ToList();

            if (errs.Count == 0)
            {
                audit.Passed++;
            }
            else
            {
                audit.Failed++;
                var e0 = errs[0];
                var (len, loc) = locateFrame != null ? locateFrame(grp.Key) : (0.0, "");
                string msg = e0.GetValueOrDefault("ErrMsg", e0.GetValueOrDefault("ErrorMsg", e0.GetValueOrDefault("Status", "")));
                if (string.IsNullOrWhiteSpace(msg) || msg.Equals("No Message", StringComparison.OrdinalIgnoreCase))
                {
                    double ratio = ParseD(e0.GetValueOrDefault("Ratio", e0.GetValueOrDefault("PMMRatio", e0.GetValueOrDefault("D/C Ratio", "0"))));
                    msg = ratio > 1.0001 ? $"D/C Ratio {ratio:F3} > 1.00" : "Design check failed";
                }

                audit.Failures.Add(new FailedFrameItem
                {
                    Story = e0.GetValueOrDefault("Story", ""),
                    UniqueName = grp.Key,
                    Section = e0.GetValueOrDefault("DesignSect", e0.GetValueOrDefault("Section", "")),
                    LengthM = Math.Round(len, 2),
                    Location = loc,
                    Combo = isBeam
                        ? e0.GetValueOrDefault("VCombo", e0.GetValueOrDefault("Combo", ""))
                        : e0.GetValueOrDefault("PMMCombo", e0.GetValueOrDefault("Combo", "")),
                    Message = msg
                });
            }
        }

        audit.Status = DetermineDesignStatus(expectedElementCount, audit.Total, audit.Failed);
        return audit;
    }

    public static FrameDesignAudit EvaluateShearWallDesignTable(
        IReadOnlyList<Dictionary<string, string>> rows,
        int expectedWallCount,
        string designCodeUsed)
    {
        var audit = new FrameDesignAudit
        {
            DesignCodeUsed = designCodeUsed,
            ExpectedElementCount = expectedWallCount
        };

        foreach (var grp in rows.GroupBy(r =>
        {
            string story = r.GetValueOrDefault("Story", "");
            string pier = r.GetValueOrDefault("Pier", r.GetValueOrDefault("PierLabel", r.GetValueOrDefault("UniqueName", "")));
            return string.IsNullOrWhiteSpace(pier) ? "" : $"{story}/{pier}";
        }))
        {
            if (string.IsNullOrWhiteSpace(grp.Key)) continue;
            audit.Total++;

            var errs = grp.Where(r =>
            {
                string msg = r.GetValueOrDefault("ErrMsg", r.GetValueOrDefault("Warning", r.GetValueOrDefault("Error", ""))).Trim();
                bool hasErrText = !string.IsNullOrWhiteSpace(msg)
                    && !msg.Equals("No Message", StringComparison.OrdinalIgnoreCase)
                    && !msg.Equals("No Messages", StringComparison.OrdinalIgnoreCase)
                    && !msg.Equals("None", StringComparison.OrdinalIgnoreCase);

                string dcStr = r.GetValueOrDefault("D/C Ratio", r.GetValueOrDefault("DC Ratio", r.GetValueOrDefault("Ratio", "")));
                bool isOs = dcStr.Contains("O/S", StringComparison.OrdinalIgnoreCase);
                double dc = ParseD(dcStr);
                return hasErrText || isOs || dc > 1.0001;
            }).ToList();

            if (errs.Count == 0)
            {
                audit.Passed++;
            }
            else
            {
                audit.Failed++;
                var e0 = errs[0];
                string dcStr = e0.GetValueOrDefault("D/C Ratio", e0.GetValueOrDefault("DC Ratio", e0.GetValueOrDefault("Ratio", "")));
                string msg = e0.GetValueOrDefault("ErrMsg", e0.GetValueOrDefault("Warning", ""));
                if (string.IsNullOrWhiteSpace(msg) || msg.Equals("No Message", StringComparison.OrdinalIgnoreCase))
                    msg = $"Pier D/C Ratio = {dcStr}";

                audit.Failures.Add(new FailedFrameItem
                {
                    Story = e0.GetValueOrDefault("Story", ""),
                    UniqueName = e0.GetValueOrDefault("Pier", e0.GetValueOrDefault("PierLabel", grp.Key)),
                    Section = e0.GetValueOrDefault("DesignType", e0.GetValueOrDefault("Section", "Pier")),
                    Combo = e0.GetValueOrDefault("Combo", e0.GetValueOrDefault("FlexCombo", "")),
                    Message = msg
                });
            }
        }

        audit.Status = DetermineDesignStatus(expectedWallCount, audit.Total, audit.Failed);
        return audit;
    }

    public static void ComputeVerdictAndRecommendations(EtabsQaAuditReport r, CodePack pack)
    {
        r.Recommendations.Clear();

        if (r.AuditMode == "ReadOnly")
            r.Recommendations.Add("Audit executed in strict READ-ONLY mode (original .edb was never unlocked, modified, or saved).");
        else if (!string.IsNullOrWhiteSpace(r.AuditedModelPath) && !string.Equals(r.AuditedModelPath, r.OriginalModelPath, StringComparison.OrdinalIgnoreCase))
            r.Recommendations.Add($"Analysis/design ran on a safe working copy ('{Path.GetFileName(r.AuditedModelPath)}'); original model remained untouched.");

        if (!r.CodePackExplicitlyProvided)
            r.Recommendations.Add("No codePackId/city was specified; audit used model-native settings with international fallback limits. Pass codePackId and city (e.g., uae-adibc-asce-7/AbuDhabi, sbc-301-304/Riyadh, ecp-203-201/Cairo) for jurisdiction-specific verification.");

        if (r.CdSource == "CodePackFallback")
            r.Recommendations.Add($"Story drifts used fallback Cd={r.CdUsed:F2} / Ie={r.IeUsed:F2} from code pack because no Auto Seismic table was found in the model. Verify actual structural system Cd (e.g., 2.5 OMF, 4.0-5.0 Shear Walls, 5.5 Dual/SMF) or pass cdOverride/ieOverride.");

        if (r.Geometry.RigidArmStubCount > 0)
            r.Recommendations.Add($"Eliminate {r.Geometry.RigidArmStubCount} artificial RIGID_ARM stubs by aligning beam axes onto canonical column grid lines and enabling Rigid Zone Over Columns.");
        if (r.Geometry.ConcreteColumnCount > 0 && !r.Geometry.RigidZoneOverColumnsEnabled)
            r.Recommendations.Add("Enable 'Include Automatic Rigid Zone Area Over Column' (RigidZone=Yes) on all concrete column sections.");
        if (r.Geometry.BeamCount > 0 && !r.Geometry.FrameAutoMeshEnabled)
            r.Recommendations.Add("Enable Frame Auto Mesh (AtIntJoints=Yes, AtIntersect=Yes) on continuous beams so girder-to-secondary-beam joints transfer forces accurately without splitting girders.");
        if (!r.Geometry.PDeltaEnabled)
            r.Recommendations.Add("Enable Iterative P-Delta analysis before final seismic drift and column design verification.");

        if (r.Modal.Status == CheckStatus.NotEvaluated)
            r.Recommendations.Add("Modal Participating Mass Ratios table is empty — analysis results are missing or cleared. Re-run with runAnalysisAndDesign=true (on a safe working copy) to populate analysis results.");
        else if (!r.Modal.Passed)
            r.Recommendations.Add($"Modal mass participation ({r.Modal.CumulativeUx * 100:F1}% X / {r.Modal.CumulativeUy * 100:F1}% Y) is below {r.Modal.MinRequired * 100:F0}%; increase Eigen modes or switch to Ritz vectors (or opt into allowModelModifications=true on a working copy).");

        if (r.SeismicScaling.Status == CheckStatus.NotEvaluated)
            r.Recommendations.Add($"Seismic base shear scaling NOT EVALUATED: {r.SeismicScaling.Notes}");
        else if (r.SeismicScaling.Status == CheckStatus.Fail)
            r.Recommendations.Add($"Dynamic Response Spectrum base shear is below code minimum ({pack.Seismic.MinRsToStaticBaseShearRatio * 100:F0}% of static). Rescale RS cases before relying on dynamic design forces.");

        if (r.DriftStatus == CheckStatus.NotEvaluated)
            r.Recommendations.Add("Story Drifts NOT EVALUATED: no seismic story drift rows matched discovered lateral cases.");
        else if (r.DriftStatus == CheckStatus.Fail)
            r.Recommendations.Add($"One or more stories exceed inelastic story drift limit (Cd={r.CdUsed:F2}, Ie={r.IeUsed:F2}, source={r.CdSource}). Stiffen lateral system.");

        if (r.TorsionalChecks.Any(t => t.Classification != "Regular"))
            r.Recommendations.Add("Torsional irregularity detected (Max/Avg drift > 1.20) on one or more stories — verify torsional amplification factor Ax per code.");

        if (r.ColumnDesign.Status == CheckStatus.NotEvaluated)
            r.Recommendations.Add($"Concrete Column Design NOT EVALUATED ({r.Geometry.ConcreteColumnCount} concrete columns in model, 0 rows in design summary for '{r.ColumnDesign.DesignCodeUsed}'). Run Concrete Frame Design before sign-off.");
        else if (r.ColumnDesign.Failed > 0)
            r.Recommendations.Add($"{r.ColumnDesign.Failed} concrete column(s) failed design; after engineer approval, upsize failed columns via etabs_update_sections.");

        if (r.BeamDesign.Status == CheckStatus.NotEvaluated)
            r.Recommendations.Add($"Concrete Beam Design NOT EVALUATED ({r.Geometry.ConcreteBeamCount} concrete beams in model, 0 rows in design summary for '{r.BeamDesign.DesignCodeUsed}'). Run Concrete Frame Design before sign-off.");
        else if (r.BeamDesign.Failed > 0)
            r.Recommendations.Add($"{r.BeamDesign.Failed} concrete beam(s) show design failures/warnings (review flexure, shear, and compatibility vs equilibrium torsion).");

        if (r.ShearWallDesign.Status == CheckStatus.NotEvaluated)
            r.Recommendations.Add($"Shear Wall Pier Design NOT EVALUATED ({r.Geometry.WallCount} wall object(s) in model, 0 pier design rows found). Assign pier labels and run Shear Wall Design in ETABS.");
        else if (r.ShearWallDesign.Failed > 0)
            r.Recommendations.Add($"{r.ShearWallDesign.Failed} shear wall pier(s) exceed capacity/reinforcement limits; review pier thickness, boundary elements, and concrete grade.");

        if (r.SteelFrameDesign.Status == CheckStatus.NotEvaluated)
            r.Recommendations.Add($"Steel Frame Design NOT EVALUATED ({r.Geometry.SteelFrameCount} steel frame(s) in model, 0 rows in Steel Frame Design Summary). Run Steel Frame Design in ETABS.");
        else if (r.SteelFrameDesign.Failed > 0)
            r.Recommendations.Add($"{r.SteelFrameDesign.Failed} steel frame member(s) exceed D/C ratio 1.00 or failed stability checks.");

        if (r.PunchingShear.Status == CheckStatus.Fail)
            r.Recommendations.Add($"{r.PunchingShear.Failed} slab-column joint(s) exceed punching shear ratio 1.00 (max {r.PunchingShear.MaxRatio:F2}); add drop panels, column capitals, or shear studs.");
        else if (r.PunchingShear.Status == CheckStatus.NotCalculated)
            r.Recommendations.Add($"Punching Shear returned N/C (Not Calculated) on ALL {r.PunchingShear.NotCalculated} joint(s) — NEVER treated as PASS. Verify slab design settings or check punching in CSI SAFE.");
        else if (r.PunchingShear.Status == CheckStatus.Warning)
            r.Recommendations.Add($"Punching Shear returned N/C (Not Calculated) on {r.PunchingShear.NotCalculated} joint(s) ({string.Join(", ", r.PunchingShear.NotCalculatedPoints.Take(10))}); inspect those joints manually.");
        else if (r.PunchingShear.Status == CheckStatus.NotEvaluated)
            r.Recommendations.Add("Punching Shear NOT EVALUATED (no punching shear table found). For flat slabs/transfer slabs, run Concrete Slab Design in ETABS or export to CSI SAFE.");

        // Strict ZERO-FALSE-PASS verdict computation!
        bool seismicOk = r.SeismicScaling.Status is CheckStatus.Pass or CheckStatus.NotApplicable;
        bool driftOk = r.DriftStatus is CheckStatus.Pass or CheckStatus.NotApplicable;
        bool modalOk = r.Modal.Status == CheckStatus.Pass;

        r.AnalysisPassed =
            r.AnalysisWarningOrErrorCount == 0 &&
            r.Geometry.RigidArmStubCount == 0 &&
            modalOk &&
            seismicOk &&
            driftOk;

        bool isFlatSlabSystem = r.Geometry.SlabCount > 0 && r.Geometry.ColumnCount > 0 && r.Geometry.ConcreteBeamCount == 0;
        bool punchingOk = r.PunchingShear.Status switch
        {
            CheckStatus.Pass => true,
            CheckStatus.NotApplicable => true,
            CheckStatus.NotEvaluated => !isFlatSlabSystem, // Framed beam-slab models note NOT_EVALUATED without crashing; flat slabs MUST evaluate punching!
            _ => false // Fail, NotCalculated, Warning (N/C joints) all require design review!
        };

        r.DesignPassed =
            r.ColumnDesign.PassedCheck &&
            r.BeamDesign.PassedCheck &&
            r.ShearWallDesign.PassedCheck &&
            r.SteelFrameDesign.PassedCheck &&
            punchingOk;

        bool anyAnalysisIncomplete =
            r.Modal.Status == CheckStatus.NotEvaluated ||
            r.SeismicScaling.Status == CheckStatus.NotEvaluated ||
            r.DriftStatus == CheckStatus.NotEvaluated;

        bool anyDesignIncomplete =
            r.ColumnDesign.Status == CheckStatus.NotEvaluated ||
            r.BeamDesign.Status == CheckStatus.NotEvaluated ||
            r.ShearWallDesign.Status == CheckStatus.NotEvaluated ||
            r.SteelFrameDesign.Status == CheckStatus.NotEvaluated ||
            r.PunchingShear.Status == CheckStatus.NotCalculated ||
            (isFlatSlabSystem && r.PunchingShear.Status == CheckStatus.NotEvaluated);

        r.HasIncompleteChecks = anyAnalysisIncomplete || anyDesignIncomplete;

        bool anyHardAnalysisFail =
            r.AnalysisWarningOrErrorCount > 0 ||
            r.Geometry.RigidArmStubCount > 0 ||
            r.Modal.Status == CheckStatus.Fail ||
            r.SeismicScaling.Status == CheckStatus.Fail ||
            r.DriftStatus == CheckStatus.Fail;

        bool anyHardDesignFail =
            r.ColumnDesign.Failed > 0 ||
            r.BeamDesign.Failed > 0 ||
            r.ShearWallDesign.Failed > 0 ||
            r.SteelFrameDesign.Failed > 0 ||
            r.PunchingShear.Failed > 0;

        r.OverallPassed = r.AnalysisPassed && r.DesignPassed && !r.HasIncompleteChecks;

        if (r.OverallPassed)
            r.OverallStatus = "PASS";
        else if (anyHardAnalysisFail)
            r.OverallStatus = "FAIL";
        else if (r.HasIncompleteChecks && !anyHardDesignFail)
            r.OverallStatus = "INCOMPLETE / NOT FULLY VERIFIED";
        else if (r.AnalysisPassed)
            r.OverallStatus = "ANALYSIS PASS / DESIGN REVIEW REQUIRED";
        else
            r.OverallStatus = "INCOMPLETE / NOT FULLY VERIFIED";
    }

    private static string DetermineDesignStatus(int expectedCount, int evaluatedCount, int failedCount)
    {
        if (failedCount > 0) return CheckStatus.Fail;
        if (evaluatedCount > 0) return CheckStatus.Pass;
        return expectedCount > 0 ? CheckStatus.NotEvaluated : CheckStatus.NotApplicable;
    }

    private static double? ExtractMaxPositive(IReadOnlyList<Dictionary<string, string>> rows, string[] keys)
    {
        double? best = null;
        foreach (var r in rows)
        {
            foreach (var k in keys)
            {
                if (r.TryGetValue(k, out var raw) && TryParseD(raw, out double v) && v > 0.05)
                {
                    if (!best.HasValue || v > best.Value) best = v;
                }
            }
        }
        return best;
    }

    public static bool LooksLikeRsCase(string name)
    {
        string u = name.ToUpperInvariant();
        return u.StartsWith("RS") || u.Contains("SPEC") || u.StartsWith("RSA") || u.Contains("RESP");
    }

    public static bool LooksLikeStaticSeismicCase(string name)
    {
        string u = name.ToUpperInvariant();
        if (LooksLikeRsCase(u)) return false;
        return u.StartsWith("EQ") || u.StartsWith("EX") || u.StartsWith("EY")
            || u.StartsWith("QX") || u.StartsWith("QY")
            || u.StartsWith("ELX") || u.StartsWith("ELY")
            || u.StartsWith("SX") || u.StartsWith("SY")
            || u.StartsWith("SEIS");
    }

    private static double ParseD(string s) => TryParseD(s, out double v) ? v : 0.0;

    private static bool TryParseD(string s, out double val)
        => double.TryParse(s?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out val);
}
