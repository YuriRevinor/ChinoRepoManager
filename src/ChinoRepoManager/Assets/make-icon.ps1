<#
.SYNOPSIS
    Builds ChinoRepoManager.ico (16–256 px, PNG frames) and ChinoRepoManager.png (256 px) from a square picture on a
    white background (icon-source.webp next to this script by default).

.DESCRIPTION
    The white background is made transparent: starting from the border, near-white pixels connected to
    the edge become fully transparent, and a narrow band along them gets partial alpha with the white
    blended out, so anti-aliased outlines stay smooth. White areas enclosed by outlines (eye highlights,
    clothes) are kept. Decoding uses WIC, so any format Windows can read (webp, png, jpg) works.

    Run with PowerShell 7 on Windows:  ./make-icon.ps1 [-Source picture] [-Preview preview.png]
#>
param(
    [string]$Source = (Join-Path $PSScriptRoot 'icon-source.webp'),
    [string]$OutDir = $PSScriptRoot,
    # also writes the cut-out on a checkerboard and on dark / light backgrounds, for checking by eye
    [string]$Preview,
    # how far from pure white (255 - min(R,G,B)) a pixel may be and still count as background
    [int]$Tolerance = 8,
    # width in pixels of the soft edge
    [int]$Feather = 2
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore, WindowsBase, System.Drawing

Add-Type -ReferencedAssemblies System.Collections, System.Runtime.InteropServices, System.Drawing.Common, System.Drawing.Primitives, System.Private.Windows.GdiPlus, System.Private.Windows.Core -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

public static class IconCutout
{
    /// <summary>Turns the white background connected to the border transparent. bgra is changed in place
    /// into premultiplied BGRA.</summary>
    public static void RemoveWhite(byte[] bgra, int w, int h, int tolerance, int feather)
    {
        int n = w * h;
        var dist = new int[n];
        for (int i = 0; i < n; i++)
        {
            int b = bgra[4 * i], g = bgra[4 * i + 1], r = bgra[4 * i + 2];
            dist[i] = 255 - Math.Min(r, Math.Min(g, b));
        }

        // flood fill the background from every border pixel
        var bg = new bool[n];
        var queue = new Queue<int>();
        for (int x = 0; x < w; x++) { Seed(x, 0); Seed(x, h - 1); }
        for (int y = 0; y < h; y++) { Seed(0, y); Seed(w - 1, y); }
        while (queue.Count > 0)
        {
            int i = queue.Dequeue(), x = i % w, y = i / w;
            if (x > 0) Seed(x - 1, y);
            if (x < w - 1) Seed(x + 1, y);
            if (y > 0) Seed(x, y - 1);
            if (y < h - 1) Seed(x, y + 1);
        }

        // distance (in pixels, chessboard) from the background, up to the feather width
        var ring = new int[n];
        for (int i = 0; i < n; i++) ring[i] = bg[i] ? 0 : int.MaxValue;
        for (int step = 1; step <= feather; step++)
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    if (ring[i] != int.MaxValue) continue;
                    for (int dy = -1; dy <= 1 && ring[i] == int.MaxValue; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int xx = x + dx, yy = y + dy;
                            if (xx < 0 || yy < 0 || xx >= w || yy >= h) continue;
                            if (ring[yy * w + xx] == step - 1) { ring[i] = step; break; }
                        }
                }

        for (int i = 0; i < n; i++)
        {
            double a;
            if (bg[i]) a = 0;
            else if (ring[i] <= feather) a = Math.Min(1.0, dist[i] / 64.0);
            else a = 1;

            // the pixel is a*colour + (1-a)*white; premultiplied colour = pixel - (1-a)*255
            for (int c = 0; c < 3; c++)
            {
                double v = bgra[4 * i + c] - (1 - a) * 255;
                bgra[4 * i + c] = (byte)Math.Max(0, Math.Min(255 * a, Math.Round(v)));
            }
            bgra[4 * i + 3] = (byte)Math.Round(255 * a);
        }

        void Seed(int x, int y)
        {
            int i = y * w + x;
            if (bg[i] || dist[i] > tolerance) return;
            bg[i] = true;
            queue.Enqueue(i);
        }
    }

    public static Bitmap ToBitmap(byte[] pbgra, int w, int h)
    {
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        for (int y = 0; y < h; y++) Marshal.Copy(pbgra, y * w * 4, data.Scan0 + y * data.Stride, w * 4);
        bmp.UnlockBits(data);
        return bmp;
    }

    /// <summary>Scales down in halving steps, then once more to the exact size, to keep small sizes crisp.</summary>
    public static Bitmap Scale(Bitmap src, int size)
    {
        var cur = src;
        while (cur.Width / 2 >= size * 2)
        {
            var half = Draw(cur, cur.Width / 2);
            if (cur != src) cur.Dispose();
            cur = half;
        }
        var result = Draw(cur, size);
        if (cur != src) cur.Dispose();
        return result;
    }

    private static Bitmap Draw(Bitmap src, int size)
    {
        var dst = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(dst);
        g.CompositingMode = CompositingMode.SourceCopy;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.SmoothingMode = SmoothingMode.HighQuality;
        using var attrs = new ImageAttributes();
        attrs.SetWrapMode(WrapMode.TileFlipXY);
        g.DrawImage(src, new Rectangle(0, 0, size, size), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, attrs);
        return dst;
    }
}
'@

