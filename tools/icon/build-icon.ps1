<#
Draws the application icon. Everything is generated, so the icon cannot drift from the
palette, and regenerating is one command:

    powershell -NoProfile -File tools/icon/build-icon.ps1
    powershell -NoProfile -File tools/icon/build-icon.ps1 -Preview out.png -Style bars

Writes assets/icon/amberpane.ico (9 sizes, PNG-compressed entries), which is both the
executable's icon (ApplicationIcon in Amberpane.csproj) and the WPF Window.Icon resource.

The colours are the shipped dark-theme defaults from App.xaml: accent #83DB72 on ink
#0B120A, with the same slight vertical lift the panel's own accent fill has.

Three marks are available so the choice is reproducible rather than a one-off:
  bars      three stacked rows, the panel itself
  monogram  the letter A, ink on accent (default: the clearest at 16 px)
  glyph     the panel header's devices glyph (Segoe Fluent Icons E8EA)
#>
param(
    [string]$Preview = '',
    [ValidateSet('bars', 'monogram', 'glyph')]
    [string]$Style = 'monogram'
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$outDir = Join-Path $repo 'assets\icon'
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
$icoPath = Join-Path $outDir 'amberpane.ico'

$ink = [System.Drawing.Color]::FromArgb(255, 0x0B, 0x12, 0x0A)
$lift = [System.Drawing.Color]::FromArgb(255, 0x9C, 0xEE, 0x8B)
$accent = [System.Drawing.Color]::FromArgb(255, 0x74, 0xD1, 0x63)

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256

function New-Mark([int]$size, [string]$style) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    try {
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAliasGridFit
        $g.Clear([System.Drawing.Color]::Transparent)

        # Rounded square. The radius scales but never turns a 16 px icon into a circle;
        # 0.30 matches the header mark's 9/26 at the larger sizes.
        $inset = [Math]::Max(0.0, $size * 0.02)
        $side = $size - 2 * $inset
        $radius = [Math]::Max(2.0, $side * 0.30)
        $path = New-Object System.Drawing.Drawing2D.GraphicsPath
        $d = $radius * 2
        $path.AddArc($inset, $inset, $d, $d, 180, 90)
        $path.AddArc($inset + $side - $d, $inset, $d, $d, 270, 90)
        $path.AddArc($inset + $side - $d, $inset + $side - $d, $d, $d, 0, 90)
        $path.AddArc($inset, $inset + $side - $d, $d, $d, 90, 90)
        $path.CloseFigure()
        $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
            (New-Object System.Drawing.PointF(0, 0)),
            (New-Object System.Drawing.PointF($size, $size)),
            $lift, $accent)
        $g.FillPath($brush, $path)
        $inkBrush = New-Object System.Drawing.SolidBrush($ink)

        try {
            switch ($style) {
                'bars' {
                    # Three stacked rows, left-aligned: the panel as a shape. Widths step
                    # down so it reads as content rather than as a hamburger menu.
                    $left = $size * 0.24
                    $barH = [Math]::Max(1.0, $size * 0.115)
                    $gap = $size * 0.085
                    $top = ($size - (3 * $barH + 2 * $gap)) / 2
                    $widths = 0.52, 0.40, 0.30
                    $r = $barH / 2
                    for ($i = 0; $i -lt 3; $i++) {
                        $w = $size * $widths[$i]
                        $y = $top + $i * ($barH + $gap)
                        $bar = New-Object System.Drawing.Drawing2D.GraphicsPath
                        $bar.AddArc($left, $y, $barH, $barH, 90, 180)
                        $bar.AddArc($left + $w - $barH, $y, $barH, $barH, 270, 180)
                        $bar.CloseFigure()
                        $g.FillPath($inkBrush, $bar)
                        $bar.Dispose()
                    }
                }
                'monogram' {
                    $fontSize = [float]($side * 0.60)
                    $font = New-Object System.Drawing.Font('Segoe UI Semibold', $fontSize, [System.Drawing.FontStyle]::Regular, [System.Drawing.GraphicsUnit]::Pixel)
                    try {
                        $format = New-Object System.Drawing.StringFormat
                        $format.Alignment = [System.Drawing.StringAlignment]::Center
                        $format.LineAlignment = [System.Drawing.StringAlignment]::Center
                        # A pixel down, because an uppercase A's visual centre sits above the
                        # box centre and the mark would look high.
                        $rect = New-Object System.Drawing.RectangleF(0, ($size * 0.02), $size, $size)
                        $g.DrawString('A', $font, $inkBrush, $rect, $format)
                    }
                    finally { $font.Dispose() }
                }
                default {
                    $fontSize = [float]($side * 0.52)
                    try { $font = New-Object System.Drawing.Font('Segoe Fluent Icons', $fontSize, [System.Drawing.FontStyle]::Regular, [System.Drawing.GraphicsUnit]::Pixel) }
                    catch { $font = New-Object System.Drawing.Font('Segoe MDL2 Assets', $fontSize, [System.Drawing.FontStyle]::Regular, [System.Drawing.GraphicsUnit]::Pixel) }
                    try {
                        $format = New-Object System.Drawing.StringFormat
                        $format.Alignment = [System.Drawing.StringAlignment]::Center
                        $format.LineAlignment = [System.Drawing.StringAlignment]::Center
                        $rect = New-Object System.Drawing.RectangleF(0, 0, $size, $size)
                        $g.DrawString([string][char]0xE8EA, $font, $inkBrush, $rect, $format)
                    }
                    finally { $font.Dispose() }
                }
            }
        }
        finally { $inkBrush.Dispose(); $brush.Dispose(); $path.Dispose() }
    }
    finally { $g.Dispose() }
    return $bmp
}

