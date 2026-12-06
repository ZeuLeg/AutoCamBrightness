$ErrorActionPreference = "Stop"
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$isTr = (Get-UICulture).TwoLetterISOLanguageName -eq "tr"

$outDir = Join-Path $scriptDir "dist"
dotnet publish (Join-Path $scriptDir "AutoCamBrightness.csproj") -c Release -o $outDir --nologo

if ($isTr) {
    Write-Host "Derleme tamamlandı: $(Join-Path $outDir 'AutoCamBrightness.exe')" -ForegroundColor Green
} else {
    Write-Host "Build completed: $(Join-Path $outDir 'AutoCamBrightness.exe')" -ForegroundColor Green
}
