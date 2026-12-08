# Generates src/Notchify.App/Assets/notchify.ico (16–256 px) from vector drawing code.
# Usage: powershell -ExecutionPolicy Bypass -File scripts\make-icon.ps1
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $root 'src\Notchify.App\Assets\notchify.ico'
$pngOut = Join-Path $root 'src\Notchify.App\Assets\notchify.png'
$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256

function New-RoundedRect([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = 2 * $r
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

function Render([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([System.Drawing.Color]::Transparent)

    # Background: soft black squircle.
    $m = [Math]::Max(0.5, $s * 0.02)
    $bg = New-RoundedRect $m $m ($s - 2 * $m) ($s - 2 * $m) ($s * 0.24)
    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.PointF 0, 0), (New-Object System.Drawing.PointF 0, $s), ([System.Drawing.Color]::FromArgb(255, 34, 34, 38)), ([System.Drawing.Color]::FromArgb(255, 6, 6, 7))
    $g.FillPath($grad, $bg)

    # Eyes.
    $eyeW = $s * 0.235
    $eyeH = $s * 0.30
    $gap = $s * 0.075
    $cy = $s * 0.5
    $white = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 245, 245, 247))
    $pupil = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 14, 14, 16))
    $shine = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(235, 255, 255, 255))
    foreach ($side in -1, 1) {
        $cx = $s / 2 + $side * ($gap / 2 + $eyeW / 2)
        $g.FillEllipse($white, [float]($cx - $eyeW / 2), [float]($cy - $eyeH / 2), [float]$eyeW, [float]$eyeH)
        $pr = $eyeW * 0.30
        $px = $cx + $eyeW * 0.12
        $py = $cy + $eyeH * 0.10
        $g.FillEllipse($pupil, [float]($px - $pr), [float]($py - $pr), [float](2 * $pr), [float](2 * $pr))
        if ($s -ge 32) {
            $hr = $pr * 0.32
            $g.FillEllipse($shine, [float]($px - $pr * 0.4 - $hr), [float]($py - $pr * 0.45 - $hr), [float](2 * $hr), [float](2 * $hr))
        }
    }
    $g.Dispose()
    return $bmp
}

$images = @()
foreach ($s in $sizes) {
    $bmp = Render $s
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    if ($s -eq 256) { $bmp.Save($pngOut, [System.Drawing.Imaging.ImageFormat]::Png) }
    $bmp.Dispose()
    $images += , @($s, $ms.ToArray())
}

# ICO container with PNG-compressed entries (supported since Windows Vista).
$fs = [System.IO.File]::Create($out)
$bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$images.Count)
$offset = 6 + 16 * $images.Count
foreach ($img in $images) {
    $s = $img[0]; $data = $img[1]
    $dim = if ($s -ge 256) { 0 } else { $s }
    $bw.Write([byte]$dim); $bw.Write([byte]$dim); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([UInt16]1); $bw.Write([UInt16]32)
    $bw.Write([UInt32]$data.Length); $bw.Write([UInt32]$offset)
    $offset += $data.Length
}
foreach ($img in $images) { $bw.Write([byte[]]$img[1]) }
$bw.Flush(); $fs.Dispose()
Write-Host "Icon written to $out"
