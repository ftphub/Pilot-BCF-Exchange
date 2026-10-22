@echo off
setlocal
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0build.ps1" -Configuration Release -Install
set EXITCODE=%ERRORLEVEL%
echo.
if not "%EXITCODE%"=="0" (
  echo Build or installation failed. Exit code: %EXITCODE%
) else (
  echo Build and installation completed successfully.
)
pause
exit /b %EXITCODE%
