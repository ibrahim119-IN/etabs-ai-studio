using System.Text.Json.Nodes;
using EtabsAiStudio.Core.Codes;
using EtabsAiStudio.Core.Reporting;
using EtabsAiStudio.Mcp;
using Xunit;

namespace EtabsAiStudio.Tests;

public sealed class CodePacksAndMcpProtocolTests
{
    [Fact]
    public void CodePacks_LoadSbcAciAndEcpCleanly()
    {
        var packs = CodePackRepository.LoadAll();
        Assert.True(packs.Count >= 3);

        var sbc = CodePackRepository.LoadById("sbc-301-304");
        Assert.Equal("ACI 318-14", sbc.EtabsConcreteDesignCode);
        Assert.True(sbc.Modifiers.RigidZoneOverColumns);
        Assert.Equal(1.0, sbc.Modifiers.BeamJ);
        Assert.True(sbc.Cities.ContainsKey("Jeddah"));
        Assert.True(sbc.Cities.ContainsKey("Riyadh"));
        Assert.True(sbc.Cities.ContainsKey("Madinah"));

        var ecp = CodePackRepository.LoadById("ecp-203-201");
        Assert.True(ecp.Cities.ContainsKey("Cairo"));
    }

    [Fact]
    public void McpServer_HandlesInitializeToolsListAndToolsCall()
    {
        string? initResp = McpServer.ProcessJsonRpcMessage("\uFEFF" + """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-03-26"}}""");
        Assert.NotNull(initResp);
        Assert.False(initResp!.StartsWith('\uFEFF'));
        var initNode = JsonNode.Parse(initResp!)!.AsObject();
        Assert.Equal("etabs-ai-studio", initNode["result"]!["serverInfo"]!["name"]!.GetValue<string>());

        // Notification must return null
        Assert.Null(McpServer.ProcessJsonRpcMessage("""{"jsonrpc":"2.0","method":"notifications/initialized"}"""));

        string? listResp = McpServer.ProcessJsonRpcMessage("""{"jsonrpc":"2.0","id":2,"method":"tools/list"}""");
        var tools = JsonNode.Parse(listResp!)!["result"]!["tools"]!.AsArray();
        Assert.Equal(9, tools.Count);

        string? callResp = McpServer.ProcessJsonRpcMessage("""{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"code_list_packs","arguments":{}}}""");
        var callObj = JsonNode.Parse(callResp!)!["result"]!.AsObject();
        Assert.False(callObj["isError"]!.GetValue<bool>());
        Assert.Contains("sbc-301-304", callObj["content"]![0]!["text"]!.GetValue<string>());
    }

    [Fact]
    public void QaReportGenerator_GeneratesValidMarkdownAndHtml()
    {
        var audit = new EtabsQaAuditReport
        {
            ModelPath = @"C:\Temp\Sample.edb",
            EtabsVersion = "ETABS 23.0",
            CodePackId = "sbc-301-304",
            CodePackName = "SBC 301-18 / 304-18",
            City = "Jeddah",
            OverallPassed = true,
            Geometry = new ModelGeometryAudit { StoryCount = 4, ColumnCount = 137, BeamCount = 212, SlabCount = 45, RigidZoneOverColumnsEnabled = true, EndLengthRigidZoneFactor = 0.5 },
            Modal = new ModalAuditResult { ModesComputed = 64, T1Seconds = 0.80, CumulativeUx = 0.96, CumulativeUy = 0.95, CumulativeRz = 0.94 },
            SeismicScaling = new SeismicScalingAudit { StaticEqxKn = 782.9, DynamicRsxKn = 782.9, StaticEqyKn = 782.9, DynamicRsyKn = 782.9, Passed = true },
            ColumnDesign = new FrameDesignAudit { Total = 137, Passed = 133, Failed = 4 },
            BeamDesign = new FrameDesignAudit { Total = 212, Passed = 140, Failed = 72 }
        };

        string outDir = Path.Combine(Path.GetTempPath(), $"etabs_ai_rep_{Guid.NewGuid():N}");
        try
        {
            var (md, html) = QaReportGenerator.Generate(audit, null, outDir);
            Assert.True(File.Exists(md));
            Assert.True(File.Exists(html));
            Assert.Contains("96.00%", File.ReadAllText(md));
            Assert.Contains("ALL CORE CHECKS PASS", File.ReadAllText(html));
        }
        finally
        {
            if (Directory.Exists(outDir)) Directory.Delete(outDir, true);
        }
    }

