@echo off
setlocal

cd /d "%~dp0"

set "DOTNET_CLI_HOME=%CD%\.dotnet"
set "DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1"

echo Stopping existing bridge process...
taskkill /IM TelegramCodexBridge.exe /F >nul 2>nul

echo Building Release...
dotnet build .\telegram_codex_bridge.slnx -c Release -v minimal
if errorlevel 1 exit /b %errorlevel%

echo Starting bridge...
start "TelegramCodexBridge" /D "%CD%" cmd /c "set DOTNET_CLI_HOME=%DOTNET_CLI_HOME%&& set DOTNET_SKIP_FIRST_TIME_EXPERIENCE=%DOTNET_SKIP_FIRST_TIME_EXPERIENCE%&& dotnet run --project .\TelegramCodexBridge\TelegramCodexBridge.csproj -c Release --no-build"

echo Bridge launch requested.
exit /b 0
