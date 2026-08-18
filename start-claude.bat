@echo off
setlocal
cd /d "%~dp0"
title Claude Code - %CD%

REM 1. Kiem tra claude co trong PATH khong
where claude >nul 2>nul
if errorlevel 1 goto :no_claude

REM 2. Neu chua o trong Windows Terminal thi relaunch qua wt roi thoat
if defined WT_SESSION goto :run
where wt >nul 2>nul
if errorlevel 1 goto :run
start "" wt.exe -d "%CD%" cmd /k "claude --dangerously-skip-permissions"
exit /b 0

:run
claude --dangerously-skip-permissions %*
if errorlevel 1 pause
exit /b %errorlevel%

:no_claude
echo [LOI] Khong tim thay lenh "claude" trong PATH.
echo Cai dat: npm install -g @anthropic-ai/claude-code
pause
exit /b 1
