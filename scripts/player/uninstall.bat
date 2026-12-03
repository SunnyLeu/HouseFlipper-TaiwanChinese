@echo off
setlocal
chcp 65001 >nul
if /i "%~1"=="--non-interactive" goto run
if /i "%~1"=="--window" goto run
set "_HF1TW_CMDLINE=%cmdcmdline:"=%"
if /i "%_HF1TW_CMDLINE: /c =%"=="%_HF1TW_CMDLINE%" goto run
"%SystemRoot%\System32\cmd.exe" /d /k ""%~f0" --window"
exit /b %errorlevel%
:run
if /i "%~1"=="--non-interactive" (set "HF1TW_PLAYER_NO_INPUT=1")
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0tools\Player.ps1" -Action Uninstall
exit /b %errorlevel%