# --- write the .ico container: 9 PNG entries, the layout Vista and later expect -------------
$pngs = @()
foreach ($size in $sizes) {
    $bmp = New-Mark $size $Style
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    $pngs += , @{ Size = $size; Bytes = $ms.ToArray() }
    $ms.Dispose()
}

$fs = [System.IO.File]::Create($icoPath)
$bw = New-Object System.IO.BinaryWriter($fs)
try {
    $bw.Write([UInt16]0)               # reserved
    $bw.Write([UInt16]1)               # type: icon
    $bw.Write([UInt16]$pngs.Count)
    $offset = 6 + 16 * $pngs.Count
    foreach ($p in $pngs) {
        $dim = if ($p.Size -ge 256) { 0 } else { $p.Size }
        $bw.Write([Byte]$dim)          # width  (0 means 256)
        $bw.Write([Byte]$dim)          # height
        $bw.Write([Byte]0)             # palette count
        $bw.Write([Byte]0)             # reserved
        $bw.Write([UInt16]1)           # colour planes
        $bw.Write([UInt16]32)          # bits per pixel
        $bw.Write([UInt32]$p.Bytes.Length)
        $bw.Write([UInt32]$offset)
        $offset += $p.Bytes.Length
    }
    foreach ($p in $pngs) { $bw.Write($p.Bytes) }
}
finally { $bw.Dispose(); $fs.Dispose() }

Write-Output ("wrote " + $icoPath + "  (" + $Style + ", " + $sizes.Count + " sizes, " + [math]::Round((Get-Item $icoPath).Length / 1KB, 1) + " KB)")

if ($Preview) {
    # A contact sheet: every size in a 64 px cell on a mid grey, so the small ones can be judged.
    $cell = 64
    $sheetW = ($sizes.Count) * ($cell + 8) + 8
    $sheetH = $cell + 16
    $sheet = New-Object System.Drawing.Bitmap($sheetW, $sheetH, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($sheet)
    $g.Clear([System.Drawing.Color]::FromArgb(255, 0x30, 0x30, 0x34))
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
    $x = 8
    foreach ($size in $sizes) {
        $bmp = New-Mark $size $Style
        $g.DrawImage($bmp, (New-Object System.Drawing.Rectangle($x, 8, $cell, $cell)))
        $bmp.Dispose()
        $x += $cell + 8
    }
    $g.Dispose()
    $sheet.Save($Preview, [System.Drawing.Imaging.ImageFormat]::Png)
    $sheet.Dispose()
    Write-Output ("preview: " + $Preview)
}