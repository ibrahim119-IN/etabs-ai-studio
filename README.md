# ETABS AI Studio (`v2.1.0`) — XMindWorks Open-Source Release #02

[![Core CI & QA Unit Tests](https://github.com/ibrahim119-IN/etabs-ai-studio/actions/workflows/ci.yml/badge.svg)](https://github.com/ibrahim119-IN/etabs-ai-studio/actions/workflows/ci.yml)
[![License: AGPL v3](https://img.shields.io/badge/License-AGPL%20v3-blue.svg)](LICENSE)

**Open-Source (`GNU AGPLv3`) Universal MCP Server, Read-Only-Safe Structural QA Auditor & Live Event-Log Replay Studio for CSI ETABS 20 / 21 / 22 / 23**  
Connect **any AI assistant** (Google Antigravity, Claude Desktop, Claude Code, Cursor, Windsurf, OpenAI Codex, Gemini CLI) directly to **CSI ETABS** on Windows to clean CAD DXFs into unbroken structural grids, enforce 10 blocking Gate 0 invariants, build clean models with `Rigid Zone Over Columns` & `Frame Auto Mesh`, apply authentic **UAE (ADIBC Abu Dhabi / Dubai DM)**, **SBC 301/304**, **ACI 318-19 / ASCE 7-22**, or **ECP 203/201** loads + `P-Delta` + `±Ecc` seismic, run **read-only-safe, zero-false-pass QA audits** (Concrete Columns/Beams, Shear Wall Piers, Steel Frames, Punching Shear `N/C` accounting, dynamic seismic discovery, and model-native `Cd/Ie`), perform engineer-approved section upgrades with automatic backups, and export verifiable QA reports & 1080p replay films.

> **الإصدار المفتوح المصدر الثاني (#02) ضمن مجموعة XMindWorks — مرخّص بـ GNU AGPLv3 ومجاني بالكامل لكل المهندسين الإنشائيين** (نسخة `Self-Contained` جاهزة للتشغيل الفوري بدون برمجة وبدون تثبيت `.NET`). اربطه بأي ذكاء اصطناعي ليبني موديل **CSI ETABS** نظيفاً من الـ DXF بدون تقطيع الكاميرات الحاملة وبدون `RIGID_ARM` وهمية، مع `Rigid Zone Over Columns` و `Frame Auto Mesh` و `P-Delta` وأحمال الكود السعودي (`SBC`) والمصري (`ECP`) والأمريكي (`ACI`)، ومراجعة 10 نقاط حقيقية مع ترقية القطاعات بموافقة المهندس.

---

## التشغيل الفوري للمهندسين (بدون برمجة وبدون .NET)

### 1) التحميل (Download)
1. افتح صفحة الإصدارات: **[GitHub Releases — Latest (`v2.1.0`)](https://github.com/ibrahim119-IN/etabs-ai-studio/releases/latest)**
2. حمّل الملف الجاهز: **`etabs-ai-studio-v2.1.0-win-x64.zip`** (ومرفق معه ملف `SHA256SUMS.txt` للتحقق من مطابقة الملف التنفيذي)
3. فك الضغط في أي مسار ثابت على جهازك (مثلاً: `C:\Tools\etabs-ai-studio`).

### 2) ربط الأداة بالذكاء الاصطناعي (اختر أسهل طريقة لك)

#### الطريقة الأولى — بضغطة واحدة (1-Click Setup)
اضغط مرتين على الملف **`Setup-ETABS-AI.bat`** داخل الفولدر بعد فك الضغط.  
سيقوم تلقائياً بالتعرف على برامج الـ AI المثبّتة على جهازك (Antigravity / Claude Desktop / Claude Code / Cursor / Windsurf / Codex / Gemini CLI) وتثبيت الأداة وربطها ببرنامج ETABS 20–23 فوراً!

#### الطريقة الثانية — أخبر الـ AI مباشرة (بدون لمس أي إعدادات!)
افتح أي AI تستخدمه وانسخ له هذه الرسالة (مع وضع مسار الفولدر الذي فككت فيه الضغط):

> ثبّت أداة **ETABS AI Studio** الموجودة في المسار `C:\Tools\etabs-ai-studio` واربط نفسك بها كـ Plugin / MCP Server حسب التعليمات في ملف `AI_SETUP.md` بداخل الفولدر، ثم تأكد من ربطها ببرنامج الإيتابس عندي وعرّفني أول ما تجهز.

**English Prompt (for any AI assistant):**
> Install and connect **ETABS AI Studio** from `C:\Tools\etabs-ai-studio` as my ETABS plugin / MCP server by following `AI_SETUP.md` inside that folder, then verify ETABS detection and tell me when it is ready.

> **ملاحظة لمستخدمي Antigravity:** بعد التثبيت، افتح `Plugins` وفعّل **`etabs-ai-studio`** (أو أعد فتح Antigravity إذا كان مفتوحاً).

---

## Key Capabilities (`v2.1.0`)

1. **100% Algorithmic DXF Topology Engine (`AutoTopologyEngine`):**
   - Auto-detects DXF units (`mm`, `cm`, `m`) and classifies layers (`Columns`, `Drop/Tie Beams`, `Hidden Beams`, `Solid / Ribbed Hordi X,Y,XY / Flat Slabs`, `Shear Walls`, `Openings`).
   - Automatically unifies flush-face drafting offsets (`10–35 cm`) onto canonical structural grids with **100% vertical column plumbness** and **exact planted-column seating**.
   - **Never splits supporting girders mid-bay:** Every girder stays ONE unbroken continuous span from column-below to column-below, with automatic `M33` pin releases ONLY on pure secondary-to-girder T-junction ends.
   - **Zero `RIGID_ARM` stubs, zero double parallel beams, zero micro-fragments.**

2. **Blocking Gate 0 Validator (10 Structural Invariants) + Visual Floor Plans:**
   - Enforces `CHK01..CHK10` before any geometry is sent to CSI ETABS.
   - Renders crisp 2200px PNG wireframes of every floor via SkiaSharp so the AI and structural engineer visually inspect every joint before ETABS execution.

3. **Native CSI ETABS 20–23 Builder (`ETABSv1.dll` Dynamic Binding):**
   - Automatically discovers legally installed CSI ETABS (`23 / 22 / 21 / 20` or `ETABS_INSTALL_DIR`). Never redistributes proprietary CSI DLLs.
   - Enables **`Include Automatic Rigid Zone Area Over Column` (`RigidZone = Yes`)**, **`End Length Offsets` (`Auto, RZ = 0.50`)**, CAD flush-face **`Insertion Points` (`NoTransform = Yes`)**, explicit **`Frame Auto Mesh` (`AtIntJoints=Yes, AtIntersect=Yes`)**, **`Floor Auto Mesh` (`0.80 m`)**, **`Wall Auto Mesh` (`0.80 m`)**, explicit **Slab Openings (`Opening = True`)**, and configurable **Ribbed/Waffle (`Ribs`)** geometry.
   - Preserves `Beam J = 1.0` per ACI 318 / SBC 304 Table 6.6.3.1.1(a).

4. **Authentic Modular Building Code Packs (`codes/*.json`) + P-Delta + `±Ecc`:**
   - **`uae-adibc-asce-7`**: UAE Building Code (**ADIBC Abu Dhabi / Dubai DM — ACI 318-19 / ASCE 7-16**, `AbuDhabi, Dubai, Sharjah, AlAin, RasAlKhaimah, Fujairah`).
   - **`sbc-301-304`**: Saudi Building Code (**SBC 301-18 / SBC 304-18 / ACI 318-14**, `1.2D+1.6L`, 12 Saudi cities: `Jeddah, Makkah, Madinah, Riyadh, Dammam, Khobar, Taif, Yanbu, Abha, Jazan, Tabuk, NEOM`).
   - **`aci-318-19-asce-7-22`**: International Concrete & Loading (`ACI 318-19 / ASCE 7-22`, automatic graceful fallback to `ASCE 7-16` on older ETABS versions; `AbuDhabi, Dubai, Sharjah, Doha, LowSeis, ModSeis`).
   - **`ecp-203-201`**: Egyptian Code (**ECP 203-2020 / ECP 201-2012** with authentic `1.40D+1.60L` & `1.12D+0.25L±E` load combinations, `Cairo, Alexandria, NewCapital, Sinai`).
   - Supports per-story gravity load overrides (`liveLoadKnM2`, `floorCoverKnM2`, `partitionsKnM2`), Iterative `P-Delta`, and dual `±Ecc` static seismic (`EQX/EQX_M/EQY/EQY_M`).
   - **No Silent Jurisdiction Assumptions:** When auditing an external `.edb` without passing `codePackId`, `v2.1.0` audits using model-native settings (`auto-detected`) instead of silently assuming Saudi Arabia / Jeddah.

5. **Read-Only-Safe, Zero-False-Pass Structural QA Auditor (`v2.1.0`):**
   - **Strict Read-Only Default (`readOnly=true`, `allowModelModifications=false`, `saveChanges=false`):** Never unlocks, modifies, or saves your original `.edb` during audits. When `runAnalysisAndDesign=true`, automatically copies the model to `<name>_audit_copy.edb` (`workOnCopy=true`) or creates a timestamped `.backup_*.edb` first.
   - **Dynamic Seismic Discovery & Model-Native `Cd / Ie`:** Discovers ANY static seismic (`Quake`) and `ResponseSpectrum` load cases by ETABS OAPI type (works with `EX/EY/SPECX/SPECY/QX/QY`, not just `EQX/RS_X`), reads `Cd` and `Ie` directly from the model's Auto Seismic table first (with `cdOverride`/`ieOverride` support), and never gives `PASS` on empty drift tables.
   - **All-Discipline Zero-False-Pass Verification:** Reads active ETABS design codes directly (`DesignConcrete.GetCode`, `DesignSteel.GetCode`, `DatabaseTables.GetAvailableTables`), audits **Concrete Columns**, **Concrete Beams**, **Shear Wall Piers**, **Steel Frames**, and **Punching Shear** (separating `N/C` Not Calculated from `Passed`), and flags empty design tables as **`INCOMPLETE / NOT FULLY VERIFIED`** — never `PASS`.
   - **Published Real-Model Audit Benchmark & Verification:** See [`docs/sample-audit/Structural_QA_Report.md`](docs/sample-audit/Structural_QA_Report.md) for a real ETABS 23 read-only audit output, plus automated GitHub Actions CI (`ci.yml`) and `SHA256SUMS.txt` binary checksums on every release.

---

## MCP Tools Exposed (10 Tools)

| # | Tool | Purpose |
|---:|---|---|
| 1 | `etabs_status` | Detect installed ETABS versions, live running instance, and available code packs |
| 2 | `code_list_packs` | List building code packs, authentic combo factors, and city seismic/wind presets |
| 3 | `dxf_inspect_layers` | Inspect DXF units, bounding boxes, and auto-detected structural layers |
| 4 | `dxf_build_clean_spec` | Run algorithmic topology cleaner, blocking Gate 0, SkiaSharp PNG renders & Event Log |
| 5 | `spec_validate_gate0` | Re-validate any `model_spec.json` against all 10 Gate 0 invariants |
| 6 | `etabs_build_model` | Build clean continuous model in ETABS (`RigidZone=Yes`, `FrameAutoMesh`, `ELO=0.50`, `Openings`) |
| 7 | `etabs_apply_code_loads` | Apply gravity (+ per-story overrides), exact partial wall loads, `P-Delta`, `±Ecc` seismic, RS, wind & combos |
| 8 | `etabs_update_sections` | Apply engineer-approved column/beam section upgrades with `RigidZone=Yes` & live event logging |
| 9 | `etabs_run_and_audit` | Run analysis, auto-scale RS, run concrete design & 10-point QA audit (`AnalysisPassed` vs `DesignPassed`) |
| 10 | `etabs_generate_report` | Generate client-clean Markdown + printable HTML Engineering QA Report with embedded plans |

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
# Safe READ-ONLY audit (never touches original .edb!)
.\dist\etabs-ai-mcp.exe audit-edb "C:\Projects\MyTower.edb" uae-adibc-asce-7 AbuDhabi
# Run analysis & design on a safe working copy (*_audit_copy.edb)
.\dist\etabs-ai-mcp.exe audit-edb "C:\Projects\MyTower.edb" --run --code uae-adibc-asce-7 --city AbuDhabi
```

### Data-Driven 1080p Replay Film (`replay/make_etabs_film.py`)
```powershell
python replay\make_etabs_film.py --events etabs_showcase.events.jsonl --spec model_spec.json --audit-before audit_pass1.json --audit-after audit_pass2.json --out EtabsAiStudio_Showcase_1080p.mp4
```

---

## Building From Source (For Developers)

Requirements: Windows x64, **.NET 8+ SDK**, and **CSI ETABS 20–23** installed locally (for `ETABSv1.dll` reference).

```powershell
# Run all xUnit tests and build a lightweight binary
powershell -ExecutionPolicy Bypass -File .\install.ps1

# Build a 100% self-contained single-file release zip + SHA256SUMS.txt (zero .NET required on target PCs)
powershell -ExecutionPolicy Bypass -File .\install.ps1 -SelfContained -PackageReleaseZip -Version 2.1.0

# Build & install directly into Antigravity plugins
powershell -ExecutionPolicy Bypass -File .\install.ps1 -SelfContained -InstallAntigravity
```

---

## XMindWorks Open-Source Suite & GNU AGPLv3 License

**ETABS AI Studio** is **Release #02** in the open-source **XMindWorks** engineering suite (alongside **[Architectural CAD Studio](https://github.com/ibrahim119-IN/architectural-cad-studio)** — Release #01).  
Licensed under the **GNU Affero General Public License v3.0 (`GNU AGPLv3`)** — see [LICENSE](LICENSE) — ensuring every structural engineer can inspect, use, improve, and share it freely while preventing closed-source corporate SaaS lock-in.

> **Engineering Responsibility Notice:** `etabs-ai-studio` is an AI structural modeling copilot and automated QA auditor. Final structural review, detailing, long-term cracked deflection checks, foundation design, and engineering sign-off always remain the responsibility of the licensed structural engineer of record.
