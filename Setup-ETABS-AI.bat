@echo off
chcp 65001 >nul
title ETABS AI Studio - Automatic AI Plugin & MCP Setup

set "EXE=%~dp0dist\etabs-ai-mcp.exe"
if not exist "%EXE%" (
    echo [ERROR] Could not find "%EXE%".
    echo Please make sure you extracted the ENTIRE zip folder before running this setup.
    pause
    exit /b 1
)

echo.
echo  Starting ETABS AI Studio Auto-Setup...
echo  (Zero .NET installation required - Self-Contained Windows x64)
echo.

"%EXE%" setup --auto

echo.
echo  Done! Restart your AI assistant (or enable 'etabs-ai-studio' in Antigravity -^> Plugins).
echo  Tip: You can also give ANY AI assistant this folder path (%~dp0) and ask it to read AI_SETUP.md.
echo.
pause
