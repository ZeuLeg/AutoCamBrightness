param(
    [string]$Hotkey = "Ctrl+Alt+B",
    [switch]$AddToDesktop
)

$ErrorActionPreference = "Stop"
$isTr = (Get-UICulture).TwoLetterISOLanguageName -eq "tr"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$exePath = Join-Path $scriptDir "dist\AutoCamBrightness.exe"
if (-not (Test-Path $exePath)) {
    $exePath = Join-Path $scriptDir "AutoCamBrightness.exe"
}
if (-not (Test-Path $exePath)) {
    throw "AutoCamBrightness.exe not found: $exePath"
}
$workDir = Split-Path -Parent $exePath

$wsh = New-Object -ComObject WScript.Shell

$startMenuDir = [Environment]::GetFolderPath("Programs")
$shortcutName = if ($isTr) { "Parlaklığı Otomatik Ayarla (Anlık).lnk" } else { "AutoCamBrightness (Instant).lnk" }
$silentLnkPath = Join-Path $startMenuDir $shortcutName

$sc = $wsh.CreateShortcut($silentLnkPath)
$sc.TargetPath = $exePath
$sc.Arguments = "--now"
$sc.WorkingDirectory = $workDir
$sc.Description = if ($isTr) {
    "Webcam ile ortam ışığını ölçerek ekran parlaklığını penceresiz ayarlar"
} else {
    "Silently measures ambient light via webcam and adjusts laptop display brightness"
}
$sc.Hotkey = $Hotkey
$sc.IconLocation = "$env:SystemRoot\System32\imageres.dll,109"
$sc.Save()

if ($AddToDesktop) {
    $desktopDir = [Environment]::GetFolderPath("Desktop")
    $deskName = if ($isTr) { "AutoCamBrightness.lnk" } else { "AutoCamBrightness.lnk" }
    $deskLnk = Join-Path $desktopDir $deskName
    $scDesk = $wsh.CreateShortcut($deskLnk)
    $scDesk.TargetPath = $exePath
    $scDesk.Arguments = "--gui"
    $scDesk.WorkingDirectory = $workDir
    $scDesk.IconLocation = "$env:SystemRoot\System32\imageres.dll,109"
    $scDesk.Save()
    if ($isTr) {
        Write-Host "Masaüstü kısayolu oluşturuldu: $deskLnk" -ForegroundColor Green
    } else {
        Write-Host "Desktop shortcut created: $deskLnk" -ForegroundColor Green
    }
}

if ($isTr) {
    Write-Host "Anlık klavye kısayolu tanımlandı: $Hotkey ($silentLnkPath)" -ForegroundColor Green
} else {
    Write-Host "Instant hotkey shortcut registered: $Hotkey ($silentLnkPath)" -ForegroundColor Green
}
