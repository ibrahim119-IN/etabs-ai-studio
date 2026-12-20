# ETABS AI Studio (`v1.0.0`)

**Universal C# (.NET 8) MCP Server & Structural QA Engine for CSI ETABS 20 / 21 / 22 / 23**  
Connect **any AI assistant** (Antigravity, Claude Desktop/Code, Cursor, Windsurf, Codex, Gemini CLI) directly to **CSI ETABS** on Windows to build clean structural models from CAD DXF files, apply building-code loads (**SBC 301/304**, **ACI 318-19 / ASCE 7**, **ECP 203/201**), run analysis & design, and audit any `.edb` model for safety and code compliance.

> **أداة مفتوحة وموحدة لكل المهندسين الإنشائيين** لربط أي ذكاء اصطناعي مباشرةً ببرنامج **CSI ETABS** عبر بروتوكول **MCP** — تنظف مخططات الـ DXF تلقائياً، توحد المحاور وتمنع تقطيع الكاميرات الحاملة، تفعّل `Rigid Zone Over Columns` و`End Length Offsets`، تطبق أحمال الأكواد (`الكود السعودي SBC` / `المصري ECP` / `الأمريكي ACI`)، وتفحص أي موديل إيتابس بالكامل وتصدر تقرير مراجعة هندسي جاهز.

---

## Key Capabilities

1. **100% Algorithmic DXF Topology Engine (`AutoTopologyEngine`):**
   - Auto-detects DXF units (`mm`, `cm`, `m`) and classifies layers (`Columns`, `Drop/Tie Beams`, `Hidden Beams`, `Solid/Hordi X/Y/XY/Flat Slabs`, `Shear Walls`, `Openings`).
   - Automatically unifies flush-face drafting offsets (`10–35 cm` between `B20x60`, `HB40x40`, `HB80x40`, and perimeter columns) onto canonical structural grids with **100% vertical column plumbness** and **exact planted-column seating**.
   - **Never splits supporting girders mid-bay:** Every girder stays ONE unbroken continuous span from column-below to column-below, with automatic `M33` pin releases ONLY on pure secondary-to-girder T-junction ends.
   - **Zero `RIGID_ARM` stubs, zero double parallel beams, zero micro-fragments.**

2. **Blocking Gate 0 Validator (10 Structural Invariants) + SkiaSharp Visual Wireframes:**
   - Enforces `CHK01..CHK10` before any geometry is sent to ETABS.
   - Renders crisp 2200px PNG wireframes of every floor so the AI and engineer visually verify every joint first.

3. **Native CSI ETABS 20–23 Builder (`ETABSv1.dll`):**
   - Dynamically discovers installed ETABS (`23 / 22 / 21 / 20` or `ETABS_INSTALL_DIR`).
   - Enables **`Include Automatic Rigid Zone Area Over Column` (`RigidZone = Yes`)** on concrete column sections, **`End Length Offsets` (`Auto, RZ = 0.50`)**, CAD flush **`Insertion Points` (`NoTransform = Yes`)**, **`Frame Auto Mesh (AtIntJoints & AtIntersect)`**, and **`Floor Auto Mesh (Auto Cookie Cut 0.80 m)`**.

4. **Modular Building Code Packs (`codes/*.json`):**
   - **`sbc-301-304`**: Saudi Building Code (**SBC 301-18 / SBC 304-18 / ACI 318-14**) with 12 Saudi city seismic & wind presets (`Jeddah, Riyadh, Makkah, Madinah, Dammam, Khobar, Taif, Yanbu, Abha, Jazan, Tabuk, NEOM`).
   - **`aci-318-19-asce-7-22`**: International Concrete & Loading (`ACI 318-19 / ASCE 7`).
   - **`ecp-203-201`**: Egyptian Code (`ECP 203-2020 / ECP 201-2012`, `Cairo, Alexandria, NewCapital, Sinai`).

5. **10-Point ETABS QA Auditor & Report Generator (Works on ANY `.edb` Model!):**
   - Audits geometry integrity (`RIGID_ARM`, micro-beams, Rigid Zone Over Columns, End Length Offsets), ETABS `Analysis Messages`, gravity vertical equilibrium, auto-escalating Modal mass (`>= 90%`), auto-scaling Dynamic Response Spectrum (`RS` vs Static `EQ`), Story Drifts, Torsional Irregularity (`Max/Avg Drift`), peak service deflections, and Concrete Beam/Column design failures.
   - Outputs both `Structural_QA_Report.md` and standalone printable `Structural_QA_Report.html`.

---

## MCP Tools Exposed (9 Tools)

| Tool | Purpose |
|---|---|
| `etabs_status` | Detect installed ETABS versions, live running instance, and available code packs |
| `code_list_packs` | List building code packs and city seismic/wind presets |
| `dxf_inspect_layers` | Inspect DXF units, bounding boxes, and auto-detected structural layers |
| `dxf_build_clean_spec` | Run algorithmic topology cleaner, blocking Gate 0, and SkiaSharp PNG renders |
| `spec_validate_gate0` | Re-validate any `model_spec.json` against all 10 Gate 0 invariants |
| `etabs_build_model` | Build clean continuous model in ETABS with Rigid Zone Over Columns & ELO |
| `etabs_apply_code_loads` | Apply gravity, exact partial wall loads, seismic, RS, wind, mass source & combos |
| `etabs_run_and_audit` | Run analysis, auto-scale RS, run concrete design, and perform 10-point QA audit |
| `etabs_generate_report` | Generate Markdown + printable HTML Engineering QA Report with embedded plans |

---

## Quick Install (Windows x64 + CSI ETABS 20–23)

```powershell
# Build, run all xUnit tests, and publish dist\etabs-ai-mcp.exe
.\install.ps1

# Optional: also auto-install as an Antigravity plugin or Claude Desktop MCP server
.\install.ps1 -InstallAntigravity
.\install.ps1 -InstallClaudeDesktop

# Optional: publish a standalone zero-runtime-needed .exe (bundles .NET 8 inside)
.\install.ps1 -SelfContained
```

### Connect to Any AI Assistant (MCP Config)
Add to **Antigravity**, **Claude Desktop / Claude Code**, **Cursor**, **Windsurf**, or **Gemini CLI**:
```json
{
  "mcpServers": {
    "etabs-ai-studio": {
      "command": "C:\\path\\to\\etabs-ai-studio\\dist\\etabs-ai-mcp.exe",
      "args": ["--mcp"]
    }
  }
}
```

### Standalone CLI Usage
```powershell
.\dist\etabs-ai-mcp.exe status
.\dist\etabs-ai-mcp.exe list-codes
.\dist\etabs-ai-mcp.exe audit-edb "C:\Projects\MyTower.edb" sbc-301-304 Riyadh
```

---

## Engineering Responsibility Notice
`etabs-ai-studio` is an AI structural modeling copilot and automated QA auditor. Final structural review, detailing, long-term deflection checks, foundation design, and code sign-off remain the responsibility of the licensed structural engineer of record.
