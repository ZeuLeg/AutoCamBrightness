# Removes all AutoCamBrightness scheduled tasks (startup/wake + periodic).
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$exePath = Join-Path $scriptDir "dist\AutoCamBrightness.exe"
if (-not (Test-Path $exePath)) { $exePath = Join-Path $scriptDir "AutoCamBrightness.exe" }

if (Test-Path $exePath) {
    & $exePath --uninstall-task | Out-Host
} else {
    foreach ($name in @("AutoCamBrightness", "AutoCamBrightness-Periodic")) {
        if (Get-ScheduledTask -TaskName $name -ErrorAction SilentlyContinue) {
            Unregister-ScheduledTask -TaskName $name -Confirm:$false
            Write-Host "Removed task: $name"
        }
    }
}
