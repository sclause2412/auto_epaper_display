@echo off
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0build.ps1"
set "result=%ERRORLEVEL%"
echo.
echo Press any key to close this window...
pause >nul
exit /b %result%
