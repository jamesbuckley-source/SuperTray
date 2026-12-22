@echo off
setlocal
echo Launching SuperTray MSIX installer...
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0install-msix.ps1"
if errorlevel 1 (
    echo.
    echo Installation failed with exit code %ERRORLEVEL%.
    pause
    exit /b %ERRORLEVEL%
)
echo.
pause
