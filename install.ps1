<#
.SYNOPSIS
  Builds ETABS AI Studio v2.1.0 (C# .NET 8, win-x64) into dist/etabs-ai-mcp.exe,
  generates SHA256SUMS.txt checksums for reproducible binary verification,
  optionally packages a standalone self-contained release zip for non-programmer engineers,
  and optionally installs it into Antigravity, Claude Desktop, Cursor, Windsurf, Codex, or Gemini CLI.
#>
param(
    [switch]$SelfContained,
    [switch]$PackageReleaseZip,
    [string]$Version = "2.1.0",
    [string]$ReleaseDir = "",
    [switch]$InstallAntigravity,
    [switch]$InstallClaudeDesktop,
    [switch]$AutoSetupAllClients,
    [switch]$SkipTests
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
Set-Location $root

if ($PackageReleaseZip) { $SelfContained = $true }

Write-Host "=== 1. BUILDING & TESTING ETABS AI STUDIO v$Version (C# .NET 8 / win-x64) ===" -ForegroundColor Cyan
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
    "-p:EnableCompressionInSingleFile=true",
    "-p:DebugType=none",
    "-p:DebugSymbols=false",
    "--nologo"
)
if ($SelfContained) {
    $pubArgs += @("--self-contained", "true")
    Write-Host "  Mode: SELF-CONTAINED single-file (zero .NET installation required on engineer PCs)" -ForegroundColor Green
} else {
    $pubArgs += @("--self-contained", "false")
    Write-Host "  Mode: Framework-dependent single-file (requires .NET 8 Desktop/Runtime)" -ForegroundColor Yellow
}

& dotnet @pubArgs
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed!" }

# Copy modular building code packs alongside the executable
Copy-Item -Recurse -Force (Join-Path $root "codes") (Join-Path $distDir "codes")

$exePath = Join-Path $distDir "etabs-ai-mcp.exe"
$sizeMb = [Math]::Round((Get-Item $exePath).Length / 1MB, 2)
$exeSha = (Get-FileHash -Path $exePath -Algorithm SHA256).Hash.ToLowerInvariant()
Write-Host "  Published binary: $exePath ($sizeMb MB | SHA256: $exeSha)" -ForegroundColor Green

# Smoke-test CLI status
Write-Host "`n=== 2. VERIFYING PUBLISHED EXECUTABLE ===" -ForegroundColor Cyan
& $exePath status
if ($LASTEXITCODE -ne 0) { throw "Published executable smoke test failed!" }

if ($PackageReleaseZip) {
    Write-Host "`n=== 3. PACKAGING STANDALONE RELEASE ZIP + SHA256SUMS.txt ===" -ForegroundColor Cyan
    $releaseRoot = if ([string]::IsNullOrWhiteSpace($ReleaseDir)) { Join-Path $root "release" } else { $ReleaseDir }
    $stageDir = Join-Path $releaseRoot "etabs-ai-studio"
    $zipPath = Join-Path $releaseRoot "etabs-ai-studio-v$Version-win-x64.zip"
    $shaPath = Join-Path $releaseRoot "SHA256SUMS.txt"

    if (Test-Path $stageDir) { Remove-Item -Recurse -Force $stageDir }
    if (Test-Path $zipPath) { Remove-Item -Force $zipPath }
    New-Item -ItemType Directory -Force -Path $stageDir | Out-Null

    foreach ($f in @("Setup-ETABS-AI.bat", "AI_SETUP.md", "README.md", "CHANGELOG.md", "LICENSE", "plugin.json", "mcp_config.json", "gemini-extension.json")) {
        $srcF = Join-Path $root $f
        if (Test-Path $srcF) { Copy-Item -Force $srcF $stageDir }
    }
    foreach ($d in @(".claude-plugin", "assets", "replay", "rules", "skills", "dist")) {
        $srcD = Join-Path $root $d
        if (Test-Path $srcD) { Copy-Item -Recurse -Force $srcD (Join-Path $stageDir $d) }
    }

    Compress-Archive -Path $stageDir -DestinationPath $zipPath -CompressionLevel Optimal
    $zipMb = [Math]::Round((Get-Item $zipPath).Length / 1MB, 2)
    $zipSha = (Get-FileHash -Path $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
    @(
        "$zipSha  etabs-ai-studio-v$Version-win-x64.zip"
        "$exeSha  dist/etabs-ai-mcp.exe"
    ) | Set-Content -Path $shaPath -Encoding ASCII
    Write-Host "  Release zip created: $zipPath ($zipMb MB | SHA256: $zipSha)" -ForegroundColor Green
    Write-Host "  Checksums written:   $shaPath" -ForegroundColor Green
}

if ($AutoSetupAllClients) {
    Write-Host "`n=== 4. AUTO-CONFIGURING DETECTED AI CLIENTS ===" -ForegroundColor Cyan
    & $exePath setup --auto
}
else {
    if ($InstallAntigravity) {
        Write-Host "`n=== 4. INSTALLING ANTIGRAVITY PLUGIN ===" -ForegroundColor Cyan
        & $exePath setup --client antigravity
    }
    if ($InstallClaudeDesktop) {
        Write-Host "`n=== 5. WIRING CLAUDE DESKTOP MCP ===" -ForegroundColor Cyan
        & $exePath setup --client claude-desktop
    }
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
