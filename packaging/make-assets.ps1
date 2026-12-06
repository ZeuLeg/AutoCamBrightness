# Generates all MSIX/Store logo assets and the app .ico (simple "sun" brightness icon) using System.Drawing.
# Output: packaging\Assets\*.png, packaging\Assets\AppIcon.ico, packaging\StoreListing\*.png
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$assets = Join-Path $root "Assets"
$listing = Join-Path $root "StoreListing"
New-Item -ItemType Directory -Force -Path $assets, $listing | Out-Null

function New-RoundedPath([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

function New-IconBitmap([int]$w, [int]$h, [bool]$rounded) {
    $bmp = New-Object System.Drawing.Bitmap $w, $h, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)

    $rect = New-Object System.Drawing.RectangleF 0, 0, $w, $h
    $c1 = [System.Drawing.Color]::FromArgb(255, 56, 128, 232)
    $c2 = [System.Drawing.Color]::FromArgb(255, 22, 70, 165)
    $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, $c1, $c2, 45.0

    $s = [Math]::Min($w, $h)
    if ($rounded) {
        $path = New-RoundedPath 0 0 $w $h ($s * 0.22)
        $g.FillPath($brush, $path)
        $path.Dispose()
    } else {
        $g.FillRectangle($brush, $rect)
    }

    $cx = $w / 2.0
    $cy = $h / 2.0
    $r = $s * 0.17
    $white = [System.Drawing.Color]::White
    $pen = New-Object System.Drawing.Pen $white, ([float]($s * 0.055))
    $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    for ($i = 0; $i -lt 8; $i++) {
        $a = $i * [Math]::PI / 4
        $x1 = $cx + [Math]::Cos($a) * $s * 0.27
        $y1 = $cy + [Math]::Sin($a) * $s * 0.27
        $x2 = $cx + [Math]::Cos($a) * $s * 0.38
        $y2 = $cy + [Math]::Sin($a) * $s * 0.38
        $g.DrawLine($pen, [float]$x1, [float]$y1, [float]$x2, [float]$y2)
    }
    $fill = New-Object System.Drawing.SolidBrush $white
    $g.FillEllipse($fill, [float]($cx - $r), [float]($cy - $r), [float](2 * $r), [float](2 * $r))

    $pen.Dispose(); $fill.Dispose(); $brush.Dispose(); $g.Dispose()
    return $bmp
}

function Save-Png([int]$w, [int]$h, [string]$path, [bool]$rounded = $false) {
    $bmp = New-IconBitmap $w $h $rounded
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
}

# Scaled tile assets (scale-100 / 200 / 400)
$scales = @(100, 200, 400)
foreach ($sc in $scales) {
    $f = $sc / 100
    Save-Png ([int](44 * $f))  ([int](44 * $f))  (Join-Path $assets "Square44x44Logo.scale-$sc.png")
    Save-Png ([int](150 * $f)) ([int](150 * $f)) (Join-Path $assets "Square150x150Logo.scale-$sc.png")
    Save-Png ([int](310 * $f)) ([int](150 * $f)) (Join-Path $assets "Wide310x150Logo.scale-$sc.png")
    Save-Png ([int](50 * $f))  ([int](50 * $f))  (Join-Path $assets "StoreLogo.scale-$sc.png")
}

# Taskbar / list icons
foreach ($t in 16, 24, 32, 48, 256) {
    Save-Png $t $t (Join-Path $assets "Square44x44Logo.targetsize-$t.png")
    Save-Png $t $t (Join-Path $assets "Square44x44Logo.targetsize-${t}_altform-unplated.png")
}

# Store listing logos (uploaded manually in Partner Center, not packaged)
Save-Png 300 300 (Join-Path $listing "Logo-300x300.png") $true
Save-Png 1080 1080 (Join-Path $listing "Logo-1080x1080.png") $true

# Multi-size .ico with PNG payloads
$sizes = 16, 32, 48, 256
$pngs = foreach ($sz in $sizes) {
    $ms = New-Object System.IO.MemoryStream
    $bmp = New-IconBitmap $sz $sz $true
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    , $ms.ToArray()
}
$out = New-Object System.IO.MemoryStream
$bw = New-Object System.IO.BinaryWriter $out
$bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $sz = $sizes[$i]
    $dim = if ($sz -ge 256) { 0 } else { $sz }
    $bw.Write([byte]$dim); $bw.Write([byte]$dim); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([UInt16]1); $bw.Write([UInt16]32)
    $bw.Write([UInt32]$pngs[$i].Length); $bw.Write([UInt32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $bw.Write($p) }
$bw.Flush()
[System.IO.File]::WriteAllBytes((Join-Path $assets "AppIcon.ico"), $out.ToArray())

Write-Host "Assets generated in $assets"
