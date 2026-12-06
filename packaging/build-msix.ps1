# Builds a Microsoft Store upload package (.msixupload) for AutoCamBrightness.
#
# Get the three identity values from Partner Center:
#   Product management > Product identity
#     Package/Identity/Name                  -> -IdentityName
#     Package/Identity/Publisher             -> -Publisher   (e.g. CN=XXXXXXXX-XXXX-...)
#     Package/Properties/PublisherDisplayName-> -PublisherDisplayName
#
# Example:
#   powershell -ExecutionPolicy Bypass -File .\packaging\build-msix.ps1 `
#       -IdentityName "12345Name.AutoCamBrightness" `
#       -Publisher "CN=00000000-0000-0000-0000-000000000000" `
#       -PublisherDisplayName "Your Name" -Version 1.0.3.0
#
# Requires the .NET SDK. MakeAppx is taken from the Windows SDK if installed,
# otherwise downloaded from the free Microsoft.Windows.SDK.BuildTools NuGet package.
param(
    [Parameter(Mandatory = $true)][string]$IdentityName,
    [Parameter(Mandatory = $true)][string]$Publisher,
    [Parameter(Mandatory = $true)][string]$PublisherDisplayName,
    [string]$Version = "1.0.3.0",
    [string]$OutDir
)

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"
Add-Type -AssemblyName System.IO.Compression.FileSystem

if ($Version -notmatch '^\d+\.\d+\.\d+\.0$') {
    throw "Version must look like 1.0.2.0 (the Store reserves the 4th number, it must be 0)."
}

$pkgRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$repo = Split-Path -Parent $pkgRoot
if (-not $OutDir) { $OutDir = Join-Path $repo "msix-out" }
$layout = Join-Path $OutDir "layout"

if (-not (Test-Path (Join-Path $pkgRoot "Assets\AppIcon.ico"))) {
    & (Join-Path $pkgRoot "make-assets.ps1")
}

if (Test-Path -LiteralPath $OutDir) { throw "Output directory already exists; select a new -OutDir." }
New-Item -ItemType Directory -Force -Path $layout | Out-Null

Write-Host "==> Publishing self-contained x64 build..."
dotnet publish (Join-Path $repo "AutoCamBrightness.csproj") -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=false -p:DebugType=none -o $layout --nologo
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }

Write-Host "==> Copying assets and rendering manifest..."
$assetsOut = Join-Path $layout "Assets"
New-Item -ItemType Directory -Force -Path $assetsOut | Out-Null
Copy-Item (Join-Path $pkgRoot "Assets\*.png") -Destination $assetsOut -Force

function Esc([string]$s) { [System.Security.SecurityElement]::Escape($s) }
$xml = Get-Content (Join-Path $pkgRoot "AppxManifest.template.xml") -Raw
$xml = $xml.Replace("{{IDENTITY_NAME}}", (Esc $IdentityName)).
            Replace("{{PUBLISHER}}", (Esc $Publisher)).
            Replace("{{PUBLISHER_DISPLAY_NAME}}", (Esc $PublisherDisplayName)).
            Replace("{{VERSION}}", $Version)
[System.IO.File]::WriteAllText((Join-Path $layout "AppxManifest.xml"), $xml, (New-Object System.Text.UTF8Encoding($false)))

function Find-MakeAppx {
    $sdk = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\makeappx.exe" -ErrorAction SilentlyContinue |
        Sort-Object FullName -Descending | Select-Object -First 1
    if ($sdk) { return $sdk.FullName }

    $tools = Join-Path $env:TEMP "AutoCamBrightness-msix-tools"
    $cached = Get-ChildItem $tools -Recurse -Filter makeappx.exe -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -match '\\x64\\' } | Select-Object -First 1
    if ($cached) { return $cached.FullName }

    Write-Host "==> Downloading MakeAppx (Microsoft.Windows.SDK.BuildTools NuGet package)..."
    New-Item -ItemType Directory -Force -Path $tools | Out-Null
    $index = Invoke-RestMethod "https://api.nuget.org/v3-flatcontainer/microsoft.windows.sdk.buildtools/index.json"
    $ver = ($index.versions | Where-Object { $_ -notmatch '-' } | Select-Object -Last 1)
    $nupkg = Join-Path $tools "buildtools.zip"
    Invoke-WebRequest "https://api.nuget.org/v3-flatcontainer/microsoft.windows.sdk.buildtools/$ver/microsoft.windows.sdk.buildtools.$ver.nupkg" -OutFile $nupkg
    $extract = Join-Path $tools "pkg"
    if (Test-Path $extract) { Remove-Item $extract -Recurse -Force }
    [System.IO.Compression.ZipFile]::ExtractToDirectory($nupkg, $extract)
    $found = Get-ChildItem $extract -Recurse -Filter makeappx.exe | Where-Object { $_.FullName -match '\\x64\\' } | Select-Object -First 1
    if (-not $found) { throw "makeappx.exe not found in BuildTools package" }
    return $found.FullName
}

$makeappx = Find-MakeAppx
Write-Host "==> Using $makeappx"

# Build resources.pri so the scale/targetsize-qualified logo files resolve to the names in the manifest
$makepri = Join-Path (Split-Path $makeappx) "makepri.exe"
if (-not (Test-Path $makepri)) { throw "makepri.exe not found next to makeappx.exe" }
$priConfig = Join-Path $OutDir "priconfig.xml"
& $makepri createconfig /cf $priConfig /dq en-US /pv 10.0.0 /o
if ($LASTEXITCODE -ne 0) { throw "makepri createconfig failed" }
# Drop the <packaging> section so a single resources.pri is produced (no split scale/language .pri files)
$cfgText = Get-Content $priConfig -Raw
$cfgText = [regex]::Replace($cfgText, '(?s)<packaging>.*?</packaging>', '')
[System.IO.File]::WriteAllText($priConfig, $cfgText, (New-Object System.Text.UTF8Encoding($false)))
& $makepri new /pr $layout /cf $priConfig /mn (Join-Path $layout "AppxManifest.xml") /of (Join-Path $layout "resources.pri") /o
if ($LASTEXITCODE -ne 0) { throw "makepri new failed" }

$msix = Join-Path $OutDir "AutoCamBrightness_${Version}_x64.msix"
& $makeappx pack /d $layout /p $msix /o
if ($LASTEXITCODE -ne 0) { throw "makeappx pack failed" }

# .msixupload = zip that contains the .msix
$stage = Join-Path $OutDir "upload-stage"
New-Item -ItemType Directory -Force -Path $stage | Out-Null
Copy-Item $msix -Destination $stage
$upload = Join-Path $OutDir "AutoCamBrightness_${Version}_x64.msixupload"
[System.IO.Compression.ZipFile]::CreateFromDirectory($stage, $upload)
Remove-Item $stage -Recurse -Force

Write-Host ""
Write-Host "Done:" -ForegroundColor Green
Write-Host "  $msix"
Write-Host "  $upload   <-- upload this file in Partner Center > Packages"
