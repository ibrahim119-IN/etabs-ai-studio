using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace EtabsAiStudio.Mcp;

/// <summary>
/// Universal Model Context Protocol (MCP) JSON-RPC 2.0 stdio server (v2.0.0).
/// Works seamlessly with Antigravity, Claude Desktop/Code, Cursor, Windsurf, Codex, and Gemini CLI.
/// Supports protocol versions 2024-11-05 and 2025-03-26.
/// </summary>
public sealed class McpServer
{
    public const string ServerName = "etabs-ai-studio";
    public const string ServerVersion = "2.1.0";

    public static async Task RunStdioAsync(TextReader input, TextWriter output)
    {
        while (true)
        {
            string? line = await input.ReadLineAsync();
            if (line == null) break;
            if (string.IsNullOrWhiteSpace(line)) continue;

            string? response = ProcessJsonRpcMessage(line);
            if (response != null)
            {
                await output.WriteLineAsync(response);
                await output.FlushAsync();
            }
        }
    }

    public static string? ProcessJsonRpcMessage(string jsonLine)
    {
        JsonNode? idNode = null;
        try
        {
            jsonLine = jsonLine.TrimStart('\uFEFF', ' ', '\t', '\r');
            var req = JsonNode.Parse(jsonLine)?.AsObject();
            if (req == null) return null;

            idNode = req["id"]?.DeepClone();
            string method = req["method"]?.GetValue<string>() ?? "";

            // Notifications (no id) must not receive a JSON-RPC response
            if (idNode == null && method.StartsWith("notifications/", StringComparison.Ordinal))
                return null;

            JsonNode result = method switch
            {
                "initialize" => HandleInitialize(req["params"]?.AsObject()),
                "ping" => new JsonObject(),
                "tools/list" => BuildToolsList(),
                "tools/call" => HandleToolsCall(req["params"]?.AsObject()),
                _ => throw new NotSupportedException($"Method not found: {method}")
            };

            var resp = new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = idNode,
                ["result"] = result
            };
            return resp.ToJsonString();
        }
        catch (NotSupportedException nse)
        {
            if (idNode == null) return null;
            return MakeError(idNode, -32601, nse.Message);
        }
        catch (Exception ex)
        {
            if (idNode == null) return null;
            return MakeError(idNode, -32603, ex.Message);
        }
    }

    private static JsonObject HandleInitialize(JsonObject? p)
    {
        string clientProto = p?["protocolVersion"]?.GetValue<string>() ?? "2024-11-05";
        return new JsonObject
        {
            ["protocolVersion"] = clientProto,
            ["capabilities"] = new JsonObject
            {
                ["tools"] = new JsonObject { ["listChanged"] = false }
            },
            ["serverInfo"] = new JsonObject
            {
                ["name"] = ServerName,
                ["version"] = ServerVersion
            },
            ["instructions"] = "ETABS AI Studio v2.1.0: ALWAYS follow the 4-stage workflow: (1) dxf_inspect_layers -> (2) dxf_build_clean_spec (Gate 0 MUST pass + inspect rendered PNGs) -> (3) etabs_build_model + etabs_apply_code_loads -> (4) etabs_run_and_audit (READ-ONLY safe by default; never overwrites original .edb; runs analysis on a safe copy when opted in; never issues false PASS on empty tables, N/C punching, or unverified wall/steel design) + (optional engineer-approved etabs_update_sections) + etabs_generate_report."
        };
    }

    private static JsonObject HandleToolsCall(JsonObject? p)
    {
        string name = p?["name"]?.GetValue<string>() ?? throw new ArgumentException("Missing tool name.");
        var args = p?["arguments"]?.AsObject() ?? new JsonObject();

        try
        {
            JsonNode payload = ToolHandlers.ExecuteTool(name, args);
            string text = payload.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
            return new JsonObject
            {
                ["content"] = new JsonArray
                {
                    new JsonObject { ["type"] = "text", ["text"] = text }
                },
                ["isError"] = false
            };
        }
        catch (Exception ex)
        {
            return new JsonObject
            {
                ["content"] = new JsonArray
                {
                    new JsonObject { ["type"] = "text", ["text"] = $"ERROR in {name}: {ex.Message}" }
                },
                ["isError"] = true
            };
        }
    }

    public static JsonObject BuildToolsList()
    {
        var tools = new JsonArray
        {
            ToolDef("etabs_status",
                "Check installed CSI ETABS versions (20/21/22/23), probe any running ETABS instance, and list available building code packs.",
                new JsonObject { ["type"] = "object", ["properties"] = new JsonObject() }),

            ToolDef("code_list_packs",
                "List all available building code packs (UAE ADIBC/DM, SBC 301/304, ACI 318-19 / ASCE 7-22, ECP 203/201) with city seismic, wind & load combination presets.",
                new JsonObject { ["type"] = "object", ["properties"] = new JsonObject() }),

            ToolDef("dxf_inspect_layers",
                "Inspect one or more structural CAD DXF files: auto-detect units, bounding box, entity counts, and suggested layer-to-role mapping.",
                ObjSchema(new Dictionary<string, JsonObject>
                {
                    ["dxfPaths"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" }, ["description"] = "List of absolute DXF file paths." },
                    ["isTieBeamLevel"] = new JsonObject { ["type"] = "boolean", ["description"] = "Set true if inspecting a tie-beam / foundation-beam plan." }
                }, ["dxfPaths"])),

            ToolDef("dxf_build_clean_spec",
                "Run the algorithmic AutoTopologyEngine across multi-story DXFs: unifies flush beam/column offsets, preserves continuous unbroken girder spans (0 RIGID_ARM, 0 mid-bay splits), verifies vertical plumbness & planted columns, runs blocking Gate 0 (10 invariants), saves model_spec.json, renders high-res PNG floor plans, and optionally streams live build-events/1 logs.",
                ObjSchema(new Dictionary<string, JsonObject>
                {
                    ["projectName"] = new JsonObject { ["type"] = "string" },
                    ["outputDir"] = new JsonObject { ["type"] = "string", ["description"] = "Output folder for model_spec.json and plan_renders/*.png." },
                    ["codePackId"] = new JsonObject { ["type"] = "string", ["description"] = "Code pack ID (e.g., sbc-301-304, uae-adibc-asce-7, aci-318-19-asce-7-22, ecp-203-201)." },
                    ["city"] = new JsonObject { ["type"] = "string", ["description"] = "City hazard preset (e.g., AbuDhabi, Dubai, Jeddah, Riyadh, Madinah, Cairo)." },
                    ["concreteFcuMpa"] = new JsonObject { ["type"] = "number", ["description"] = "Cube compressive strength fcu in MPa (e.g. 35 -> f'c=28 MPa)." },
                    ["rebarFyMpa"] = new JsonObject { ["type"] = "number", ["description"] = "Rebar yield strength fy in MPa (default 420)." },
                    ["eventLogPath"] = new JsonObject { ["type"] = "string", ["description"] = "Optional .events.jsonl path for live build-events/1 replay recording." },
                    ["resetEventLog"] = new JsonObject { ["type"] = "boolean", ["description"] = "Set true to start a fresh .events.jsonl file." },
                    ["stories"] = new JsonObject
                    {
                        ["type"] = "array",
                        ["description"] = "Ordered bottom-to-top list of stories.",
                        ["items"] = new JsonObject
                        {
                            ["type"] = "object",
                            ["properties"] = new JsonObject
                            {
                                ["storyName"] = new JsonObject { ["type"] = "string" },
                                ["heightM"] = new JsonObject { ["type"] = "number" },
                                ["dxfPath"] = new JsonObject { ["type"] = "string" },
                                ["isTieBeamLevel"] = new JsonObject { ["type"] = "boolean" },
                                ["isRoof"] = new JsonObject { ["type"] = "boolean" },
                                ["liveLoadKnM2"] = new JsonObject { ["type"] = "number", ["description"] = "Optional per-story live load override (kN/m2)." },
                                ["floorCoverKnM2"] = new JsonObject { ["type"] = "number", ["description"] = "Optional per-story floor finish override (kN/m2)." },
                                ["partitionsKnM2"] = new JsonObject { ["type"] = "number", ["description"] = "Optional per-story partition SDL override (kN/m2)." }
                            },
                            ["required"] = new JsonArray("storyName", "heightM", "dxfPath")
                        }
                    }
                }, ["stories"])),

            ToolDef("spec_validate_gate0",
                "Run all 10 blocking Gate 0 structural topology & continuity invariants on an existing model_spec.json.",
                ObjSchema(new Dictionary<string, JsonObject>
                {
                    ["specPath"] = new JsonObject { ["type"] = "string" },
                    ["minBeamLengthM"] = new JsonObject { ["type"] = "number" },
                    ["eventLogPath"] = new JsonObject { ["type"] = "string" },
                    ["resetEventLog"] = new JsonObject { ["type"] = "boolean" }
                }, ["specPath"])),

            ToolDef("etabs_build_model",
                "Build a Gate-0-verified model_spec.json in CSI ETABS with Rigid Zone Over Columns (Yes), End Length Offsets (Auto, RZ=0.50), CAD flush Insertion Points (NoTransform=Yes), continuous unbroken beams with Frame Auto Mesh (AtIntJoints+AtIntersect), secondary T-joint M33 releases, explicit Slab Openings, and Floor/Wall Auto-Mesh.",
                ObjSchema(new Dictionary<string, JsonObject>
                {
                    ["specPath"] = new JsonObject { ["type"] = "string" },
                    ["outputEdbPath"] = new JsonObject { ["type"] = "string" },
                    ["keepEtabsOpen"] = new JsonObject { ["type"] = "boolean" },
                    ["eventLogPath"] = new JsonObject { ["type"] = "string" }
                }, ["specPath", "outputEdbPath"])),

            ToolDef("etabs_apply_code_loads",
                "Apply building code gravity loads (with per-story overrides), exact full/partial wall line loads, Mass Source, Iterative P-Delta, dual ±Ecc Auto Seismic (EQX/EQX_M/EQY/EQY_M), Response Spectrum (RS_X/RS_Y), Modal (64 modes), Auto Wind, Design Preferences, and authentic code-pack ULS/SLS/Envelope combinations (SBC/ACI/ECP).",
                ObjSchema(new Dictionary<string, JsonObject>
                {
                    ["specPath"] = new JsonObject { ["type"] = "string" },
                    ["edbPath"] = new JsonObject { ["type"] = "string" },
                    ["codePackId"] = new JsonObject { ["type"] = "string" },
                    ["city"] = new JsonObject { ["type"] = "string" },
                    ["keepEtabsOpen"] = new JsonObject { ["type"] = "boolean" },
                    ["eventLogPath"] = new JsonObject { ["type"] = "string" }
                }, ["specPath", "edbPath"])),

            ToolDef("etabs_update_sections",
                "Apply engineer-approved concrete column or beam section upgrades inside CSI ETABS (creates new sections with RigidZone=Yes and code-pack cracked modifiers, reassigns target frame names or bulk old-section groups, saves safely, and logs live 'modified' events).",
                ObjSchema(new Dictionary<string, JsonObject>
                {
                    ["edbPath"] = new JsonObject { ["type"] = "string", ["description"] = "Path to input .edb model (optional if already open)." },
                    ["outputEdbPath"] = new JsonObject { ["type"] = "string", ["description"] = "Optional separate output .edb path so original model is preserved." },
                    ["codePackId"] = new JsonObject { ["type"] = "string", ["description"] = "Code pack ID for cracked stiffness modifiers (default sbc-301-304)." },
                    ["keepEtabsOpen"] = new JsonObject { ["type"] = "boolean" },
                    ["eventLogPath"] = new JsonObject { ["type"] = "string" },
                    ["upgrades"] = new JsonObject
                    {
                        ["type"] = "array",
                        ["description"] = "List of section upgrade operations.",
                        ["items"] = new JsonObject
                        {
                            ["type"] = "object",
                            ["properties"] = new JsonObject
                            {
                                ["frameNames"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" } },
                                ["oldSectionName"] = new JsonObject { ["type"] = "string" },
                                ["storyFilter"] = new JsonObject { ["type"] = "string" },
                                ["newSectionName"] = new JsonObject { ["type"] = "string" },
                                ["widthM"] = new JsonObject { ["type"] = "number" },
                                ["depthM"] = new JsonObject { ["type"] = "number" },
                                ["isCircular"] = new JsonObject { ["type"] = "boolean" },
                                ["isColumn"] = new JsonObject { ["type"] = "boolean" },
                                ["concreteMaterial"] = new JsonObject { ["type"] = "string" }
                            },
                            ["required"] = new JsonArray("newSectionName")
                        }
                    }
                }, ["upgrades"])),

            ToolDef("etabs_run_and_audit",
                "Safe Read-Only-by-Default Structural QA & Code Auditor (v2.1.0). By default (readOnly=true, runAnalysisAndDesign=false) strictly reads existing results without unlocking, mutating, or saving the original .edb. When runAnalysisAndDesign=true, defaults to analyzing a safe copy (_audit_copy.edb). Dynamically discovers ANY seismic case names (not just EQX/RS_X), reads model Cd/Ie & active Concrete/Steel/ShearWall codes directly from ETABS, audits Columns, Beams, Shear Walls, Steel Frames & Punching Shear (never counting N/C or empty tables as PASS).",
                ObjSchema(new Dictionary<string, JsonObject>
                {
                    ["edbPath"] = new JsonObject { ["type"] = "string", ["description"] = "Path to .edb model (optional if auditing currently open ETABS model)." },
                    ["specPath"] = new JsonObject { ["type"] = "string" },
                    ["codePackId"] = new JsonObject { ["type"] = "string", ["description"] = "Optional code pack ID (e.g., uae-adibc-asce-7, sbc-301-304, aci-318-19-asce-7-22, ecp-203-201). Omit to audit using model-native settings." },
                    ["city"] = new JsonObject { ["type"] = "string" },
                    ["readOnly"] = new JsonObject { ["type"] = "boolean", ["description"] = "Default true when runAnalysisAndDesign=false. Strictly prevents unlocking, mutating, or saving the .edb." },
                    ["runAnalysisAndDesign"] = new JsonObject { ["type"] = "boolean", ["description"] = "Default false. Set true to run ETABS analysis and design (runs on a safe copy by default when edbPath is given)." },
                    ["workOnCopy"] = new JsonObject { ["type"] = "boolean", ["description"] = "Default true. Copies edbPath to outputEdbPath (or *_audit_copy.edb) before running analysis so the original .edb is untouched." },
                    ["outputEdbPath"] = new JsonObject { ["type"] = "string", ["description"] = "Optional path for the working/saved copy." },
                    ["allowModelModifications"] = new JsonObject { ["type"] = "boolean", ["description"] = "Default false. Explicit opt-in to unlock model and escalate Modal modes / scale RS during analysis." },
                    ["autoScaleResponseSpectrum"] = new JsonObject { ["type"] = "boolean", ["description"] = "Default false. Honored ONLY when allowModelModifications=true." },
                    ["saveChanges"] = new JsonObject { ["type"] = "boolean", ["description"] = "Default false. Explicit opt-in to save after non-readonly run." },
                    ["cdOverride"] = new JsonObject { ["type"] = "number", ["description"] = "Optional explicit Cd deflection amplification factor override." },
                    ["ieOverride"] = new JsonObject { ["type"] = "number", ["description"] = "Optional explicit Ie seismic importance factor override." },
                    ["driftLimitOverride"] = new JsonObject { ["type"] = "number", ["description"] = "Optional explicit allowable inelastic story drift ratio (e.g. 0.020 or 0.015)." },
                    ["outputAuditJsonPath"] = new JsonObject { ["type"] = "string" },
                    ["keepEtabsOpen"] = new JsonObject { ["type"] = "boolean" },
                    ["eventLogPath"] = new JsonObject { ["type"] = "string" },
                    ["finishEventLog"] = new JsonObject { ["type"] = "boolean" }
                }, Array.Empty<string>())),

            ToolDef("etabs_generate_report",
                "Generate a client-ready Engineering QA & Code Compliance Report in Markdown (.md) and standalone printable HTML (.html) with embedded visual floor plans.",
                ObjSchema(new Dictionary<string, JsonObject>
                {
                    ["auditJsonPath"] = new JsonObject { ["type"] = "string" },
                    ["specPath"] = new JsonObject { ["type"] = "string" },
                    ["outputDir"] = new JsonObject { ["type"] = "string" },
                    ["planImagePaths"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" } }
                }, ["auditJsonPath"]))
        };

        return new JsonObject { ["tools"] = tools };
    }

    private static JsonObject ToolDef(string name, string desc, JsonObject schema) => new()
    {
        ["name"] = name,
        ["description"] = desc,
        ["inputSchema"] = schema
    };

    private static JsonObject ObjSchema(Dictionary<string, JsonObject> props, string[] required)
    {
        var pObj = new JsonObject();
        foreach (var kv in props) pObj[kv.Key] = kv.Value;
        var reqArr = new JsonArray();
        foreach (var r in required) reqArr.Add(r);
        return new JsonObject
        {
            ["type"] = "object",
            ["properties"] = pObj,
            ["required"] = reqArr
        };
    }

    private static string MakeError(JsonNode id, int code, string message) => new JsonObject
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id,
        ["error"] = new JsonObject { ["code"] = code, ["message"] = message }
    }.ToJsonString();
}
