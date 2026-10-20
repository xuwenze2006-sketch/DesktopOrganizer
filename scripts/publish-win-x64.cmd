@echo off
setlocal EnableExtensions

powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0publish-win-x64.ps1"
if errorlevel 1 goto :publish_failed

echo.
echo Build completed successfully.
echo You can now double-click DesktopOrganizer.exe.
start "" explorer.exe "%~dp0..\release\win-x64"
pause
exit /b 0

:publish_failed
echo.
echo ERROR: Publish failed. Read the error messages above.
pause
exit /b 1
