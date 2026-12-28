using System.Globalization;
using ETABSv1;
using EtabsAiStudio.Core.Codes;
using EtabsAiStudio.Core.Models;
using EtabsAiStudio.Core.Replay;

namespace EtabsAiStudio.Etabs;

public sealed class CodeApplyResult
{
    public string CodePackId { get; set; } = "";
    public string City { get; set; } = "";
    public int SlabsLoaded { get; set; }
    public int WallLoadSegmentsApplied { get; set; }
    public int UlsCombosCreated { get; set; }
    public int ServiceCombosCreated { get; set; }
    public bool PDeltaConfigured { get; set; }
    public bool DualEccentricitySeismic { get; set; }
    public List<string> Warnings { get; set; } = new();
}

/// <summary>
/// Applies modular building code packs (SBC 301/304, ACI 318-19 / ASCE 7, ECP 203/201):
/// per-story gravity loads, full & partial exterior wall loads, Mass Source, P-Delta,
/// Auto Seismic (+/-Eccentricity EQX/EQX_M/EQY/EQY_M), Response Spectrum (RS_X/RS_Y),
/// Modal (64 modes), Auto Wind (WIND_X/WIND_Y), Concrete Design Preferences, and
/// code-pack-driven ULS/SLS/Envelope Load Combinations.
/// </summary>
public static class EtabsCodeApplier
{
    public static CodeApplyResult Apply(
        EtabsSession session,
        StructuralModelSpec spec,
        CodePack pack,
        string? cityOverride = null,
        string? savePath = null,
        EventLogWriter? ev = null)
    {
        var sap = session.SapModel;
        if (sap.GetModelIsLocked()) sap.SetModelIsLocked(false);
        sap.SetPresentUnits(eUnits.kN_m_C);

        string city = string.IsNullOrWhiteSpace(cityOverride) ? spec.City : cityOverride;
        var hazard = CodePackRepository.ResolveCity(pack, city);
        var cb = pack.Combos ?? new LoadComboFactors();
        var res = new CodeApplyResult { CodePackId = pack.Id, City = city };
        void WarnIf(int ret, string ctx) { if (ret != 0) res.Warnings.Add($"[ret={ret}] {ctx}"); }
        ev?.PhaseStart($"Code Loads & Combos ({pack.Id} / {city})", "CODE-ENG", "ALL");

        // 1. Load Patterns
        int nLP = 0; string[] lpNames = Array.Empty<string>();
        sap.LoadPatterns.GetNameList(ref nLP, ref lpNames);
        string deadPat = lpNames.FirstOrDefault(x => x.Equals("Dead", StringComparison.OrdinalIgnoreCase)) ?? "Dead";
        string livePat = lpNames.FirstOrDefault(x => x.Equals("Live", StringComparison.OrdinalIgnoreCase)) ?? "Live";
        if (!lpNames.Contains(deadPat, StringComparer.OrdinalIgnoreCase))
            WarnIf(sap.LoadPatterns.Add(deadPat, eLoadPatternType.Dead, 1.0, true), "Add Dead");
        if (!lpNames.Contains(livePat, StringComparer.OrdinalIgnoreCase))
            WarnIf(sap.LoadPatterns.Add(livePat, eLoadPatternType.Live, 0.0, true), "Add Live");

        var extraPatList = new List<(string Name, eLoadPatternType Type)>
        {
            ("SDL_FC", eLoadPatternType.SuperDead),
            ("SDL_PART", eLoadPatternType.SuperDead),
            ("SDL_WALL", eLoadPatternType.SuperDead),
            ("L_ROOF", eLoadPatternType.Rooflive),
            ("EQX", eLoadPatternType.Quake),
            ("EQY", eLoadPatternType.Quake),
            ("WIND_X", eLoadPatternType.Wind),
            ("WIND_Y", eLoadPatternType.Wind),
        };
        if (cb.IncludeEccentricityMinus)
        {
            extraPatList.Add(("EQX_M", eLoadPatternType.Quake));
            extraPatList.Add(("EQY_M", eLoadPatternType.Quake));
        }
        foreach (var (name, type) in extraPatList)
        {
            if (!lpNames.Contains(name, StringComparer.OrdinalIgnoreCase))
                WarnIf(sap.LoadPatterns.Add(name, type, 0.0, true), $"Add LP {name}");
        }

        // 2. Gravity Slab Area Loads (Dir=10 Gravity, respecting per-story custom overrides!)
        foreach (var st in spec.Stories)
        {
            double fc = st.FloorCoverKnM2 ?? pack.Gravity.FloorCoverKnM2;
            double part = st.PartitionsKnM2 ?? pack.Gravity.PartitionsKnM2;
            double live = st.LiveLoadKnM2 ?? pack.Gravity.ResidentialLiveKnM2;
            foreach (var sl in st.Slabs)
            {
                WarnIf(sap.AreaObj.SetLoadUniform(sl.Id, "SDL_FC", fc, 10, true, "Global", eItemType.Objects), $"FC {sl.Id}");
                if (st.IsRoof)
                {
                    WarnIf(sap.AreaObj.SetLoadUniform(sl.Id, "L_ROOF", st.LiveLoadKnM2 ?? pack.Gravity.RoofLiveKnM2, 10, true, "Global", eItemType.Objects), $"LR {sl.Id}");
                }
                else
                {
                    WarnIf(sap.AreaObj.SetLoadUniform(sl.Id, "SDL_PART", part, 10, true, "Global", eItemType.Objects), $"PART {sl.Id}");
                    WarnIf(sap.AreaObj.SetLoadUniform(sl.Id, livePat, live, 10, true, "Global", eItemType.Objects), $"LIVE {sl.Id}");
                }
                res.SlabsLoaded++;
            }

            // 3. Exterior Wall & Parapet Line Loads (exact full & partial intervals)
            foreach (var bm in st.Beams)
            {
                for (int k = 0; k < bm.WallLoads.Count; k++)
                {
                    var wl = bm.WallLoads[k];
                    bool replace = k == 0;
                    WarnIf(sap.FrameObj.SetLoadDistributed(bm.Id, "SDL_WALL", 1, 10, wl.RelStart, wl.RelEnd, wl.LoadKnPerM, wl.LoadKnPerM, "Global", true, replace, eItemType.Objects), $"Wall {bm.Id}");
                    res.WallLoadSegmentsApplied++;
                }
            }
        }

        // 4. Mass Source
        string[] msFields = ["Name", "IsDefault", "IncLateral", "IncVertical", "LumpMass", "SourceSelf", "SourceAdded", "SourceLoads", "MoveMass", "RatioX", "RatioY", "LoadPattern", "Multiplier", "GUID"];
        (string Pat, string Mult)[] msPats =
        [
            (deadPat, F(pack.MassSource.DeadFactor)),
            ("SDL_FC", F(pack.MassSource.SuperDeadFactor)),
            ("SDL_PART", F(pack.MassSource.SuperDeadFactor)),
            ("SDL_WALL", F(pack.MassSource.SuperDeadFactor)),
            (livePat, F(pack.MassSource.LiveFactor)),
        ];
        var msRows = new List<string>();
        for (int i = 0; i < msPats.Length; i++)
        {
            if (i == 0) msRows.AddRange(["MsSrc1", "Yes", "Yes", "No", "Yes", "No", "No", "Yes", "No", "", "", msPats[i].Pat, msPats[i].Mult, ""]);
            else msRows.AddRange(["MsSrc1", "", "", "", "", "", "", "", "", "", "", msPats[i].Pat, msPats[i].Mult, ""]);
        }
        var (mf, me, _, mlog) = EtabsSession.ApplyTableArray(sap, "Mass Source Definition", msFields, msPats.Length, msRows.ToArray());
        if (mf > 0 || me > 0) res.Warnings.Add($"MassSource error: {mlog}");

        // 4B. P-Delta Iterative Based on Loads (exact ETABS 20-23 key: "P-Delta Option Definition")
        if (pack.EnablePDelta)
        {
            string[] pdFields = ["LoadPattern", "ScaleFactor", "RelConTol", "AutoMethod"];
            var pdRows = new List<string>
            {
                deadPat,    F(cb.SeisDeadBase), "0.001", "Iterative - Based on Loads",
                "SDL_FC",   F(cb.SeisDeadBase), "",      "",
                "SDL_PART", F(cb.SeisDeadBase), "",      "",
                "SDL_WALL", F(cb.SeisDeadBase), "",      "",
                livePat,    F(cb.SeisLive),     "",      ""
            };
            var (pdf, pde, _, pdlog) = EtabsSession.ApplyTableArray(sap, "P-Delta Option Definition", pdFields, 5, pdRows.ToArray());
            if (pdf == 0 && pde == 0) res.PDeltaConfigured = true;
            else res.Warnings.Add($"P-Delta table note: {pdlog}");
        }

        // 5. Auto Seismic EQX/EQY (+Ecc) & optional EQX_M/EQY_M (-Ecc) via DatabaseTables (works cleanly in ETABS 20-23!)
        string topStory = spec.Stories[^1].Name;
        string botWindStory = spec.Stories.First().Name;
        string[] eqFields = ["Name", "IsAuto", "XDir", "XDirPlusE", "XDirMinusE", "YDir", "YDirPlusE", "YDirMinusE", "EccRatio", "TopStory", "BotStory", "PeriodType", "CtAndX", "UserT", "Ss", "S1", "TL", "SiteClass", "R", "Omega", "Cd", "I"];
        var eqRowList = new List<string>
        {
            "EQX", "No", "No", "Yes", "No", "No", "No", "No", F(pack.Seismic.Eccentricity), topStory, "Base", "Program Calculated", pack.Seismic.CtAndX, "", F(hazard.Ss), F(hazard.S1), F(hazard.TL), hazard.SiteClass, F(pack.Seismic.R), F(pack.Seismic.Omega0), F(pack.Seismic.Cd), F(pack.Seismic.ImportanceIe),
            "EQY", "No", "No", "No", "No", "No", "Yes", "No", F(pack.Seismic.Eccentricity), topStory, "Base", "Program Calculated", pack.Seismic.CtAndX, "", F(hazard.Ss), F(hazard.S1), F(hazard.TL), hazard.SiteClass, F(pack.Seismic.R), F(pack.Seismic.Omega0), F(pack.Seismic.Cd), F(pack.Seismic.ImportanceIe),
        };
        int eqCount = 2;
        if (cb.IncludeEccentricityMinus)
        {
            eqRowList.AddRange(["EQX_M", "No", "No", "No", "Yes", "No", "No", "No", F(pack.Seismic.Eccentricity), topStory, "Base", "Program Calculated", pack.Seismic.CtAndX, "", F(hazard.Ss), F(hazard.S1), F(hazard.TL), hazard.SiteClass, F(pack.Seismic.R), F(pack.Seismic.Omega0), F(pack.Seismic.Cd), F(pack.Seismic.ImportanceIe)]);
            eqRowList.AddRange(["EQY_M", "No", "No", "No", "No", "No", "No", "Yes", F(pack.Seismic.Eccentricity), topStory, "Base", "Program Calculated", pack.Seismic.CtAndX, "", F(hazard.Ss), F(hazard.S1), F(hazard.TL), hazard.SiteClass, F(pack.Seismic.R), F(pack.Seismic.Omega0), F(pack.Seismic.Cd), F(pack.Seismic.ImportanceIe)]);
            eqCount = 4;
            res.DualEccentricitySeismic = true;
        }
        string autoSeisTable = $"Load Pattern Definitions - Auto Seismic - {pack.EtabsAutoSeismicCode}";
        var (ef, ee, _, elog) = EtabsSession.ApplyTableArray(sap, autoSeisTable, eqFields, eqCount, eqRowList.ToArray());
        if ((ef > 0 || ee > 0) && !pack.EtabsAutoSeismicCode.Equals("ASCE 7-16", StringComparison.OrdinalIgnoreCase))
        {
            res.Warnings.Add($"AutoSeismic table '{autoSeisTable}' unavailable on this ETABS version ({elog}); falling back to ASCE 7-16.");
            (ef, ee, _, elog) = EtabsSession.ApplyTableArray(sap, "Load Pattern Definitions - Auto Seismic - ASCE 7-16", eqFields, eqCount, eqRowList.ToArray());
        }
        if (ef > 0 || ee > 0) res.Warnings.Add($"AutoSeismic error: {elog}");

        // 6. Response Spectrum Function + Modal (64 modes) + RS_X & RS_Y
        string rsFuncName = $"RS_{pack.Id}_{city}".ToUpperInvariant().Replace("-", "_");
        string[] rsFields = ["Name", "Ss", "S1", "TL", "SiteClass", "Fa", "Fv", "DampRatio"];
        string[] rsData = [rsFuncName, F(hazard.Ss), F(hazard.S1), F(hazard.TL), hazard.SiteClass, "", "", F(pack.Seismic.DampingRatio)];
        string rsTable = pack.EtabsAutoSeismicCode.Equals("ASCE 7-22", StringComparison.OrdinalIgnoreCase)
            ? "Functions - Response Spectrum - ASCE7-22"
            : "Functions - Response Spectrum - ASCE7-16";
        var (rsf, rse, _, _) = EtabsSession.ApplyTableArray(sap, rsTable, rsFields, 1, rsData);
        if ((rsf > 0 || rse > 0) && rsTable != "Functions - Response Spectrum - ASCE7-16")
            EtabsSession.ApplyTableArray(sap, "Functions - Response Spectrum - ASCE7-16", rsFields, 1, rsData);

        WarnIf(sap.LoadCases.ModalEigen.SetCase("Modal"), "Modal SetCase");
        WarnIf(sap.LoadCases.ModalEigen.SetNumberModes("Modal", 64, 12), "Modal SetNumberModes(64)");

        double sfInit = 9.80665 * pack.Seismic.ImportanceIe / pack.Seismic.R;
        SetupRsCase(sap, "RS_X", "U1", rsFuncName, sfInit, pack.Seismic.Eccentricity, WarnIf);
        SetupRsCase(sap, "RS_Y", "U2", rsFuncName, sfInit, pack.Seismic.Eccentricity, WarnIf);

        // 7. Auto Wind
        string[] wFields = ["Name", "IsAuto", "Exposure", "TopStory", "BotStory", "Parapet", "ParapetHt", "UserCp", "UserCpw", "UserCpl", "ASCECase", "e1", "e2", "WindSpeed", "ExpType", "GrdElevFact", "kzt", "GustFact", "Kd", "SolidGross", "Set", "WidthType", "Angle"];
        string[] wRows =
        [
            "WIND_X", "No", "Diaphragms", topStory, botWindStory, "Yes", "1.2", "No", "", "", "1", "0.15", "0.15", F(hazard.WindSpeedMph), hazard.WindExposure, "1", "1", "0.85", "0.85", "", "1", "Auto", "0",
            "WIND_Y", "No", "Diaphragms", topStory, botWindStory, "Yes", "1.2", "No", "", "", "1", "0.15", "0.15", F(hazard.WindSpeedMph), hazard.WindExposure, "1", "1", "0.85", "0.85", "", "1", "Auto", "90",
        ];
        string autoWindTable = $"Load Pattern Definitions - Auto Wind - {pack.EtabsAutoWindCode}";
        var (wf, we, _, _) = EtabsSession.ApplyTableArray(sap, autoWindTable, wFields, 2, wRows);
        if ((wf > 0 || we > 0) && !pack.EtabsAutoWindCode.Equals("ASCE 7-16", StringComparison.OrdinalIgnoreCase))
            EtabsSession.ApplyTableArray(sap, "Load Pattern Definitions - Auto Wind - ASCE 7-16", wFields, 2, wRows);

        // 8. Concrete Design Code & Preferences
        WarnIf(sap.DesignConcrete.SetCode(pack.EtabsConcreteDesignCode), $"DesignConcrete.SetCode({pack.EtabsConcreteDesignCode})");
        double sds = (2.0 / 3.0) * hazard.Fa * hazard.Ss;
        string dpTable = $"Concrete Frame Design Preferences - {pack.EtabsConcreteDesignCode}";
        string[] dpFields = ["MultiMethod", "NumCurves", "NumPoints", "MinEcc", "Design4BCCR", "IgnorePu", "SDC", "Omega0", "Rho", "Sds", "PhiTen", "PhiCompTied", "PhiCompSpir", "PhiShrTor", "PhiShrSeis", "PhiShrJnt", "PatLLF", "DCLimit"];
        string[] dpData = ["Step-by-Step - All", "24", "11", "Yes", "Yes", "Yes", hazard.Sdc, F(pack.Seismic.Omega0), F(pack.Seismic.Rho), F(sds), "0.9", "0.65", "0.75", "0.75", "0.6", "0.85", "0.75", "1"];
        EtabsSession.ApplyTableArray(sap, dpTable, dpFields, 1, dpData);

        // 9. Code-Pack-Driven Load Combinations (SBC 301 / ASCE 7 / ECP 203 ULS + Service + Envelope)
        double evVal = Math.Round(cb.SeisVerticalEvFactor * sds, 3);
        double dSeisPlus = Math.Round(cb.SeisDeadBase + evVal, 3);
        double dSeisMinus = Math.Round(cb.SeisDeadMin - evVal, 3);

        var ulsNames = new List<string>();
        void AddCombo(string name, params (string CaseName, double Sf)[] items)
        {
            sap.RespCombo.Add(name, 0);
            foreach (var (cn, sf) in items)
            {
                eCNameType ct = eCNameType.LoadCase;
                sap.RespCombo.SetCaseList(name, ref ct, cn, sf);
            }
        }
        (string, double)[] Dead(double f) => [(deadPat, f), ("SDL_FC", f), ("SDL_PART", f), ("SDL_WALL", f)];

        AddCombo("ULS_1_DEAD", Dead(cb.DeadOnly)); ulsNames.Add("ULS_1_DEAD");
        AddCombo("ULS_2_GRAV", [.. Dead(cb.UlsDead), (livePat, cb.UlsLive), ("L_ROOF", cb.UlsRoofLiveCompanion)]); ulsNames.Add("ULS_2_GRAV");
        AddCombo("ULS_3_ROOF", [.. Dead(cb.UlsDead), (livePat, cb.UlsRoofLiveCompanion), ("L_ROOF", cb.UlsRoofLive)]); ulsNames.Add("ULS_3_ROOF");

        foreach (var (n, w, s) in new[] { ("ULS_W1_XP", "WIND_X", 1.0), ("ULS_W1_XM", "WIND_X", -1.0), ("ULS_W2_YP", "WIND_Y", 1.0), ("ULS_W2_YM", "WIND_Y", -1.0) })
        { AddCombo(n, [.. Dead(cb.WindDead), (livePat, cb.WindLive), ("L_ROOF", cb.UlsRoofLiveCompanion), (w, s)]); ulsNames.Add(n); }
        foreach (var (n, w, s) in new[] { ("ULS_W3_XP", "WIND_X", 1.0), ("ULS_W3_XM", "WIND_X", -1.0), ("ULS_W4_YP", "WIND_Y", 1.0), ("ULS_W4_YM", "WIND_Y", -1.0) })
        { AddCombo(n, [.. Dead(cb.WindDeadMin), (w, s)]); ulsNames.Add(n); }

        var eqPairs = new List<(string Name, string Pat, double Sign)>
        {
            ("ULS_E1_XP", "EQX", 1.0), ("ULS_E1_XM", "EQX", -1.0),
            ("ULS_E2_YP", "EQY", 1.0), ("ULS_E2_YM", "EQY", -1.0),
        };
        if (cb.IncludeEccentricityMinus)
        {
            eqPairs.AddRange([
                ("ULS_E1M_XP", "EQX_M", 1.0), ("ULS_E1M_XM", "EQX_M", -1.0),
                ("ULS_E2M_YP", "EQY_M", 1.0), ("ULS_E2M_YM", "EQY_M", -1.0),
            ]);
        }
        foreach (var (n, q, s) in eqPairs)
        {
            AddCombo(n, [.. Dead(dSeisPlus), (livePat, cb.SeisLive), (q, s)]); ulsNames.Add(n);
            string nMin = n.Replace("ULS_E1", "ULS_E3").Replace("ULS_E2", "ULS_E4");
            AddCombo(nMin, [.. Dead(dSeisMinus), (q, s)]); ulsNames.Add(nMin);
        }

        AddCombo("ULS_RS1_X", [.. Dead(dSeisPlus), (livePat, cb.SeisLive), ("RS_X", 1.0), ("RS_Y", 0.3)]); ulsNames.Add("ULS_RS1_X");
        AddCombo("ULS_RS2_Y", [.. Dead(dSeisPlus), (livePat, cb.SeisLive), ("RS_X", 0.3), ("RS_Y", 1.0)]); ulsNames.Add("ULS_RS2_Y");
        AddCombo("ULS_RS3_X", [.. Dead(dSeisMinus), ("RS_X", 1.0), ("RS_Y", 0.3)]); ulsNames.Add("ULS_RS3_X");
        AddCombo("ULS_RS4_Y", [.. Dead(dSeisMinus), ("RS_X", 0.3), ("RS_Y", 1.0)]); ulsNames.Add("ULS_RS4_Y");

        // Serviceability Combos
        AddCombo("SERV_D", Dead(1.0));
        AddCombo("SERV_DL", [.. Dead(1.0), (livePat, 1.0), ("L_ROOF", 1.0)]);
        AddCombo("SERV_EX", [.. Dead(1.0), ("EQX", 0.7)]);
        AddCombo("SERV_EY", [.. Dead(1.0), ("EQY", 0.7)]);
        AddCombo("SERV_WX", [.. Dead(1.0), (livePat, 0.75), ("L_ROOF", 0.75), ("WIND_X", 0.45)]);
        AddCombo("SERV_WY", [.. Dead(1.0), (livePat, 0.75), ("L_ROOF", 0.75), ("WIND_Y", 0.45)]);

        // Envelope & Design Strength Combos
        sap.RespCombo.Add("ENV_ULS", 1);
        foreach (var un in ulsNames)
        {
            eCNameType ct = eCNameType.LoadCombo;
            sap.RespCombo.SetCaseList("ENV_ULS", ref ct, un, 1.0);
            sap.DesignConcrete.SetComboStrength(un, true);
        }

        res.UlsCombosCreated = ulsNames.Count;
        res.ServiceCombosCreated = 6;

        if (!string.IsNullOrWhiteSpace(savePath))
            WarnIf(sap.File.Save(Path.GetFullPath(savePath)), $"Save({savePath})");

        ev?.Chat("CODE-ENG", "QA-AUDIT", $"{pack.Id} ({city}): {res.SlabsLoaded} slabs, {res.WallLoadSegmentsApplied} wall loads, P-Delta={(res.PDeltaConfigured ? "ON" : "OFF")}, ±Ecc seismic, {res.UlsCombosCreated} ULS + 6 SLS combos");
        ev?.PhaseEnd();
        return res;
    }

    private static void SetupRsCase(cSapModel sap, string caseName, string dir, string funcName, double sf, double ecc, Action<int, string> warn)
    {
        warn(sap.LoadCases.ResponseSpectrum.SetCase(caseName), $"RS SetCase {caseName}");
        warn(sap.LoadCases.ResponseSpectrum.SetModalCase(caseName, "Modal"), $"RS Modal {caseName}");
        warn(sap.LoadCases.ResponseSpectrum.SetEccentricity(caseName, ecc), $"RS Ecc {caseName}");
        string[] ln = [dir]; string[] fn = [funcName]; double[] sfa = [sf]; string[] cs = ["Global"]; double[] ang = [0.0];
        warn(sap.LoadCases.ResponseSpectrum.SetLoads(caseName, 1, ref ln, ref fn, ref sfa, ref cs, ref ang), $"RS SetLoads {caseName}");
    }

    private static string F(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);
}
