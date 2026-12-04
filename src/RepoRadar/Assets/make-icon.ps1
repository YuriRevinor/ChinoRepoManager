<#
.SYNOPSIS
    Draws the RepoRadar icon (radar sweep on a rounded navy square) and writes
    RepoRadar.ico (16–256 px, PNG frames) and RepoRadar.png (256 px) next to this script.
    Run with PowerShell 7 on Windows:  ./make-icon.ps1
#>
param([string]$OutDir = $PSScriptRoot)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

function C([string]$hex, [int]$alpha = 255) {
    $c = [System.Drawing.ColorTranslator]::FromHtml($hex)
    [System.Drawing.Color]::FromArgb($alpha, $c.R, $c.G, $c.B)
}

function New-RadarPng([int]$s) {
    $bmp = [System.Drawing.Bitmap]::new($s, $s)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)

    # rounded square background
    $inset = [Math]::Max(0.5, $s * 0.02)
    $w = $s - 2 * $inset
    $rad = $s * 0.22
    $path = [System.Drawing.Drawing2D.GraphicsPath]::new()
    $path.AddArc($inset, $inset, $rad * 2, $rad * 2, 180, 90)
    $path.AddArc($inset + $w - $rad * 2, $inset, $rad * 2, $rad * 2, 270, 90)
    $path.AddArc($inset + $w - $rad * 2, $inset + $w - $rad * 2, $rad * 2, $rad * 2, 0, 90)
    $path.AddArc($inset, $inset + $w - $rad * 2, $rad * 2, $rad * 2, 90, 90)
    $path.CloseFigure()
    $bg = [System.Drawing.Drawing2D.LinearGradientBrush]::new(
        [System.Drawing.PointF]::new(0, 0), [System.Drawing.PointF]::new($s, $s), (C '#0B1328'), (C '#1D4ED8'))
    $g.FillPath($bg, $path)

    $cx = $s / 2.0; $cy = $s / 2.0; $R = $s * 0.34
    $penW = [Math]::Max(1.0, $s / 40.0)

    # sweep wedge (fades from the sweep line backwards)
    if ($s -ge 24) {
        for ($i = 0; $i -lt 12; $i++) {
            $alpha = [int](70 * (1 - $i / 12.0))
            $brush = [System.Drawing.SolidBrush]::new((C '#38BDF8' $alpha))
            $g.FillPie($brush, [float]($cx - $R), [float]($cy - $R), [float](2 * $R), [float](2 * $R), [float](-40 - ($i + 1) * 6), [float]6)
            $brush.Dispose()
        }
    }

    # rings
    $ring = [System.Drawing.Pen]::new((C '#7DD3FC' 150), $penW)
    foreach ($f in 1.0, 0.62) {
        $ring_r = $R * $f
        $g.DrawEllipse($ring, [float]($cx - $ring_r), [float]($cy - $ring_r), [float](2 * $ring_r), [float](2 * $ring_r))
    }
    if ($s -ge 48) {
        $ring_r = $R * 0.26
        $g.DrawEllipse($ring, [float]($cx - $ring_r), [float]($cy - $ring_r), [float](2 * $ring_r), [float](2 * $ring_r))
    }

    # sweep line
    $a = -40 * [Math]::PI / 180
    $line = [System.Drawing.Pen]::new((C '#E0F2FE'), [Math]::Max(1.2, $s / 26.0))
    $line.StartCap = $line.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $g.DrawLine($line, [float]$cx, [float]$cy, [float]($cx + $R * [Math]::Cos($a)), [float]($cy + $R * [Math]::Sin($a)))

    # blips: one clean repo (green), one needing attention (amber)
    function Blip([double]$deg, [double]$dist, [string]$hex, [double]$size) {
        $t = $deg * [Math]::PI / 180
        $d = [Math]::Max(2.0, $s * $size)
        $x = $cx + $R * $dist * [Math]::Cos($t) - $d / 2
        $y = $cy + $R * $dist * [Math]::Sin($t) - $d / 2
        $b = [System.Drawing.SolidBrush]::new((C $hex))
        $g.FillEllipse($b, [float]$x, [float]$y, [float]$d, [float]$d)
        $b.Dispose()
    }
    Blip -70 0.72 '#22C55E' 0.11
    Blip 145 0.58 '#F59E0B' 0.13
    Blip 0 0 '#E0F2FE' 0.07

    $g.Dispose()
    $ms = [System.IO.MemoryStream]::new()
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    , $ms.ToArray()
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$frames = foreach ($sz in $sizes) { , (New-RadarPng $sz) }

# ICO container with PNG frames
$ico = [System.IO.MemoryStream]::new()
$bw = [System.IO.BinaryWriter]::new($ico)
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $sz = $sizes[$i]; $data = $frames[$i]
    $bw.Write([byte]($sz -ge 256 ? 0 : $sz)); $bw.Write([byte]($sz -ge 256 ? 0 : $sz))
    $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([uint16]1); $bw.Write([uint16]32)
    $bw.Write([uint32]$data.Length); $bw.Write([uint32]$offset)
    $offset += $data.Length
}
foreach ($data in $frames) { $bw.Write($data) }
$bw.Flush()
[System.IO.File]::WriteAllBytes((Join-Path $OutDir 'RepoRadar.ico'), $ico.ToArray())
[System.IO.File]::WriteAllBytes((Join-Path $OutDir 'RepoRadar.png'), $frames[-1])
Write-Host "Wrote RepoRadar.ico and RepoRadar.png to $OutDir"
