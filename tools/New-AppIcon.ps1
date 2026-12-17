# Build the multi-resolution application icon (assets\app.ico).
# Run: powershell -ExecutionPolicy Bypass -File tools\New-AppIcon.ps1
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$root = Split-Path -Parent $PSScriptRoot
$outFile = Join-Path $root 'assets\app.ico'
$preview = Join-Path $root 'assets\icon-preview.png'
$sizes = @(16, 20, 24, 32, 40, 48, 64, 128, 256)

function New-RoundedPath([single]$x, [single]$y, [single]$w, [single]$h, [single]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

function New-IconPng([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    try {
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $g.Clear([System.Drawing.Color]::Transparent)
        $g.ScaleTransform(($size / 256.0), ($size / 256.0))

        $bg = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 37, 99, 235))
        $bgPath = New-RoundedPath 8 8 240 240 54
        $g.FillPath($bg, $bgPath)

        $white = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::White)
        $capPath = New-RoundedPath 94 40 68 122 34
        $g.FillPath($white, $capPath)

        $pen = New-Object System.Drawing.Pen([System.Drawing.Color]::White, 17)
        $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
        $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
        $g.DrawArc($pen, 70, 98, 116, 114, 4, 172)
        $g.DrawLine($pen, 128, 210, 128, 230)
        $g.DrawLine($pen, 98, 230, 158, 230)

        $pen.Dispose(); $white.Dispose(); $capPath.Dispose(); $bg.Dispose(); $bgPath.Dispose()
        $ms = New-Object System.IO.MemoryStream
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        return ,$ms.ToArray()
    }
    finally {
        $g.Dispose(); $bmp.Dispose()
    }
}

$images = @()
foreach ($size in $sizes) { $images += ,@($size, (New-IconPng $size)) }

$fs = [System.IO.File]::Open($outFile, [System.IO.FileMode]::Create, [System.IO.FileAccess]::Write)
$bw = New-Object System.IO.BinaryWriter($fs)
try {
    $bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$images.Count)
    $offset = 6 + 16 * $images.Count
    foreach ($img in $images) {
        $size = [int]$img[0]; $bytes = [byte[]]$img[1]
        [byte]$dim = 0
        if ($size -lt 256) { $dim = [byte]$size }
        $bw.Write($dim); $bw.Write($dim)
        $bw.Write([byte]0); $bw.Write([byte]0); $bw.Write([uint16]1); $bw.Write([uint16]32)
        $bw.Write([uint32]$bytes.Length); $bw.Write([uint32]$offset)
        $offset += $bytes.Length
    }
    foreach ($img in $images) { $bw.Write([byte[]]$img[1]) }
}
finally { $bw.Dispose(); $fs.Dispose() }
$large = $images[$images.Count - 1]
[System.IO.File]::WriteAllBytes($preview, [byte[]]$large[1])
Write-Output "Created $outFile ($((Get-Item $outFile).Length) bytes)"
