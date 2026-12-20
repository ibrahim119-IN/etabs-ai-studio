# ETABS AI Studio (`v1.0.0`)

**Open-Source Universal MCP Server & Structural QA Engine for CSI ETABS 20 / 21 / 22 / 23**  
Connect **any AI assistant** (Antigravity, Claude Desktop, Claude Code, Cursor, Windsurf, OpenAI Codex, Gemini CLI) directly to **CSI ETABS** on Windows to build clean structural models from CAD DXF files, apply building-code loads (**SBC 301/304**, **ACI 318-19 / ASCE 7**, **ECP 203/201**), run analysis & concrete design, and audit any `.edb` model for safety and code compliance.

> **أداة مفتوحة المصدر ومجانية لكل المهندسين الإنشائيين** — تعمل مباشرةً بدون خبرة برمجية وبدون تثبيت أي بيئة برمجة (نسخة `Self-Contained` جاهزة للتشغيل الفوري). اربطها بأي ذكاء اصطناعي ليبني موديل **CSI ETABS** نظيفاً من ملفات الـ DXF، ويمنع تقطيع الكاميرات الحاملة، ويفعّل `Rigid Zone Over Columns` و `End Length Offsets`، ويطبّق أحمال الكود (`السعودي SBC` / `المصري ECP` / `الأمريكي ACI`)، ويراجع أي موديل إيتابس ويصدر تقرير مراجعة هندسي شامل.

---

## التشغيل الفوري للمهندسين (بدون برمجة وبدون .NET)

