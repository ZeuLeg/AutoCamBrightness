# Registers the startup/wake task (and the periodic task if enabled in config.json).
# Works with standard user rights; no Administrator elevation required.
$ErrorActionPreference = "Stop"
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$exePath = Join-Path $scriptDir "dist\AutoCamBrightness.exe"
if (-not (Test-Path $exePath)) { $exePath = Join-Path $scriptDir "AutoCamBrightness.exe" }
if (-not (Test-Path $exePath)) { throw "AutoCamBrightness.exe not found. Run .\build.ps1 first." }

# Piping forces PowerShell to wait for the GUI-subsystem exe and show its output
& $exePath --install-task | Out-Host
exit $LASTEXITCODE
