@echo off
setlocal
cd /d "%~dp0"
echo Publishing RustServer.Web - Development
echo.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\publish.ps1" -Channel Development
set "result=%ERRORLEVEL%"
echo.
rem The PowerShell publisher prints its final status in color.
pause
exit /b %result%
