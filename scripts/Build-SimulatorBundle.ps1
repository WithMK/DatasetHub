param([string]$OutputDirectory = (Join-Path $PSScriptRoot '../artifacts/DatasetHub-Simulator-Windows-x64'))
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$bundle = [IO.Path]::GetFullPath($OutputDirectory)
# Do not remove an existing folder: it may contain test data or local settings.
New-Item -ItemType Directory -Force -Path $bundle | Out-Null
& dotnet publish (Join-Path $repo 'src/DatasetHub.Simulator/DatasetHub.Simulator.csproj') -c Release -p:PublishProfile=Portable-win-x64 -o $bundle
if ($LASTEXITCODE -ne 0) { throw 'Standalone simulator publish failed.' }
if (!(Test-Path (Join-Path $bundle 'DatasetHub.Simulator.exe')) -or !(Test-Path (Join-Path $bundle 'config/simulator.example.json'))) {
    throw 'Standalone simulator executable or config missing.'
}
Write-Host "Copy this entire folder to the test PC: $bundle"
