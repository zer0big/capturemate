param([string]$Root = (Split-Path -Parent $PSScriptRoot))
Add-Type -AssemblyName System.Drawing
$logo = [System.Drawing.Image]::FromFile("$Root\Assets\logo.png")

# Crop the "O + arrow" mark from the logo (drop the "BIG" lettering)
$mark = New-Object System.Drawing.Bitmap 530, 487, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$g = [System.Drawing.Graphics]::FromImage($mark)
$g.InterpolationMode = 'NearestNeighbor'; $g.PixelOffsetMode = 'Half'
$g.DrawImage($logo, (New-Object System.Drawing.Rectangle 0, 0, 530, 487), 0, 0, 530, 487, [System.Drawing.GraphicsUnit]::Pixel)
$g.Dispose()
for ($x = 416; $x -lt 530; $x++) { for ($y = 172; $y -lt 487; $y++) { $mark.SetPixel($x, $y, [System.Drawing.Color]::Transparent) } }

# White rounded square so the mark stays visible on dark taskbars
$side = 512
$sq = New-Object System.Drawing.Bitmap $side, $side, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$g = [System.Drawing.Graphics]::FromImage($sq)
$g.SmoothingMode = 'HighQuality'; $g.InterpolationMode = 'HighQualityBicubic'
$path = New-Object System.Drawing.Drawing2D.GraphicsPath
$d = 220
$path.AddArc(0, 0, $d, $d, 180, 90); $path.AddArc($side - $d - 1, 0, $d, $d, 270, 90)
$path.AddArc($side - $d - 1, $side - $d - 1, $d, $d, 0, 90); $path.AddArc(0, $side - $d - 1, $d, $d, 90, 90)
$path.CloseFigure()
$g.FillPath([System.Drawing.Brushes]::White, $path)
$w = [int](530 * 0.74); $h = [int](487 * 0.74)
$g.DrawImage($mark, [int](($side - $w) / 2), [int](($side - $h) / 2) + 4, $w, $h)
$g.Dispose()
$sq.Save("$Root\Assets\mark.png", [System.Drawing.Imaging.ImageFormat]::Png)

$sizes = 16, 24, 32, 48, 64, 128, 256
$pngs = @()
foreach ($s in $sizes) {
    $b = New-Object System.Drawing.Bitmap $s, $s, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $gg = [System.Drawing.Graphics]::FromImage($b)
    $gg.InterpolationMode = 'HighQualityBicubic'; $gg.SmoothingMode = 'HighQuality'; $gg.PixelOffsetMode = 'HighQuality'
    $gg.DrawImage($sq, 0, 0, $s, $s); $gg.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $b.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $pngs += , ($ms.ToArray()); $b.Dispose()
}
$fs = [System.IO.File]::Create("$Root\Assets\app.ico")
$bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $dd = if ($s -ge 256) { 0 } else { $s }
    $bw.Write([byte]$dd); $bw.Write([byte]$dd); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([uint16]1); $bw.Write([uint16]32); $bw.Write([uint32]$pngs[$i].Length); $bw.Write([uint32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $bw.Write($p) }
$bw.Close(); $logo.Dispose(); $sq.Dispose(); $mark.Dispose()
Write-Output "icon generated"
