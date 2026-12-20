<#
.SYNOPSIS
  Builds ETABS AI Studio (C# .NET 8, win-x64) into dist/etabs-ai-mcp.exe and optionally installs
  it as a plugin / MCP server for Antigravity, Claude Desktop, and Cursor.
#>
param(
    [switch]$SelfContained,
    [switch]$InstallAntigravity,
    [switch]$InstallClaudeDesktop,
    [switch]$SkipTests
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
Set-Location $root

Write-Host "=== 1. BUILDING & TESTING ETABS AI STUDIO (C# .NET 8 / win-x64) ===" -ForegroundColor Cyan
if (-not $SkipTests) {
    dotnet test --nologo -c Release
    if ($LASTEXITCODE -ne 0) { throw "Unit tests failed! Aborting install." }
}

$distDir = Join-Path $root "dist"
if (Test-Path $distDir) { Remove-Item -Recurse -Force $distDir }

$pubArgs = @(
    "publish", "src/EtabsAiStudio.Mcp/EtabsAiStudio.Mcp.csproj",
    "-c", "Release",
    "-r", "win-x64",
    "-o", $distDir,
    "-p:PublishSingleFile=true",
    "-p:IncludeNativeLibrariesForSelfExtract=true",
    "--nologo"
)
if ($SelfContained) {
    $pubArgs += @("--self-contained", "true")
} else {
    $pubArgs += @("--self-contained", "false")
}

& dotnet @pubArgs
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed!" }

# Copy modular building code packs alongside the executable
Copy-Item -Recurse -Force (Join-Path $root "codes") (Join-Path $distDir "codes")

$exePath = Join-Path $distDir "etabs-ai-mcp.exe"
Write-Host "  Published binary: $exePath" -ForegroundColor Green

# Smoke-test CLI status
Write-Host "`n=== 2. VERIFYING PUBLISHED EXECUTABLE ===" -ForegroundColor Cyan
& $exePath status

if ($InstallAntigravity) {
    $agyPluginDir = Join-Path $env:USERPROFILE ".gemini\config\plugins\etabs-ai-studio"
    Write-Host "`n=== 3. INSTALLING ANTIGRAVITY PLUGIN TO $agyPluginDir ===" -ForegroundColor Cyan
    New-Item -ItemType Directory -Force -Path $agyPluginDir | Out-Null
    Copy-Item -Force (Join-Path $root "plugin.json") $agyPluginDir
    Copy-Item -Force (Join-Path $root "mcp_config.json") $agyPluginDir
    Copy-Item -Recurse -Force (Join-Path $root "skills") $agyPluginDir
    Copy-Item -Recurse -Force (Join-Path $root "rules") $agyPluginDir
    Copy-Item -Recurse -Force $distDir $agyPluginDir
    Write-Host "  Installed to Antigravity plugins! Enable 'etabs-ai-studio' in Antigravity -> Plugins." -ForegroundColor Green
}

if ($InstallClaudeDesktop) {
    $claudeCfg = Join-Path $env:APPDATA "Claude\claude_desktop_config.json"
    Write-Host "`n=== 4. WIRING CLAUDE DESKTOP MCP ($claudeCfg) ===" -ForegroundColor Cyan
    $cfgObj = if (Test-Path $claudeCfg) { Get-Content $claudeCfg -Raw | ConvertFrom-Json } else { [pscustomobject]@{} }
    if (-not ($cfgObj.PSObject.Properties.Name -contains "mcpServers")) {
        $cfgObj | Add-Member -NotePropertyName "mcpServers" -NotePropertyValue ([pscustomobject]@{})
    }
    $entry = [pscustomobject]@{ command = $exePath; args = @("--mcp") }
    $cfgObj.mcpServers | Add-Member -NotePropertyName "etabs-ai-studio" -NotePropertyValue $entry -Force
    New-Item -ItemType Directory -Force -Path (Split-Path $claudeCfg) | Out-Null
    $cfgObj | ConvertTo-Json -Depth 10 | Set-Content -Path $claudeCfg -Encoding UTF8
    Write-Host "  Claude Desktop configured! Restart Claude Desktop to activate etabs-ai-studio." -ForegroundColor Green
}

Write-Host "`n=== MCP SNIPPET FOR ANY AI CLIENT (Cursor / Windsurf / Codex / Claude / Antigravity) ===" -ForegroundColor Yellow
@{
    mcpServers = @{
        "etabs-ai-studio" = @{
            command = $exePath
            args    = @("--mcp")
        }
    }
} | ConvertTo-Json -Depth 5
