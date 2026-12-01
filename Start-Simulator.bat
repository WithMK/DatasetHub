@echo off
setlocal
cd /d "%~dp0"
if exist "simulator\DatasetHub.Simulator.exe" (
  "simulator\DatasetHub.Simulator.exe" %*
) else if exist "run\Release\Simulator\DatasetHub.Simulator.exe" (
  "run\Release\Simulator\DatasetHub.Simulator.exe" %*
) else if exist "run\Debug\Simulator\DatasetHub.Simulator.exe" (
  "run\Debug\Simulator\DatasetHub.Simulator.exe" %*
) else (
  dotnet run --project src\DatasetHub.Simulator --configuration Release -- %*
)
set "simulatorExit=%errorlevel%"
pause
exit /b %simulatorExit%
