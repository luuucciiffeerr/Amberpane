# Builds the pixel cat's sprite sheet from text grids, so the art stays diffable,
# recolourable and reviewable in git (plan 6.3).
#
#   assets/cat/palette.txt   one line per colour:  <char> <#RRGGBB>
#   assets/cat/<state>-<n>.txt   one frame per file, one character per pixel
#
#   powershell -File tools/sprites/build-sprites.ps1            # writes cat.png + contact-sheet.png
#   powershell -File tools/sprites/build-sprites.ps1 -Scale 12  # bigger review sheet
#
# Frames are laid out in rows by state (sit, walk, sleep) and in columns by frame index,
# so the sheet itself is the index: row 0 = sit, row 1 = walk, row 2 = sleep.
param(
    [string]$Assets = '',
    [int]$Scale = 8,
    [string]$Out = ''
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$tools = $PSScriptRoot
$repo = Split-Path (Split-Path $tools -Parent) -Parent
if (-not $Assets) { $Assets = Join-Path $repo 'assets\cat' }
if (-not $Out) { $Out = $Assets }

$paletteFile = Join-Path $Assets 'palette.txt'
if (-not (Test-Path $paletteFile)) { Write-Output ("no palette at " + $paletteFile); exit 2 }

$palette = @{}
Get-Content $paletteFile | ForEach-Object {
    $line = $_.Trim()
    if ($line.Length -eq 0 -or $line.StartsWith('#')) { return }
    $parts = $line -split '\s+'
    if ($parts.Count -ge 2) { $palette[$parts[0]] = [System.Drawing.ColorTranslator]::FromHtml($parts[1]) }
}
if ($palette.Count -eq 0) { Write-Output 'palette is empty'; exit 2 }

$states = @('sit', 'walk', 'sleep')
$frames = @()
foreach ($state in $states) {
    $files = Get-ChildItem (Join-Path $Assets ($state + '-*.txt')) -ErrorAction SilentlyContinue |
             Sort-Object { [int]($_.BaseName -replace '.*-', '') }
    foreach ($f in $files) { $frames += [pscustomobject]@{ State = $state; Path = $f.FullName } }
}
if ($frames.Count -eq 0) { Write-Output ("no frame files in " + $Assets); exit 2 }

# Every frame must be the same size: the sheet is a grid, and a ragged frame would
# shift every frame after it.
$grid = @()
$width = 0; $height = 0
foreach ($f in $frames) {
    $lines = @(Get-Content $f.Path | Where-Object { $_ -notmatch '^\s*#' })
    $w = ($lines | ForEach-Object { $_.Length } | Measure-Object -Maximum).Maximum
    if ($width -eq 0) { $width = $w; $height = $lines.Count }
    if ($w -ne $width -or $lines.Count -ne $height) {
        Write-Output ("frame size mismatch: " + $f.Path + " is " + $w + "x" + $lines.Count + ", expected " + $width + "x" + $height)
        exit 1
    }
    $grid += ,$lines
}
Write-Output ("frames: " + $frames.Count + " at " + $width + "x" + $height + " (" + (($states | ForEach-Object { $_ }) -join '/') + ")")

$pad = 1
$sheetW = $frames.Count * ($width + $pad) + $pad
$sheetH = $states.Count * ($height + $pad) + $pad
$sheetW = [int]$sheetW; $sheetH = [int]$sheetH
$sheet = New-Object System.Drawing.Bitmap -ArgumentList $sheetW, $sheetH
$g = [System.Drawing.Graphics]::FromImage($sheet)
$g.Clear([System.Drawing.Color]::Transparent)
$g.Dispose()

for ($i = 0; $i -lt $frames.Count; $i++) {
    $stateIndex = [array]::IndexOf($states, $frames[$i].State)
    $col = 0
    # place each frame in the first free column of its state's row
    $used = @{}
    for ($j = 0; $j -lt $i; $j++) { if ($frames[$j].State -eq $frames[$i].State) { $used[$j] = $true } }
    $col = $used.Count
    $ox = $pad + $col * ($width + $pad)
    $oy = $pad + $stateIndex * ($height + $pad)
    $lines = $grid[$i]
    for ($y = 0; $y -lt $lines.Count; $y++) {
        $row = $lines[$y]
        for ($x = 0; $x -lt $row.Length; $x++) {
            $ch = $row[$x].ToString()
            if ($ch -eq '.' -or $ch -eq ' ') { continue }
            if (-not $palette.ContainsKey($ch)) { Write-Output ("unknown palette char '" + $ch + "' in " + $frames[$i].Path); exit 1 }
            $sheet.SetPixel($ox + $x, $oy + $y, $palette[$ch])
        }
    }
}

$sheetPath = Join-Path $Out 'cat.png'
$sheet.Save($sheetPath, [System.Drawing.Imaging.ImageFormat]::Png)
$sheet.Dispose()
Write-Output ("sprite sheet: " + $sheetPath)

# Contact sheet: every frame at review scale with a gap, so the art can be inspected
# at x1 and at the size it will actually be drawn before it ships.
$cell = [Math]::Max($width, $height) * $Scale + 8
$cols = $frames.Count
$contactW = [int]($cols * $cell); $contactH = [int]($states.Count * $cell)
$contact = New-Object System.Drawing.Bitmap -ArgumentList $contactW, $contactH
$cg = [System.Drawing.Graphics]::FromImage($contact)
$cg.Clear([System.Drawing.Color]::FromArgb(255, 20, 24, 20))
$cg.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
$cg.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::Half
$src = New-Object System.Drawing.Bitmap($sheetPath)
for ($i = 0; $i -lt $frames.Count; $i++) {
    $stateIndex = [array]::IndexOf($states, $frames[$i].State)
    $col = 0
    $used = 0
    for ($j = 0; $j -lt $i; $j++) { if ($frames[$j].State -eq $frames[$i].State) { $used++ } }
    $col = $used
    $rect = New-Object System.Drawing.Rectangle(($pad + $col * ($width + $pad)), ($pad + $stateIndex * ($height + $pad)), $width, $height)
    $dest = New-Object System.Drawing.Rectangle(($col * $cell + 4), ($stateIndex * $cell + 4), ($width * $Scale), ($height * $Scale))
    $cg.DrawImage($src, $dest, $rect, [System.Drawing.GraphicsUnit]::Pixel)
}
$cg.Dispose()
$src.Dispose()
$contactPath = Join-Path $Out 'contact-sheet.png'
$contact.Save($contactPath, [System.Drawing.Imaging.ImageFormat]::Png)
$contact.Dispose()
Write-Output ("contact sheet: " + $contactPath)
