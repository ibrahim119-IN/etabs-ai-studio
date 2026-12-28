using System.Text.Json.Nodes;
using EtabsAiStudio.Core.Codes;
using EtabsAiStudio.Core.Replay;
using EtabsAiStudio.Core.Reporting;
using EtabsAiStudio.Mcp;
using Xunit;

namespace EtabsAiStudio.Tests;

public sealed class CodePacksAndMcpProtocolTests
{
    [Fact]
    public void CodePacks_LoadSbcAciAndEcpWithAuthenticComboFactors()
    {
        var packs = CodePackRepository.LoadAll();
        Assert.True(packs.Count >= 3);

        var sbc = CodePackRepository.LoadById("sbc-301-304");
        Assert.Equal("ACI 318-14", sbc.EtabsConcreteDesignCode);
        Assert.True(sbc.Modifiers.RigidZoneOverColumns);
        Assert.Equal(1.0, sbc.Modifiers.BeamJ);
        Assert.Equal(1.20, sbc.Combos.UlsDead);
        Assert.Equal(1.60, sbc.Combos.UlsLive);
        Assert.True(sbc.EnablePDelta);
        Assert.True(sbc.Cities.ContainsKey("Jeddah"));
        Assert.True(sbc.Cities.ContainsKey("Riyadh"));
        Assert.True(sbc.Cities.ContainsKey("Madinah"));

        var ecp = CodePackRepository.LoadById("ecp-203-201");
        Assert.True(ecp.Cities.ContainsKey("Cairo"));
        Assert.Equal(1.40, ecp.Combos.UlsDead);
        Assert.Equal(1.60, ecp.Combos.UlsLive);
        Assert.Equal(1.12, ecp.Combos.SeisDeadBase);
        Assert.Equal(0.25, ecp.Combos.SeisLive);
        Assert.Equal(0.0, ecp.Combos.SeisVerticalEvFactor);
        Assert.True(ecp.EnablePDelta);
    }

    [Fact]
    public void McpServer_HandlesInitialize10ToolsAndVersion2()
    {
        string? initResp = McpServer.ProcessJsonRpcMessage("\uFEFF" + """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-03-26"}}""");
        Assert.NotNull(initResp);
        Assert.False(initResp!.StartsWith('\uFEFF'));
        var initNode = JsonNode.Parse(initResp!)!.AsObject();
        Assert.Equal("etabs-ai-studio", initNode["result"]!["serverInfo"]!["name"]!.GetValue<string>());
        Assert.Equal("2.1.0", initNode["result"]!["serverInfo"]!["version"]!.GetValue<string>());

        // Notification must return null
        Assert.Null(McpServer.ProcessJsonRpcMessage("""{"jsonrpc":"2.0","method":"notifications/initialized"}"""));

        string? listResp = McpServer.ProcessJsonRpcMessage("""{"jsonrpc":"2.0","id":2,"method":"tools/list"}""");
        var tools = JsonNode.Parse(listResp!)!["result"]!["tools"]!.AsArray();
        Assert.Equal(10, tools.Count);
        var toolNames = tools.Select(t => t!["name"]!.GetValue<string>()).ToHashSet();
        Assert.Contains("etabs_update_sections", toolNames);

        string? callResp = McpServer.ProcessJsonRpcMessage("""{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"code_list_packs","arguments":{}}}""");
        var callObj = JsonNode.Parse(callResp!)!["result"]!.AsObject();
        Assert.False(callObj["isError"]!.GetValue<bool>());
        string packsText = callObj["content"]![0]!["text"]!.GetValue<string>();
        Assert.Contains("sbc-301-304", packsText);
        Assert.Contains("uae-adibc-asce-7", packsText);
        Assert.Contains("AbuDhabi", packsText);
    }

    [Fact]
    public void PrepareSafeAuditPath_ProtectsOriginalFileAcrossModes()
    {
        string tmp = Path.Combine(Path.GetTempPath(), $"etabs_safe_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmp);
        try
        {
            string orig = Path.Combine(tmp, "Tower.edb");
            File.WriteAllText(orig, "ORIGINAL-EDB-BYTES");

            // 1. ReadOnly mode: returns original path, zero copy, zero backup
            var (roPath, roBak) = EtabsAiStudio.Etabs.EtabsQaAuditor.PrepareSafeAuditPath(orig, new AuditOptions { ReadOnly = true, RunAnalysisAndDesign = false });
            Assert.Equal(Path.GetFullPath(orig), roPath);
            Assert.Null(roBak);
            Assert.Single(Directory.GetFiles(tmp));

            // 2. Analyze on Copy (default for RunAnalysisAndDesign=true): creates *_audit_copy.edb, original untouched
            var (copyPath, copyBak) = EtabsAiStudio.Etabs.EtabsQaAuditor.PrepareSafeAuditPath(orig, new AuditOptions { ReadOnly = false, RunAnalysisAndDesign = true, WorkOnCopy = true });
            Assert.EndsWith("Tower_audit_copy.edb", copyPath, StringComparison.OrdinalIgnoreCase);
            Assert.Null(copyBak);
            Assert.True(File.Exists(copyPath));
            Assert.Equal("ORIGINAL-EDB-BYTES", File.ReadAllText(orig));

            // 3. Explicit in-place run (WorkOnCopy=false): ALWAYS creates timestamped backup first!
            var (inPlacePath, bakPath) = EtabsAiStudio.Etabs.EtabsQaAuditor.PrepareSafeAuditPath(orig, new AuditOptions { ReadOnly = false, RunAnalysisAndDesign = true, WorkOnCopy = false });
            Assert.Equal(Path.GetFullPath(orig), inPlacePath);
            Assert.NotNull(bakPath);
            Assert.True(File.Exists(bakPath!));
            Assert.Equal("ORIGINAL-EDB-BYTES", File.ReadAllText(bakPath!));
        }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
        }
    }

