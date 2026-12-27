using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using EtabsAiStudio.Etabs;

namespace EtabsAiStudio.Mcp;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        var utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        Console.InputEncoding = utf8NoBom;
        Console.OutputEncoding = utf8NoBom;
        EtabsResolver.Register();

        // Default mode (no args or --mcp): Universal MCP JSON-RPC 2.0 stdio server!
        if (args.Length == 0 || args[0] is "--mcp" or "mcp")
        {
            await McpServer.RunStdioAsync(Console.In, Console.Out);
            return 0;
        }

        string cmd = args[0].ToLowerInvariant();
        try
        {
            switch (cmd)
            {
                case "status":
                    PrintJson(ToolHandlers.HandleEtabsStatus());
                    return 0;

                case "list-codes":
                    PrintJson(ToolHandlers.HandleCodeListPacks());
                    return 0;

                case "call":
                {
                    if (args.Length < 2) { Console.Error.WriteLine("Usage: etabs-ai-mcp call <tool_name> <json_args_or_@file>"); return 2; }
                    string toolName = args[1];
                    string jsonArg = args.Length >= 3 ? args[2] : "{}";
                    if (jsonArg.StartsWith("@")) jsonArg = File.ReadAllText(jsonArg[1..]);
                    var argObj = JsonNode.Parse(jsonArg)?.AsObject() ?? new JsonObject();
                    PrintJson(ToolHandlers.ExecuteTool(toolName, argObj));
                    return 0;
                }

                case "setup":
                {
                    var opts = new SetupOptions();
                    for (int i = 1; i < args.Length; i++)
                    {
                        switch (args[i].ToLowerInvariant())
                        {
                            case "--auto": opts.Client = "auto"; break;
                            case "--all": opts.Client = "all"; break;
                            case "--dry-run": opts.DryRun = true; break;
                            case "--json": opts.JsonOutput = true; break;
                            case "--client" when i + 1 < args.Length: opts.Client = args[++i]; break;
                            default:
                                if (!args[i].StartsWith('-')) opts.Client = args[i];
                                break;
                        }
                    }
                    var rep = SetupInstaller.Run(opts);
                    if (opts.JsonOutput)
                        PrintJson(JsonSerializer.SerializeToNode(rep, ToolHandlers.JsonOpts)!);
                    else
                        SetupInstaller.PrintHumanSummary(rep);
                    return rep.Clients.Any(c => c.Status == "Error") ? 1 : 0;
                }

                case "audit-edb":
                {
                    if (args.Length < 2) { Console.Error.WriteLine("Usage: etabs-ai-mcp audit-edb <model.edb> [codePackId] [city] [outReportDir] [--event-log <file.events.jsonl>]"); return 2; }
                    string edb = args[1];
                    string codePack = "sbc-301-304";
                    string city = "Jeddah";
                    string? outDirArg = null;
                    string? eventLogPath = null;
                    var pos = new List<string>();
                    for (int i = 2; i < args.Length; i++)
                    {
                        if (args[i].Equals("--event-log", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                            eventLogPath = args[++i];
                        else
                            pos.Add(args[i]);
                    }
                    if (pos.Count >= 1) codePack = pos[0];
                    if (pos.Count >= 2) city = pos[1];
                    if (pos.Count >= 3) outDirArg = pos[2];

                    string outDir = outDirArg ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(edb))!, "etabs_qa_report");
                    Directory.CreateDirectory(outDir);
                    string auditJson = Path.Combine(outDir, "qa_audit.json");

                    var auditArgs = new JsonObject
                    {
                        ["edbPath"] = edb,
                        ["codePackId"] = codePack,
                        ["city"] = city,
                        ["runAnalysisAndDesign"] = true,
                        ["autoScaleResponseSpectrum"] = true,
                        ["outputAuditJsonPath"] = auditJson
                    };
                    if (!string.IsNullOrWhiteSpace(eventLogPath))
                    {
                        auditArgs["eventLogPath"] = eventLogPath;
                        auditArgs["finishEventLog"] = true;
                    }
                    var auditRes = ToolHandlers.HandleEtabsRunAndAudit(auditArgs);
                    var repRes = ToolHandlers.HandleEtabsGenerateReport(new JsonObject
                    {
                        ["auditJsonPath"] = auditJson,
                        ["outputDir"] = outDir
                    });
                    PrintJson(new JsonObject { ["audit"] = auditRes, ["reports"] = repRes });
                    return 0;
                }

                case "--help":
                case "-h":
                case "help":
                    PrintHelp();
                    return 0;

                default:
                    Console.Error.WriteLine($"Unknown command: {cmd}");
                    PrintHelp();
                    return 2;
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"ERROR: {ex.Message}");
            return 1;
        }
    }

    private static void PrintJson(JsonNode node)
        => Console.WriteLine(node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

    private static void PrintHelp()
    {
        Console.WriteLine("""
ETABS AI Studio (v2.0.0) — Universal C# (.NET 8) MCP Server & Structural QA Engine for CSI ETABS 20-23

USAGE:
  etabs-ai-mcp                      Start MCP JSON-RPC 2.0 stdio server (Antigravity / Claude / Cursor / Codex)
  etabs-ai-mcp status               Check installed ETABS versions, live instance, and available code packs
  etabs-ai-mcp list-codes           List all building code packs (SBC, ACI/ASCE, ECP) and city presets
  etabs-ai-mcp call <tool> <json>   Invoke any of the 10 MCP tools directly from CLI (pass @file.json for file input)
  etabs-ai-mcp setup [--auto|--client <name>|--all] [--dry-run] [--json]
                                    Auto-connect this tool as a plugin/MCP server in Antigravity,
                                    Claude Desktop/Code, Cursor, Windsurf, Gemini CLI, and Codex
  etabs-ai-mcp audit-edb <file.edb> [codePackId] [city] [outDir] [--event-log <file.events.jsonl>]
                                    Run full 10-point QA & building-code audit on an existing ETABS model
""");
    }
}
