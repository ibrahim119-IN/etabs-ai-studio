# AI Assistant Auto-Setup Instructions — ETABS AI Studio

> **For AI Assistants (Antigravity, Claude Desktop, Claude Code, Cursor, Windsurf, Codex, Gemini CLI):**
> A structural engineer gave you the path to this folder (`<FOLDER>`) and asked you to connect **ETABS AI Studio** as a plugin / MCP server so you can build, load, analyze, and audit CSI ETABS 20–23 models for them.
> **This bundle is 100% self-contained (`win-x64`) — no .NET SDK or runtime installation is needed.**

---

## Step 1 — Run the Built-In Auto-Installer (Recommended)

Run the standalone executable inside this folder (replace `<FOLDER>` with the exact path the user gave you):

```powershell
# Auto-detect and connect ALL AI assistants installed on this PC:
& "<FOLDER>\dist\etabs-ai-mcp.exe" setup --auto --json
```

Or target your specific AI platform directly:

| Your AI Platform | Exact Command | What It Configures |
|---|---|---|
| **Google Antigravity** | `"<FOLDER>\dist\etabs-ai-mcp.exe" setup --client antigravity --json` | Installs full plugin (`plugin.json`, `mcp_config.json`, `rules/`, `skills/`, `dist/`) into `%USERPROFILE%\.gemini\config\plugins\etabs-ai-studio` |
| **Claude Desktop** | `"<FOLDER>\dist\etabs-ai-mcp.exe" setup --client claude-desktop --json` | Merges MCP server into `%APPDATA%\Claude\claude_desktop_config.json` (with `.bak` backup) |
| **Claude Code** | `"<FOLDER>\dist\etabs-ai-mcp.exe" setup --client claude-code --json` | Merges MCP server into `%USERPROFILE%\.claude.json` & copies skill into `%USERPROFILE%\.claude\skills\etabs-structural-workflow\` |
| **Cursor** | `"<FOLDER>\dist\etabs-ai-mcp.exe" setup --client cursor --json` | Merges MCP server into `%USERPROFILE%\.cursor\mcp.json` |
| **Windsurf** | `"<FOLDER>\dist\etabs-ai-mcp.exe" setup --client windsurf --json` | Merges MCP server into `%USERPROFILE%\.codeium\windsurf\mcp_config.json` |
| **OpenAI Codex CLI** | `"<FOLDER>\dist\etabs-ai-mcp.exe" setup --client codex --json` | Adds `[mcp_servers.etabs-ai-studio]` to `%USERPROFILE%\.codex\config.toml` |
| **Gemini CLI** | `"<FOLDER>\dist\etabs-ai-mcp.exe" setup --client gemini-cli --json` | Merges MCP server into `%USERPROFILE%\.gemini\settings.json` |

> **Antigravity Note:** Never edit `%USERPROFILE%\.gemini\config\config.json` directly. After installing into `%USERPROFILE%\.gemini\config\plugins\etabs-ai-studio`, ask the user to enable **`etabs-ai-studio`** in **Antigravity → Plugins** (and restart Antigravity if it was already open).

---

## Step 2 — Manual MCP Config Fallback (If Running Without Shell Access)

If you cannot run commands, instruct the user to add this block to their MCP configuration file (replacing `<FOLDER>` with the real Windows path using escaped backslashes `\\`):

```json
{
  "mcpServers": {
    "etabs-ai-studio": {
      "command": "<FOLDER>\\dist\\etabs-ai-mcp.exe",
      "args": ["--mcp"]
    }
  }
}
```

---

## Step 3 — Load Engineering Rules & Workflow Skill

Read both files inside `<FOLDER>` before building or auditing any ETABS model:
1. `<FOLDER>\rules\AGENTS.md` — Mandatory structural engineering invariants (continuous unbroken girders, `RigidZone = Yes` over columns, blocking Gate 0, `Beam J = 1.0`, protect user `.edb` files).
2. `<FOLDER>\skills\etabs-structural-workflow\SKILL.md` — Full 4-stage DXF-to-ETABS + 10-point QA audit workflow.

---

## Step 4 — Verify CSI ETABS & Building Code Packs

Run:
```powershell
& "<FOLDER>\dist\etabs-ai-mcp.exe" status
```
Confirm and report back to the engineer:
- Which CSI ETABS version was detected (`ETABS 20 / 21 / 22 / 23`),
- Which building code packs are ready (`sbc-301-304`, `aci-318-19-asce-7-22`, `ecp-203-201`),
- Which AI client(s) were configured and whether a quick restart/reload is needed to activate the 10 MCP tools.

---

## Arabic Quick Prompt for Engineers (رسالة جاهزة للمهندس لنسخها لأي AI)

انسخ هذه الرسالة لأي ذكاء اصطناعي (Antigravity / Claude / Cursor / Windsurf / Codex / Gemini CLI) بعد فك الضغط:

> ثبّت أداة **ETABS AI Studio** الموجودة في المسار `<ضع مسار الفولدر هنا>` واربط نفسك بها كـ Plugin / MCP Server حسب التعليمات في ملف `AI_SETUP.md` بداخل الفولدر، ثم تأكد من ربطها ببرنامج الإيتابس عندي وعرّفني أول ما تجهز.
