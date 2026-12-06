param([string]$OutDir)

$ErrorActionPreference = "Stop"
$scriptDir = $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($OutDir)) { $OutDir = Join-Path $scriptDir "dist" }
$OutDir = [IO.Path]::GetFullPath($OutDir)
if (Test-Path -LiteralPath $OutDir) { throw "Output directory already exists. Choose a new -OutDir; existing files are preserved." }
Push-Location $scriptDir
try {
    $expected = (Get-Content global.json -Raw | ConvertFrom-Json).sdk.version
    $actual = (dotnet --version).Trim()
    if ($LASTEXITCODE -ne 0 -or $actual -ne $expected) { throw "Expected SDK $expected, got $actual" }
    dotnet publish AutoCamBrightness.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -warnaserror -o $OutDir --nologo
    if ($LASTEXITCODE -ne 0) { throw "Publish failed ($LASTEXITCODE)." }
    $exe = Join-Path $OutDir "AutoCamBrightness.exe"
    if (!(Test-Path -LiteralPath $exe -PathType Leaf)) { throw "Executable missing." }
    Get-FileHash -LiteralPath $exe -Algorithm SHA256
} finally { Pop-Location }
