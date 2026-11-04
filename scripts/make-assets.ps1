$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$dir = Join-Path (Split-Path $PSScriptRoot -Parent) 'packaging\Assets'
New-Item -ItemType Directory -Force $dir | Out-Null
foreach ($spec in @(@('StoreLogo', 50), @('Square150x150Logo', 150), @('Square44x44Logo', 44))) {
    $name = $spec[0]; $px = $spec[1]
    $bmp = New-Object System.Drawing.Bitmap $px, $px
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::FromArgb(255, 32, 32, 40))
    $w = [math]::Max(2, [int]($px * 0.12)); $h = [int]($px * 0.5)
    $brush = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 37, 211, 102))
    $g.FillRectangle($brush, [int]($px - $w - $px * 0.18), [int](($px - $h) / 2), $w, $h)
    $bmp.Save((Join-Path $dir "$name.png"), [System.Drawing.Imaging.ImageFormat]::Png)
    $brush.Dispose(); $g.Dispose(); $bmp.Dispose()
}
Write-Host "Assets written to $dir"
