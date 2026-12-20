using System.Reflection;
using System.Runtime.Loader;

namespace EtabsAiStudio.Etabs;

/// <summary>
/// Dynamically locates and resolves ETABSv1.dll across ETABS 20 / 21 / 22 / 23
/// (or a custom ETABS_INSTALL_DIR environment variable) so ONE compiled binary works
/// across every engineer's CSI ETABS installation.
/// </summary>
public static class EtabsResolver
{
    private static bool _registered;

    public static void Register()
    {
        if (_registered) return;
        _registered = true;
        AssemblyLoadContext.Default.Resolving += (_, name) =>
        {
            if (name.Name != null && name.Name.Equals("ETABSv1", StringComparison.OrdinalIgnoreCase))
            {
                string? dll = FindEtabsDll();
                if (dll != null && File.Exists(dll))
                    return AssemblyLoadContext.Default.LoadFromAssemblyPath(dll);
            }
            return null;
        };
    }

    public static List<(string Version, string InstallDir, string DllPath)> DiscoverInstallations()
    {
        var found = new List<(string, string, string)>();
        var envDir = Environment.GetEnvironmentVariable("ETABS_INSTALL_DIR");
        if (!string.IsNullOrWhiteSpace(envDir))
        {
            string dll = Path.Combine(envDir, "ETABSv1.dll");
            if (File.Exists(dll)) found.Add(("Custom", envDir, dll));
        }

        string csiRoot = @"C:\Program Files\Computers and Structures";
        if (Directory.Exists(csiRoot))
        {
            foreach (var dir in Directory.GetDirectories(csiRoot, "ETABS*").OrderByDescending(d => d))
            {
                string dll = Path.Combine(dir, "ETABSv1.dll");
                if (File.Exists(dll))
                {
                    string ver = Path.GetFileName(dir);
                    found.Add((ver, dir, dll));
                }
            }
        }
        return found;
    }

    public static string? FindEtabsDll() => DiscoverInstallations().FirstOrDefault().DllPath;
}
