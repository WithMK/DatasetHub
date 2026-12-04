@echo off
setlocal
cd /d "%~dp0"
set "simulatorConfig="
if exist "config\simulator.local.json" set simulatorConfig=--config "%~dp0config\simulator.local.json"
if exist "DatasetHub.Simulator.exe" (
  "DatasetHub.Simulator.exe" %simulatorConfig% %*
) else if exist "simulator\DatasetHub.Simulator.exe" (
  "simulator\DatasetHub.Simulator.exe" %simulatorConfig% %*
) else if exist "run\Release\Simulator\DatasetHub.Simulator.exe" (
  "run\Release\Simulator\DatasetHub.Simulator.exe" %simulatorConfig% %*
) else if exist "run\Debug\Simulator\DatasetHub.Simulator.exe" (
  "run\Debug\Simulator\DatasetHub.Simulator.exe" %simulatorConfig% %*
) else (
  dotnet run --project src\DatasetHub.Simulator --configuration Release -- %simulatorConfig% %*
)
set "simulatorExit=%errorlevel%"
pause
exit /b %simulatorExit%
