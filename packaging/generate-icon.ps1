#requires -Version 7.0
Add-Type -AssemblyName System.Drawing

$assetsDir = Join-Path $PSScriptRoot "..\assets"
if (-not (Test-Path $assetsDir)) {
    New-Item -ItemType Directory -Path $assetsDir -Force | Out-Null
}

$icoPath = Join-Path $assetsDir "app.ico"

$size = 48
$bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.Clear([System.Drawing.Color]::Transparent)

# Vinyl Record body
$brushVinyl = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 18, 24, 38))
$g.FillEllipse($brushVinyl, 2, 2, 44, 44)

# Grooves
$penGroove = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(60, 255, 255, 255)), 1
$g.DrawEllipse($penGroove, 6, 6, 36, 36)
$g.DrawEllipse($penGroove, 10, 10, 28, 28)
$g.DrawEllipse($penGroove, 14, 14, 20, 20)

# Cyan center label
$brushLabel = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 6, 182, 212))
$g.FillEllipse($brushLabel, 16, 16, 16, 16)

# Spindle hole
$brushSpindle = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 10, 14, 20))
$g.FillEllipse($brushSpindle, 21, 21, 6, 6)

# Recording red indicator (top right)
$brushRec = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 239, 68, 68))
$penRecBorder = New-Object System.Drawing.Pen ([System.Drawing.Color]::White), 1
$g.FillEllipse($brushRec, 34, 2, 10, 10)
$g.DrawEllipse($penRecBorder, 34, 2, 10, 10)

$g.Dispose()

# Save as ICO
$hIcon = $bmp.GetHicon()
$icon = [System.Drawing.Icon]::FromHandle($hIcon)
$fs = [System.IO.File]::Create($icoPath)
$icon.Save($fs)
$fs.Close()
$bmp.Dispose()

Write-Host "Created app icon at: $icoPath"