### 1) التحميل (Download)
1. افتح صفحة الإصدارات: **[GitHub Releases — Latest (`v1.0.0`)](https://github.com/ibrahim119-IN/etabs-ai-studio/releases/latest)**
2. حمّل الملف الجاهز: **`etabs-ai-studio-v1.0.0-win-x64.zip`**
3. فك الضغط في أي مسار ثابت على جهازك (مثلاً: `C:\Tools\etabs-ai-studio`).

### 2) ربط الأداة بالذكاء الاصطناعي (اختر أسهل طريقة لك)

#### الطريقة الأولى — بضغطة واحدة (1-Click Setup)
اضغط مرتين على الملف **`Setup-ETABS-AI.bat`** داخل الفولدر بعد فك الضغط.  
سيقوم تلقائياً بالتعرف على برامج الـ AI المثبّتة على جهازك (Antigravity / Claude Desktop / Claude Code / Cursor / Windsurf / Codex / Gemini CLI) وتثبيت الأداة وربطها ببرنامج ETABS 20–23 فوراً!

#### الطريقة الثانية — أخبر الـ AI مباشرة (بدون لمس أي إعدادات!)
فقط افتح أي AI تستخدمه وانسخ له هذه الرسالة (مع وضع مسار الفولدر الذي فككت فيه الضغط):

> ثبّت أداة **ETABS AI Studio** الموجودة في المسار `C:\Tools\etabs-ai-studio` واربط نفسك بها كـ Plugin / MCP Server حسب التعليمات في ملف `AI_SETUP.md` بداخل الفولدر، ثم تأكد من ربطها ببرنامج الإيتابس عندي وعرّفني أول ما تجهز.

**English Prompt (for any AI assistant):**
> Install and connect **ETABS AI Studio** from `C:\Tools\etabs-ai-studio` as my ETABS plugin / MCP server by following `AI_SETUP.md` inside that folder, then verify ETABS detection and tell me when it is ready.

> **ملاحظة لمستخدمي Antigravity:** بعد التثبيت، افتح `Plugins` وفعّل **`etabs-ai-studio`** (أو أعد فتح Antigravity إذا كان مفتوحاً).

---

## Key Capabilities

1. **100% Algorithmic DXF Topology Engine (`AutoTopologyEngine`):**
   - Auto-detects DXF units (`mm`, `cm`, `m`) and classifies layers (`Columns`, `Drop/Tie Beams`, `Hidden Beams`, `Solid / Ribbed Hordi X,Y,XY / Flat Slabs`, `Shear Walls`, `Openings`).
   - Automatically unifies flush-face drafting offsets (`10–35 cm` between drop beams, hidden beams, and perimeter columns) onto canonical structural grids with **100% vertical column plumbness** and **exact planted-column seating**.
   - **Never splits supporting girders mid-bay:** Every girder stays ONE unbroken continuous span from column-below to column-below, with automatic `M33` pin releases ONLY on pure secondary-to-girder T-junction ends.
   - **Zero `RIGID_ARM` stubs, zero double parallel beams, zero micro-fragments.**

2. **Blocking Gate 0 Validator (10 Structural Invariants) + Visual Floor Plans:**
   - Enforces `CHK01..CHK10` before any geometry is sent to ETABS.
   - Renders crisp 2200px PNG wireframes of every floor via SkiaSharp so the AI and engineer visually inspect every joint first.

3. **Native CSI ETABS 20–23 Builder (`ETABSv1.dll` Dynamic Binding):**
   - Automatically discovers legally installed CSI ETABS (`23 / 22 / 21 / 20` or `ETABS_INSTALL_DIR`). Never redistributes proprietary CSI DLLs.
   - Enables **`Include Automatic Rigid Zone Area Over Column` (`RigidZone = Yes`)** on concrete column sections, **`End Length Offsets` (`Auto, RZ = 0.50`)**, CAD flush-face **`Insertion Points` (`NoTransform = Yes`)**, and **`Floor Auto Mesh` (`Auto Cookie Cut 0.80 m`)**.
   - Preserves `Beam J = 1.0` per ACI 318 / SBC 304 Table 6.6.3.1.1(a).

4. **Modular Building Code Packs (`codes/*.json`):**
   - **`sbc-301-304`**: Saudi Building Code (**SBC 301-18 / SBC 304-18 / ACI 318-14**) with 12 Saudi cities (`Jeddah, Makkah, Madinah, Riyadh, Dammam, Khobar, Taif, Yanbu, Abha, Jazan, Tabuk, NEOM`).
   - **`aci-318-19-asce-7-22`**: International Concrete & Loading (`ACI 318-19 / ASCE 7-16/22`, `Dubai, Doha, LowSeis, ModSeis`).
   - **`ecp-203-201`**: Egyptian Code (`ECP 203-2020 / ECP 201-2012`, `Cairo, Alexandria, NewCapital, Sinai`).
   - Add any new country/city simply by dropping a JSON file into `dist/codes/`.

5. **10-Point ETABS QA Auditor & Report Generator (Works on ANY Existing `.edb` Model!):**
   - Audits geometry integrity (`RIGID_ARM`, micro-beams, Rigid Zone Over Columns, End Length Offsets), ETABS `Analysis Messages`, gravity vertical equilibrium, auto-escalating Modal mass (`>= 90%`), auto-scaling Dynamic Response Spectrum (`RS` vs Static `EQ`), Story Drifts, Torsional Irregularity (`Max/Avg Drift`), peak service deflections, and Concrete Beam/Column design failures.
   - Outputs both `Structural_QA_Report.md` and standalone printable `Structural_QA_Report.html` with embedded floor plans.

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

## Manual MCP Config & Standalone CLI

### Universal MCP Snippet (Claude Desktop / Cursor / Windsurf / Gemini CLI / Antigravity)
```json
{
  "mcpServers": {
    "etabs-ai-studio": {
      "command": "C:\\Tools\\etabs-ai-studio\\dist\\etabs-ai-mcp.exe",
      "args": ["--mcp"]
    }
  }
}
```

### Standalone CLI Usage (Works Even Without an AI Client!)
```powershell
.\dist\etabs-ai-mcp.exe status
.\dist\etabs-ai-mcp.exe list-codes
.\dist\etabs-ai-mcp.exe setup --auto
.\dist\etabs-ai-mcp.exe audit-edb "C:\Projects\MyTower.edb" sbc-301-304 Riyadh
```

---

## Building From Source (For Developers)

Requirements: Windows x64, **.NET 8+ SDK**, and **CSI ETABS 20–23** installed locally (for `ETABSv1.dll` reference).

```powershell
# Run all xUnit tests and build a lightweight binary
powershell -ExecutionPolicy Bypass -File .\install.ps1

# Build a 100% self-contained single-file release zip (zero .NET required on target PCs)
powershell -ExecutionPolicy Bypass -File .\install.ps1 -SelfContained -PackageReleaseZip

# Build & install directly into Antigravity plugins
powershell -ExecutionPolicy Bypass -File .\install.ps1 -SelfContained -InstallAntigravity
```

---

## License & Engineering Responsibility Notice
Licensed under the **MIT License** ([LICENSE](LICENSE)).  
`etabs-ai-studio` is an AI structural modeling copilot and automated QA auditor. Final structural review, detailing, long-term cracked deflection checks, foundation design, and engineering sign-off always remain the responsibility of the licensed structural engineer of record.
