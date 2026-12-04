@echo off
setlocal
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\Build-SimulatorBundle.ps1"
set "simulatorBuildExit=%errorlevel%"
pause
exit /b %simulatorBuildExit%
