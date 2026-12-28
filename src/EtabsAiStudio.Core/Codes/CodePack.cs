using System.Text.Json;

namespace EtabsAiStudio.Core.Codes;

public sealed class CodePack
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Country { get; set; } = "";
    public string EtabsConcreteDesignCode { get; set; } = "ACI 318-14";
    public string EtabsAutoSeismicCode { get; set; } = "ASCE 7-16";
    public string EtabsAutoWindCode { get; set; } = "ASCE 7-16";
    public GravityDefaults Gravity { get; set; } = new();
    public StiffnessModifiers Modifiers { get; set; } = new();
    public SeismicDefaults Seismic { get; set; } = new();
    public MassSourceDefaults MassSource { get; set; } = new();
    public DriftLimits Drifts { get; set; } = new();
    public LoadComboFactors Combos { get; set; } = new();
    public bool EnablePDelta { get; set; } = true;
    public Dictionary<string, CityHazardPreset> Cities { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class LoadComboFactors
{
    public double DeadOnly { get; set; } = 1.40;
    public double UlsDead { get; set; } = 1.20;
    public double UlsLive { get; set; } = 1.60;
    public double UlsRoofLive { get; set; } = 1.60;
    public double UlsRoofLiveCompanion { get; set; } = 0.50;
    public double WindDead { get; set; } = 1.20;
    public double WindDeadMin { get; set; } = 0.90;
    public double WindLive { get; set; } = 0.50;
    public double SeisDeadBase { get; set; } = 1.20;
    public double SeisDeadMin { get; set; } = 0.90;
    public double SeisLive { get; set; } = 0.50;
    /// <summary>Vertical seismic effect multiplier Ev = factor * Sds (0.2 for ASCE 7 / SBC 301; 0.0 for ECP 203).</summary>
    public double SeisVerticalEvFactor { get; set; } = 0.20;
    public bool IncludeEccentricityMinus { get; set; } = true;
}

public sealed class GravityDefaults
{
    public double FloorCoverKnM2 { get; set; } = 2.0;
    public double PartitionsKnM2 { get; set; } = 2.0;
    public double ResidentialLiveKnM2 { get; set; } = 2.0;
    public double RoofLiveKnM2 { get; set; } = 1.0;
    public double ExteriorWallKnM { get; set; } = 7.0;
    public double RoofParapetKnM { get; set; } = 2.5;
}

public sealed class StiffnessModifiers
{
    public double ColumnI { get; set; } = 0.70;
    public double ColumnJ { get; set; } = 1.00;
    public double BeamI { get; set; } = 0.35;
    public double BeamJ { get; set; } = 1.00;
    public double SlabBendingM { get; set; } = 0.25;
    public double SlabMembraneF { get; set; } = 1.00;
    public double WallBendingM { get; set; } = 0.35;
    public double WallMembraneF { get; set; } = 0.70;
    public double EndLengthRigidZoneFactor { get; set; } = 0.50;
    public bool RigidZoneOverColumns { get; set; } = true;
}

public sealed class SeismicDefaults
{
    public double R { get; set; } = 3.0;
    public double Omega0 { get; set; } = 3.0;
    public double Cd { get; set; } = 2.5;
    public double ImportanceIe { get; set; } = 1.0;
    public double Rho { get; set; } = 1.0;
    public double Eccentricity { get; set; } = 0.05;
    public double DampingRatio { get; set; } = 0.05;
    public string CtAndX { get; set; } = "0.016; 0.9";
    public double MinModalMassParticipation { get; set; } = 0.90;
    public double MinRsToStaticBaseShearRatio { get; set; } = 1.00;
}

public sealed class MassSourceDefaults
{
    public double DeadFactor { get; set; } = 1.0;
    public double SuperDeadFactor { get; set; } = 1.0;
    public double LiveFactor { get; set; } = 0.25;
}

public sealed class DriftLimits
{
    public double MaxInelasticStoryDrift { get; set; } = 0.020;
    public double MaxTorsionalIrregularityRatio { get; set; } = 1.20;
    public double ExtremeTorsionalIrregularityRatio { get; set; } = 1.40;
}

public sealed class CityHazardPreset
{
    public double Ss { get; set; } = 0.25;
    public double S1 { get; set; } = 0.08;
    public double TL { get; set; } = 8.0;
    public string SiteClass { get; set; } = "D";
    public double Fa { get; set; } = 1.60;
    public double Fv { get; set; } = 2.40;
    public string Sdc { get; set; } = "B";
    public double WindSpeedMph { get; set; } = 94.0;
    public string WindExposure { get; set; } = "C";
}

public static class CodePackRepository
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    public static string FindCodesDirectory(string? hintDir = null)
    {
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(hintDir)) candidates.Add(hintDir);
        string? procDir = Path.GetDirectoryName(Environment.ProcessPath);
        if (!string.IsNullOrWhiteSpace(procDir)) candidates.Add(Path.Combine(procDir, "codes"));
        candidates.Add(Path.Combine(AppContext.BaseDirectory, "codes"));
        candidates.Add(Path.Combine(Directory.GetCurrentDirectory(), "codes"));
        // Walk up from base directory (useful during dotnet test / dotnet run)
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 6 && dir != null; i++)
        {
            candidates.Add(Path.Combine(dir.FullName, "codes"));
            dir = dir.Parent;
        }
        return candidates.FirstOrDefault(Directory.Exists)
            ?? Path.Combine(AppContext.BaseDirectory, "codes");
    }

    public static List<CodePack> LoadAll(string? codesDir = null)
    {
        string dir = FindCodesDirectory(codesDir);
        var list = new List<CodePack>();
        if (!Directory.Exists(dir)) return list;
        foreach (var file in Directory.GetFiles(dir, "*.json").OrderBy(f => f))
        {
            try
            {
                var pack = JsonSerializer.Deserialize<CodePack>(File.ReadAllText(file), JsonOpts);
                if (pack != null && !string.IsNullOrWhiteSpace(pack.Id)) list.Add(pack);
            }
            catch { /* skip malformed */ }
        }
        return list;
    }

    public static CodePack LoadById(string codePackId, string? codesDir = null)
    {
        if (string.IsNullOrWhiteSpace(codePackId) || codePackId.Equals("auto-detected", StringComparison.OrdinalIgnoreCase))
            return CreateNeutralModelNativePack();

        var all = LoadAll(codesDir);
        var match = all.FirstOrDefault(p => p.Id.Equals(codePackId, StringComparison.OrdinalIgnoreCase));
        if (match != null) return match;

        if (all.Count > 0)
        {
            string avail = string.Join(", ", all.Select(p => p.Id));
            throw new ArgumentException($"Unknown codePackId '{codePackId}'. Available code packs: {avail}");
        }
        return CreateNeutralModelNativePack();
    }

    public static CodePack CreateNeutralModelNativePack() => new()
    {
        Id = "auto-detected",
        Name = "Model-Native (No Jurisdiction Code Pack Specified)",
        Country = "Unspecified",
        EtabsConcreteDesignCode = "ACI 318-19",
        EtabsAutoSeismicCode = "ASCE 7-16",
        EtabsAutoWindCode = "ASCE 7-16",
        Cities = new(StringComparer.OrdinalIgnoreCase) { ["Unspecified"] = new CityHazardPreset() }
    };

    public static CityHazardPreset ResolveCity(CodePack pack, string? city)
    {
        if (!string.IsNullOrWhiteSpace(city) && pack.Cities.TryGetValue(city, out var hit))
            return hit;
        return pack.Cities.Values.FirstOrDefault() ?? new CityHazardPreset();
    }
}