    [Fact]
    public void SetupInstaller_ConfiguresAllAiClientsSafelyInSandbox()
    {
        string tmp = Path.Combine(Path.GetTempPath(), $"etabs_ai_setup_{Guid.NewGuid():N}");
        try
        {
            string fakeHome = Path.Combine(tmp, "home");
            string fakeAppData = Path.Combine(tmp, "appdata");
            string fakeBundle = Path.Combine(tmp, "bundle");
            string fakeDist = Path.Combine(fakeBundle, "dist");
            Directory.CreateDirectory(fakeDist);
            Directory.CreateDirectory(Path.Combine(fakeBundle, "rules"));
            Directory.CreateDirectory(Path.Combine(fakeBundle, "skills", "etabs-structural-workflow"));
            Directory.CreateDirectory(Path.Combine(fakeDist, "codes"));

            string fakeExe = Path.Combine(fakeDist, "etabs-ai-mcp.exe");
            File.WriteAllText(fakeExe, "stub-exe");
            File.WriteAllText(Path.Combine(fakeBundle, "plugin.json"), """{"name":"etabs-ai-studio"}""");
            File.WriteAllText(Path.Combine(fakeBundle, "mcp_config.json"), """{"mcpServers":{}}""");
            File.WriteAllText(Path.Combine(fakeBundle, "rules", "AGENTS.md"), "# Rules");
            File.WriteAllText(Path.Combine(fakeBundle, "skills", "etabs-structural-workflow", "SKILL.md"), "# Skill");
            File.WriteAllText(Path.Combine(fakeDist, "codes", "sbc-301-304.json"), """{"id":"sbc-301-304"}""");

            // Pre-existing Claude Desktop config with another MCP server must be preserved!
            string claudeDir = Path.Combine(fakeAppData, "Claude");
            Directory.CreateDirectory(claudeDir);
            File.WriteAllText(Path.Combine(claudeDir, "claude_desktop_config.json"),
                """{"mcpServers":{"existing-tool":{"command":"node","args":["a.js"]}}}""");

            var report = SetupInstaller.Run(new SetupOptions
            {
                Client = "all",
                UserProfileOverride = fakeHome,
                AppDataOverride = fakeAppData,
                ExePathOverride = fakeExe
            });

            Assert.Equal(7, report.Clients.Count);
            Assert.All(report.Clients, c => Assert.Equal("Configured", c.Status));

            // Antigravity plugin installed cleanly & never touches config.json
            string agyDir = Path.Combine(fakeHome, ".gemini", "config", "plugins", "etabs-ai-studio");
            Assert.True(File.Exists(Path.Combine(agyDir, "plugin.json")));
            Assert.True(File.Exists(Path.Combine(agyDir, "dist", "etabs-ai-mcp.exe")));
            Assert.True(File.Exists(Path.Combine(agyDir, "dist", "codes", "sbc-301-304.json")));
            Assert.True(File.Exists(Path.Combine(agyDir, "skills", "etabs-structural-workflow", "SKILL.md")));
            Assert.False(File.Exists(Path.Combine(fakeHome, ".gemini", "config", "config.json")));

            // Claude Desktop merged without deleting existing server & without UTF-8 BOM
            byte[] claudeBytes = File.ReadAllBytes(Path.Combine(claudeDir, "claude_desktop_config.json"));
            Assert.False(claudeBytes.Length >= 3 && claudeBytes[0] == 0xEF && claudeBytes[1] == 0xBB && claudeBytes[2] == 0xBF);
            var claudeJson = JsonNode.Parse(File.ReadAllText(Path.Combine(claudeDir, "claude_desktop_config.json")))!.AsObject();
            Assert.NotNull(claudeJson["mcpServers"]!["existing-tool"]);
            Assert.Equal(fakeExe, claudeJson["mcpServers"]!["etabs-ai-studio"]!["command"]!.GetValue<string>());

            // Cursor, Windsurf, Claude Code, Gemini CLI, Codex all configured
            Assert.True(File.Exists(Path.Combine(fakeHome, ".cursor", "mcp.json")));
            Assert.True(File.Exists(Path.Combine(fakeHome, ".codeium", "windsurf", "mcp_config.json")));
            Assert.True(File.Exists(Path.Combine(fakeHome, ".claude.json")));
            Assert.True(File.Exists(Path.Combine(fakeHome, ".claude", "skills", "etabs-structural-workflow", "SKILL.md")));
            Assert.True(File.Exists(Path.Combine(fakeHome, ".gemini", "settings.json")));
            Assert.Contains("[mcp_servers.etabs-ai-studio]", File.ReadAllText(Path.Combine(fakeHome, ".codex", "config.toml")));
        }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
        }
    }
}
