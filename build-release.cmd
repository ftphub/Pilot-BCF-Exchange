@echo off
setlocal
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0build-release.ps1"
set "EXITCODE=%ERRORLEVEL%"
echo.
if not "%EXITCODE%"=="0" echo ERROR: Release build failed, exit code %EXITCODE%.
if "%EXITCODE%"=="0" echo ZIP created under dist. Complete docs\QA_RELEASE_RU.md before publishing.
pause
exit /b %EXITCODE%
