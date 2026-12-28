using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using EtabsAiStudio.Core.Codes;
using EtabsAiStudio.Etabs;

namespace EtabsAiStudio.Mcp;

public sealed class SetupOptions
{
    public string Client { get; set; } = "auto";
    public bool DryRun { get; set; }
    public bool JsonOutput { get; set; }
    public string? UserProfileOverride { get; set; }
    public string? AppDataOverride { get; set; }
    public string? ExePathOverride { get; set; }
}

public sealed class ClientSetupResult
{
    public string Client { get; set; } = "";
    public string Status { get; set; } = ""; // Configured, DryRun, Skipped, Error
    public string TargetPath { get; set; } = "";
    public string Message { get; set; } = "";
}

public sealed class SetupReport
{
    public string ExecutablePath { get; set; } = "";
    public string BundleRoot { get; set; } = "";
    public string CodesDirectory { get; set; } = "";
    public List<string> DetectedEtabsVersions { get; set; } = new();
    public List<ClientSetupResult> Clients { get; set; } = new();
    public JsonObject UniversalMcpSnippet { get; set; } = new();
}

/// <summary>
/// Zero-dependency self-installer for non-programmer structural engineers and AI assistants.
/// Safely configures Antigravity, Claude Desktop, Claude Code, Cursor, Windsurf, Gemini CLI, and Codex
/// without requiring .NET SDK, PowerShell scripts, or manual JSON editing.
/// </summary>
public static class SetupInstaller
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly JsonSerializerOptions PrettyJson = new() { WriteIndented = true };

    public static SetupReport Run(SetupOptions opts)
    {
        string exePath = ResolveExecutablePath(opts.ExePathOverride);
        string bundleRoot = ResolveBundleRoot(exePath);
        string userProfile = opts.UserProfileOverride ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string appData = opts.AppDataOverride ?? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        var etabsInstalls = EtabsResolver.DiscoverInstallations();
        var report = new SetupReport
        {
            ExecutablePath = exePath,
            BundleRoot = bundleRoot,
            CodesDirectory = CodePackRepository.FindCodesDirectory(Path.Combine(Path.GetDirectoryName(exePath)!, "codes")),
            DetectedEtabsVersions = etabsInstalls.Select(e => $"{e.Version} ({e.InstallDir})").ToList(),
            UniversalMcpSnippet = new JsonObject
            {
                ["mcpServers"] = new JsonObject
                {
                    ["etabs-ai-studio"] = new JsonObject
                    {
                        ["command"] = exePath,
                        ["args"] = new JsonArray("--mcp")
                    }
                }
            }
        };

        string req = (opts.Client ?? "auto").Trim().ToLowerInvariant();
        bool isAuto = req is "" or "auto";
        bool isAll = req == "all";

        if (isAuto || isAll || req == "antigravity")
        {
            bool detected = Directory.Exists(Path.Combine(userProfile, ".gemini", "antigravity"))
                         || Directory.Exists(Path.Combine(userProfile, ".gemini", "config"));
            if (!isAuto || detected)
                report.Clients.Add(ConfigureAntigravity(bundleRoot, exePath, userProfile, opts.DryRun));
        }

        if (isAuto || isAll || req is "claude-desktop" or "claude")
        {
            string claudeDir = Path.Combine(appData, "Claude");
            if (!isAuto || Directory.Exists(claudeDir))
                report.Clients.Add(ConfigureJsonMcpFile("claude-desktop", Path.Combine(claudeDir, "claude_desktop_config.json"), exePath, opts.DryRun,
                    "Restart Claude Desktop to activate etabs-ai-studio."));
        }

        if (isAuto || isAll || req == "cursor")
        {
            string cursorDir = Path.Combine(userProfile, ".cursor");
            if (!isAuto || Directory.Exists(cursorDir))
                report.Clients.Add(ConfigureJsonMcpFile("cursor", Path.Combine(cursorDir, "mcp.json"), exePath, opts.DryRun,
                    "Reload Cursor (or open Settings -> MCP) to activate etabs-ai-studio."));
        }

        if (isAuto || isAll || req == "windsurf")
        {
            string wsDir = Path.Combine(userProfile, ".codeium", "windsurf");
            if (!isAuto || Directory.Exists(wsDir))
                report.Clients.Add(ConfigureJsonMcpFile("windsurf", Path.Combine(wsDir, "mcp_config.json"), exePath, opts.DryRun,
                    "Restart Windsurf (or refresh MCP servers) to activate etabs-ai-studio."));
        }

        if (isAuto || isAll || req == "claude-code")
        {
            string ccDir = Path.Combine(userProfile, ".claude");
            if (!isAuto || Directory.Exists(ccDir))
                report.Clients.Add(ConfigureClaudeCode(bundleRoot, exePath, userProfile, opts.DryRun));
        }

        if (isAll || req == "gemini-cli" || (isAuto && File.Exists(Path.Combine(userProfile, ".gemini", "settings.json"))))
        {
            report.Clients.Add(ConfigureJsonMcpFile("gemini-cli", Path.Combine(userProfile, ".gemini", "settings.json"), exePath, opts.DryRun,
                "Restart Gemini CLI to load etabs-ai-studio MCP tools."));
        }

        if (isAuto || isAll || req == "codex")
        {
            string codexDir = Path.Combine(userProfile, ".codex");
            if (!isAuto || Directory.Exists(codexDir))
                report.Clients.Add(ConfigureCodex(Path.Combine(codexDir, "config.toml"), exePath, opts.DryRun));
        }

        return report;
    }

    private static ClientSetupResult ConfigureAntigravity(string bundleRoot, string exePath, string userProfile, bool dryRun)
    {
        string pluginDir = Path.Combine(userProfile, ".gemini", "config", "plugins", "etabs-ai-studio");
        var res = new ClientSetupResult { Client = "antigravity", TargetPath = pluginDir };
        try
        {
            if (dryRun)
            {
                res.Status = "DryRun";
                res.Message = $"Would install Antigravity plugin bundle (plugin.json, mcp_config.json, rules, skills, dist) to {pluginDir}.";
                return res;
            }

            Directory.CreateDirectory(pluginDir);
            string targetDist = Path.Combine(pluginDir, "dist");
            Directory.CreateDirectory(targetDist);

            // Copy plugin manifest & MCP config (generate clean defaults if bundle didn't include them)
            CopyOrWrite(Path.Combine(bundleRoot, "plugin.json"), Path.Combine(pluginDir, "plugin.json"), DefaultAntigravityPluginJson());
            CopyOrWrite(Path.Combine(bundleRoot, "mcp_config.json"), Path.Combine(pluginDir, "mcp_config.json"), DefaultAntigravityMcpJson());

            // Copy rules, skills, assets & replay if present in bundle
            foreach (var folder in new[] { "rules", "skills", "assets", "replay" })
            {
                string srcFolder = Path.Combine(bundleRoot, folder);
                if (Directory.Exists(srcFolder) && !PathsEqual(srcFolder, Path.Combine(pluginDir, folder)))
                    CopyDirectory(srcFolder, Path.Combine(pluginDir, folder));
            }

            // Copy executable & codes into plugin's dist/ (skip self-overwrite if already running from plugin dir)
            string targetExe = Path.Combine(targetDist, Path.GetFileName(exePath));
            if (File.Exists(exePath) && !PathsEqual(exePath, targetExe))
                File.Copy(exePath, targetExe, overwrite: true);

            string srcCodes = CodePackRepository.FindCodesDirectory(Path.Combine(Path.GetDirectoryName(exePath)!, "codes"));
            string dstCodes = Path.Combine(targetDist, "codes");
            if (Directory.Exists(srcCodes) && !PathsEqual(srcCodes, dstCodes))
                CopyDirectory(srcCodes, dstCodes);

            res.Status = "Configured";
            res.Message = "Antigravity plugin installed! Open Antigravity -> Plugins and enable 'etabs-ai-studio' (restart Antigravity if it was already open).";
        }
        catch (Exception ex)
        {
            res.Status = "Error";
            res.Message = ex.Message;
        }
        return res;
    }

    private static ClientSetupResult ConfigureClaudeCode(string bundleRoot, string exePath, string userProfile, bool dryRun)
    {
        var res = ConfigureJsonMcpFile("claude-code", Path.Combine(userProfile, ".claude.json"), exePath, dryRun,
            "Restart Claude Code to activate etabs-ai-studio MCP tools and skill.");
        if (dryRun || res.Status == "Error") return res;

        try
        {
            string srcSkill = Path.Combine(bundleRoot, "skills", "etabs-structural-workflow", "SKILL.md");
            if (File.Exists(srcSkill))
            {
                string dstSkillDir = Path.Combine(userProfile, ".claude", "skills", "etabs-structural-workflow");
                Directory.CreateDirectory(dstSkillDir);
                File.Copy(srcSkill, Path.Combine(dstSkillDir, "SKILL.md"), overwrite: true);
                res.Message += $" Skill copied to {dstSkillDir}.";
            }
        }
        catch (Exception ex)
        {
            res.Message += $" (Note: skill copy skipped: {ex.Message})";
        }
        return res;
    }

    private static ClientSetupResult ConfigureJsonMcpFile(string clientName, string configPath, string exePath, bool dryRun, string nextStep)
    {
        var res = new ClientSetupResult { Client = clientName, TargetPath = configPath };
        try
        {
            if (dryRun)
            {
                res.Status = "DryRun";
                res.Message = $"Would merge 'etabs-ai-studio' MCP server into {configPath}.";
                return res;
            }

            string dir = Path.GetDirectoryName(configPath)!;
            Directory.CreateDirectory(dir);

            JsonObject root;
            if (File.Exists(configPath))
            {
                string raw = File.ReadAllText(configPath, Utf8NoBom).TrimStart('\uFEFF');
                File.Copy(configPath, configPath + ".bak", overwrite: true);
                root = string.IsNullOrWhiteSpace(raw)
                    ? new JsonObject()
                    : (JsonNode.Parse(raw)?.AsObject() ?? new JsonObject());
            }
            else
            {
                root = new JsonObject();
            }

            if (root["mcpServers"] is not JsonObject servers)
            {
                servers = new JsonObject();
                root["mcpServers"] = servers;
            }

            servers["etabs-ai-studio"] = new JsonObject
            {
                ["command"] = exePath,
                ["args"] = new JsonArray("--mcp")
            };

            File.WriteAllText(configPath, root.ToJsonString(PrettyJson), Utf8NoBom);
            res.Status = "Configured";
            res.Message = nextStep;
        }
        catch (Exception ex)
        {
            res.Status = "Error";
            res.Message = ex.Message;
        }
        return res;
    }

    private static ClientSetupResult ConfigureCodex(string configTomlPath, string exePath, bool dryRun)
    {
        var res = new ClientSetupResult { Client = "codex", TargetPath = configTomlPath };
        try
        {
            string tomlBlock = $"""
[mcp_servers.etabs-ai-studio]
command = '{exePath}'
args = ["--mcp"]
""";
            if (dryRun)
            {
                res.Status = "DryRun";
                res.Message = $"Would register [mcp_servers.etabs-ai-studio] in {configTomlPath}.";
                return res;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(configTomlPath)!);
            if (File.Exists(configTomlPath))
            {
                string existing = File.ReadAllText(configTomlPath, Utf8NoBom);
                File.Copy(configTomlPath, configTomlPath + ".bak", overwrite: true);
                if (existing.Contains("[mcp_servers.etabs-ai-studio]", StringComparison.OrdinalIgnoreCase))
                {
                    // Replace existing section up to next [header] or EOF
                    int start = existing.IndexOf("[mcp_servers.etabs-ai-studio]", StringComparison.OrdinalIgnoreCase);
                    int nextHeader = existing.IndexOf("\n[", start + 1, StringComparison.Ordinal);
                    string updated = nextHeader >= 0
                        ? existing[..start] + tomlBlock + "\n\n" + existing[(nextHeader + 1)..]
                        : existing[..start] + tomlBlock + "\n";
                    File.WriteAllText(configTomlPath, updated, Utf8NoBom);
                }
                else
                {
                    string sep = existing.EndsWith('\n') || existing.Length == 0 ? "\n" : "\n\n";
                    File.WriteAllText(configTomlPath, existing + sep + tomlBlock + "\n", Utf8NoBom);
                }
            }
            else
            {
                File.WriteAllText(configTomlPath, tomlBlock + "\n", Utf8NoBom);
            }

            res.Status = "Configured";
            res.Message = "Restart OpenAI Codex CLI to load etabs-ai-studio MCP tools.";
        }
        catch (Exception ex)
        {
            res.Status = "Error";
            res.Message = ex.Message;
        }
        return res;
    }

    public static void PrintHumanSummary(SetupReport r)
    {
        Console.WriteLine("=====================================================================");
        Console.WriteLine($"  ETABS AI Studio (v{McpServer.ServerVersion}) - Automatic AI Plugin & MCP Setup");
        Console.WriteLine("=====================================================================");
        Console.WriteLine($"  Executable : {r.ExecutablePath}");
        Console.WriteLine($"  Code Packs : {r.CodesDirectory}");
        Console.WriteLine(r.DetectedEtabsVersions.Count > 0
            ? $"  CSI ETABS  : {string.Join(" | ", r.DetectedEtabsVersions)}"
            : "  CSI ETABS  : [WARNING] No ETABS 20-23 installation found in default Program Files. Set ETABS_INSTALL_DIR if installed elsewhere.");
        Console.WriteLine();

        if (r.Clients.Count == 0)
        {
            Console.WriteLine("  No local AI client config directories were auto-detected.");
            Console.WriteLine("  Use '--client <antigravity|claude-desktop|claude-code|cursor|windsurf|gemini-cli|codex>'");
            Console.WriteLine("  OR paste this MCP config into your AI assistant:");
        }
        else
        {
            Console.WriteLine("  Configured AI Clients:");
            foreach (var c in r.Clients)
            {
                Console.WriteLine($"    [{c.Status.ToUpperInvariant()}] {c.Client}");
                Console.WriteLine($"      Path : {c.TargetPath}");
                Console.WriteLine($"      Note : {c.Message}");
            }
            Console.WriteLine();
            Console.WriteLine("  Universal MCP JSON (for any other AI client):");
        }

        Console.WriteLine(r.UniversalMcpSnippet.ToJsonString(PrettyJson));
        Console.WriteLine("=====================================================================");
    }

    private static string ResolveExecutablePath(string? overridePath)
    {
        if (!string.IsNullOrWhiteSpace(overridePath))
            return Path.GetFullPath(overridePath);

        string? proc = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(proc) &&
            Path.GetFileName(proc).Equals("etabs-ai-mcp.exe", StringComparison.OrdinalIgnoreCase))
            return Path.GetFullPath(proc);

        string candidate = Path.Combine(AppContext.BaseDirectory, "etabs-ai-mcp.exe");
        return Path.GetFullPath(candidate);
    }

    private static string ResolveBundleRoot(string exePath)
    {
        string exeDir = Path.GetDirectoryName(exePath) ?? AppContext.BaseDirectory;
        var parent = Directory.GetParent(exeDir);
        if (parent != null &&
            (File.Exists(Path.Combine(parent.FullName, "plugin.json")) ||
             Directory.Exists(Path.Combine(parent.FullName, "skills"))))
            return parent.FullName;
        return exeDir;
    }

    private static void CopyOrWrite(string src, string dst, string fallbackContent)
    {
        if (File.Exists(src))
        {
            if (!PathsEqual(src, dst)) File.Copy(src, dst, overwrite: true);
        }
        else
        {
            File.WriteAllText(dst, fallbackContent, Utf8NoBom);
        }
    }

    private static void CopyDirectory(string sourceDir, string destDir)
    {
        Directory.CreateDirectory(destDir);
        foreach (var file in Directory.GetFiles(sourceDir))
        {
            string dstFile = Path.Combine(destDir, Path.GetFileName(file));
            if (!PathsEqual(file, dstFile))
                File.Copy(file, dstFile, overwrite: true);
        }
        foreach (var sub in Directory.GetDirectories(sourceDir))
            CopyDirectory(sub, Path.Combine(destDir, Path.GetFileName(sub)));
    }

    private static bool PathsEqual(string a, string b)
        => string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    private static string DefaultAntigravityPluginJson() => """
{
  "name": "etabs-ai-studio",
  "displayName": "ETABS AI Studio",
  "version": "2.1.0",
  "description": "Open-source C# (.NET 8) MCP Server & Structural Engineering Studio for CSI ETABS 20-23 — automatic DXF topology cleaning, Gate 0 verification, Rigid Zone Over Columns, SBC/ACI/ECP code loading, section upgrades, live build-events/1 replay, and 10-point QA auditing.",
  "logo": "assets/logo.svg",
  "author": {
    "name": "XMindWorks Contributors"
  },
  "homepage": "https://github.com/ibrahim119-IN/etabs-ai-studio",
  "repository": "https://github.com/ibrahim119-IN/etabs-ai-studio"
}
""";

    private static string DefaultAntigravityMcpJson() => """
{
  "mcpServers": {
    "etabs-ai-studio": {
      "command": "${PLUGIN_ROOT}/dist/etabs-ai-mcp.exe",
      "args": ["--mcp"],
      "env": {}
    }
  }
}
""";
}
