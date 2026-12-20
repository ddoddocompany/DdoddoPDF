# Builds a multi-size ICO (16/32/48/256, PNG frames) from a square PNG.
#   powershell -ExecutionPolicy Bypass -File tools\make-ico.ps1 [-Source <png>] [-Output <ico>]
param(
    [string]$Source = (Join-Path $PSScriptRoot '..\src\DdoddoPDF.App\Assets\app-source.png'),
    [string]$Output = (Join-Path $PSScriptRoot '..\src\DdoddoPDF.App\Assets\app.ico')
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$Source = (Resolve-Path $Source).Path
$Output = [System.IO.Path]::GetFullPath($Output)
$sizes = 16, 32, 48, 256
$src = [System.Drawing.Image]::FromFile($Source)
$frames = foreach ($s in $sizes) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.InterpolationMode = 'HighQualityBicubic'
    $g.SmoothingMode = 'HighQuality'
    $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([System.Drawing.Color]::Transparent)
    $g.DrawImage($src, 0, 0, $s, $s)
    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    , $ms.ToArray()
}
$src.Dispose()

$fs = [System.IO.File]::Create($Output)
$w = New-Object System.IO.BinaryWriter $fs
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]
    $dim = if ($s -ge 256) { 0 } else { $s }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$frames[$i].Length); $w.Write([uint32]$offset)
    $offset += $frames[$i].Length
}
foreach ($f in $frames) { $w.Write($f) }
$w.Dispose(); $fs.Dispose()
"ICO: $Output ($((Get-Item $Output).Length) bytes)"