# decode with WIC
$fs = [System.IO.File]::OpenRead((Resolve-Path $Source))
try { $frame = [System.Windows.Media.Imaging.BitmapDecoder]::Create($fs, 'PreservePixelFormat', 'OnLoad').Frames[0] }
finally { $fs.Close() }
$bgra32 = [System.Windows.Media.Imaging.FormatConvertedBitmap]::new($frame, [System.Windows.Media.PixelFormats]::Bgra32, $null, 0)
$w = $bgra32.PixelWidth; $h = $bgra32.PixelHeight
if ($w -ne $h) { throw "The picture must be square ($w x $h)." }
$pixels = [byte[]]::new($w * $h * 4)
$bgra32.CopyPixels($pixels, $w * 4, 0)

[IconCutout]::RemoveWhite($pixels, $w, $h, $Tolerance, $Feather)
$master = [IconCutout]::ToBitmap($pixels, $w, $h)

function Get-PngBytes([System.Drawing.Image]$img) {
    $ms = [System.IO.MemoryStream]::new()
    $img.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    , $ms.ToArray()
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$bitmaps = foreach ($sz in $sizes) { , [IconCutout]::Scale($master, $sz) }
$frames = foreach ($bmp in $bitmaps) { , (Get-PngBytes $bmp) }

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
[System.IO.File]::WriteAllBytes((Join-Path $OutDir 'ChinoRepoManager.ico'), $ico.ToArray())
[System.IO.File]::WriteAllBytes((Join-Path $OutDir 'ChinoRepoManager.png'), $frames[-1])
Write-Host "Wrote ChinoRepoManager.ico and ChinoRepoManager.png to $OutDir"

if ($Preview) {
    # top: the 512 px cut-out on a checkerboard, dark and light; bottom: every icon size on dark and light
    $big = [IconCutout]::Scale($master, 512)
    $sheet = [System.Drawing.Bitmap]::new(1536, 512 + 2 * 290)
    $g = [System.Drawing.Graphics]::FromImage($sheet)
    $g.Clear([System.Drawing.Color]::White)
    $light = [System.Drawing.Color]::FromArgb(243, 243, 243); $dark = [System.Drawing.Color]::FromArgb(32, 32, 32)
    $grey = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(204, 204, 204))
    for ($y = 0; $y -lt 512; $y += 16) { for ($x = ($y / 16 % 2) * 16; $x -lt 512; $x += 32) { $g.FillRectangle($grey, $x, $y, 16, 16) } }
    $g.FillRectangle([System.Drawing.SolidBrush]::new($dark), 512, 0, 512, 512)
    $g.FillRectangle([System.Drawing.SolidBrush]::new($light), 1024, 0, 512, 512)
    foreach ($x in 0, 512, 1024) { $g.DrawImage($big, $x, 0, 512, 512) }
    foreach ($row in @(@{ Y = 512; C = $dark }, @{ Y = 802; C = $light })) {
        $g.FillRectangle([System.Drawing.SolidBrush]::new($row.C), 0, $row.Y, 1536, 290)
        $x = 16
        foreach ($bmp in $bitmaps) {
            $g.DrawImageUnscaled($bmp, $x, $row.Y + 290 - 16 - $bmp.Height)
            $x += $bmp.Width + 16
        }
    }
    $g.Dispose()
    $sheet.Save($Preview, [System.Drawing.Imaging.ImageFormat]::Png)
    Write-Host "Wrote preview $Preview"
}
