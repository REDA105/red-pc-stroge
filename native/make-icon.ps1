$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing

function New-IconBitmap([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.Clear([System.Drawing.Color]::Transparent)

    $pad = [float]($size * 0.04)
    $w = [float]($size - $pad * 2)
    $r = [float]($size * 0.24)

    # Rounded rect path
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $path.AddArc($pad, $pad, $d, $d, 180, 90)
    $path.AddArc($pad + $w - $d, $pad, $d, $d, 270, 90)
    $path.AddArc($pad + $w - $d, $pad + $w - $d, $d, $d, 0, 90)
    $path.AddArc($pad, $pad + $w - $d, $d, $d, 90, 90)
    $path.CloseFigure()

    $rect = New-Object System.Drawing.RectangleF($pad, $pad, $w, $w)
    $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        $rect,
        [System.Drawing.Color]::FromArgb(255, 59, 130, 246),
        [System.Drawing.Color]::FromArgb(255, 124, 58, 237),
        45.0
    )
    $g.FillPath($brush, $path)

    # Crisp white hard-drive glyph
    $stroke = [Math]::Max(1.4, $size * 0.055)
    $pen = New-Object System.Drawing.Pen([System.Drawing.Color]::White, $stroke)
    $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $pen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round

    # Lower drive body
    $bx = $size * 0.20
    $by = $size * 0.56
    $bw = $size * 0.60
    $bh = $size * 0.22
    $br = [Math]::Max(2.0, $size * 0.06)
    $bodyPath = New-Object System.Drawing.Drawing2D.GraphicsPath
    $bd = $br * 2
    $bodyPath.AddArc($bx, $by, $bd, $bd, 180, 90)
    $bodyPath.AddArc($bx + $bw - $bd, $by, $bd, $bd, 270, 90)
    $bodyPath.AddArc($bx + $bw - $bd, $by + $bh - $bd, $bd, $bd, 0, 90)
    $bodyPath.AddArc($bx, $by + $bh - $bd, $bd, $bd, 90, 90)
    $bodyPath.CloseFigure()
    $g.DrawPath($pen, $bodyPath)

    # Top angled drive deck
    $pts = @(
        (New-Object System.Drawing.PointF(($size * 0.21), ($size * 0.57))),
        (New-Object System.Drawing.PointF(($size * 0.30), ($size * 0.27))),
        (New-Object System.Drawing.PointF(($size * 0.70), ($size * 0.27))),
        (New-Object System.Drawing.PointF(($size * 0.79), ($size * 0.57)))
    )
    $g.DrawLines($pen, $pts)

    # Status LEDs & line
    $dotR = [Math]::Max(1.0, $size * 0.032)
    $whiteBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::White)
    $g.FillEllipse($whiteBrush, ($size * 0.30 - $dotR), ($size * 0.67 - $dotR), $dotR * 2, $dotR * 2)
    $g.FillEllipse($whiteBrush, ($size * 0.42 - $dotR), ($size * 0.67 - $dotR), $dotR * 2, $dotR * 2)
    $g.DrawLine($pen, ($size * 0.56), ($size * 0.67), ($size * 0.70), ($size * 0.67))

    $whiteBrush.Dispose()
    $pen.Dispose()
    $bodyPath.Dispose()
    $brush.Dispose()
    $path.Dispose()
    $g.Dispose()
    return $bmp
}

$sizes = @(16, 32, 48, 256)
$pngDatas = @()
foreach ($s in $sizes) {
    $b = New-IconBitmap $s
    $ms = New-Object System.IO.MemoryStream
    $b.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $pngDatas += ,$ms.ToArray()
    $ms.Dispose()
    $b.Dispose()
}

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$icoPath = Join-Path $root "app.ico"
$fs = [System.IO.File]::Open($icoPath, [System.IO.FileMode]::Create)
$bw = New-Object System.IO.BinaryWriter($fs)

# ICONDIR header
$bw.Write([UInt16]0)
$bw.Write([UInt16]1)
$bw.Write([UInt16]$sizes.Count)

$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $sz = $sizes[$i]
    $data = $pngDatas[$i]
    $dim = if ($sz -ge 256) { [byte]0 } else { [byte]$sz }
    $bw.Write($dim)
    $bw.Write($dim)
    $bw.Write([byte]0)
    $bw.Write([byte]0)
    $bw.Write([UInt16]1)
    $bw.Write([UInt16]32)
    $bw.Write([UInt32]$data.Length)
    $bw.Write([UInt32]$offset)
    $offset += $data.Length
}

foreach ($data in $pngDatas) {
    $bw.Write($data)
}

$bw.Close()
$fs.Close()
Write-Host "Icon created: $icoPath ($((Get-Item $icoPath).Length) bytes)"