    [Fact]
    public void QaReportGenerator_SplitsAnalysisVsDesignVerdictAndHidesLocalUserPaths()
    {
        var audit = new EtabsQaAuditReport
        {
            ModelPath = @"C:\Users\PrivateEngineer\Projects\Sample.edb",
            EtabsVersion = "ETABS 23.2.0",
            CodePackId = "sbc-301-304",
            CodePackName = "SBC 301-18 / 304-18",
            City = "Jeddah",
            AnalysisPassed = true,
            DesignPassed = false,
            OverallPassed = false,
            OverallStatus = "ANALYSIS PASS / DESIGN REVIEW REQUIRED",
            Geometry = new ModelGeometryAudit
            {
                StoryCount = 4, ColumnCount = 137, BeamCount = 212, SlabCount = 45, OpeningCount = 2,
                RigidZoneOverColumnsEnabled = true, FrameAutoMeshEnabled = true, PDeltaEnabled = true,
                EndLengthRigidZoneFactor = 0.5
            },
            Modal = new ModalAuditResult { ModesComputed = 64, T1Seconds = 0.80, CumulativeUx = 0.96, CumulativeUy = 0.95, CumulativeRz = 0.94 },
            SeismicScaling = new SeismicScalingAudit { StaticEqxKn = 782.9, DynamicRsxKn = 782.9, StaticEqyKn = 782.9, DynamicRsyKn = 782.9, Passed = true },
            ColumnDesign = new FrameDesignAudit
            {
                Total = 137, Passed = 133, Failed = 4,
                Failures = [new FailedFrameItem { Story = "TIE_BEAMS", UniqueName = "C12", Section = "C20x80", Message = "O/S #2" }]
            },
            BeamDesign = new FrameDesignAudit { Total = 212, Passed = 212, Failed = 0 },
            TorsionalChecks = [new TorsionalIrregularityRow { Story = "GROUND_ROOF", LoadCase = "EQX", Direction = "X", MaxDrift = 0.0021, AvgDrift = 0.0019, Ratio = 1.11, Classification = "Regular" }],
            PlantedColumns = [new PlantedColumnCheckRow { Story = "FIRST_ROOF", UniqueName = "P1", X = 4.2, Y = 8.1, ServiceAxialKn = -325.4 }]
        };

        string outDir = Path.Combine(Path.GetTempPath(), $"etabs_ai_rep_{Guid.NewGuid():N}");
        try
        {
            var (md, html) = QaReportGenerator.Generate(audit, null, outDir);
            Assert.True(File.Exists(md));
            Assert.True(File.Exists(html));
            string mdText = File.ReadAllText(md);
            string htmlText = File.ReadAllText(html);

            Assert.Contains("96.00%", mdText);
            Assert.Contains("ANALYSIS PASS / DESIGN REVIEW REQUIRED", mdText);
            Assert.Contains("ANALYSIS PASS / DESIGN REVIEW REQUIRED", htmlText);
            Assert.Contains("Sample.edb", mdText);
            Assert.DoesNotContain("PrivateEngineer", mdText);
            Assert.DoesNotContain("PrivateEngineer", htmlText);
            Assert.Contains("Torsional Irregularity", mdText);
            Assert.Contains("Planted Column", mdText);
        }
        finally
        {
            if (Directory.Exists(outDir)) Directory.Delete(outDir, true);
        }
    }

    [Fact]
    public void EventLogWriter_StreamsValidBuildEvents1Jsonl()
    {
        string tmp = Path.Combine(Path.GetTempPath(), $"etabs_ev_{Guid.NewGuid():N}.events.jsonl");
        try
        {
            using (var ev = EventLogWriter.Open(tmp, "unit-test-run", "Demo.edb", "ETABS 23.2.0", append: false)!)
            {
                ev.PhaseStart("ETABS Model Build", "ETABS-API", "GROUND_ROOF");
                ev.Created("column", "ETABS-API", "GROUND_ROOF", "C1", EventLogWriter.GeomPoint(1.2, 3.4, 0.25, 0.70), "C25x70");
                ev.Created("beam", "ETABS-API", "GROUND_ROOF", "B1", EventLogWriter.GeomLine(1.2, 3.4, 6.2, 3.4, 0.20, 0.60), "B20x60");
                ev.Modified("column", "CODE-ENG", "GROUND_ROOF", "C1", "C25x70", "C30x80", EventLogWriter.GeomPoint(1.2, 3.4, 0.30, 0.80));
                ev.Check("QA01_GEOM", true, "QA-AUDIT", "ALL", "0 RIGID_ARM");
                ev.Chat("QA-AUDIT", "ALL", "All checks logged.");
                ev.PhaseEnd();
                ev.RunEnd("PASS", "Demo.edb");
            }

            var lines = File.ReadAllLines(tmp).Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
            Assert.True(lines.Count >= 8);
            var first = JsonNode.Parse(lines[0])!.AsObject();
            Assert.Equal("run_start", first["action"]!.GetValue<string>());
            Assert.Equal("build-events/1", first["schema"]!.GetValue<string>());

            var mod = lines.Select(l => JsonNode.Parse(l)!.AsObject()).First(n => n["action"]!.GetValue<string>() == "modified");
            Assert.Equal("C25x70", mod["old_section"]!.GetValue<string>());
            Assert.Equal("C30x80", mod["section"]!.GetValue<string>());
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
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
