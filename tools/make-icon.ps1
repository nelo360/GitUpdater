# Genera GitUpdater.App\app.ico (icono con PNG de 16 a 256 px). Solo hace falta ejecutarlo si se quiere cambiar el diseño.
Add-Type -AssemblyName System.Drawing

function New-IconPng([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([System.Drawing.Color]::Transparent)
    $g.ScaleTransform(($size / 256), ($size / 256))   # se dibuja siempre sobre 256 x 256

    # Fondo: cuadrado redondeado con degradado azul
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = 112
    $path.AddArc(4, 4, $d, $d, 180, 90)
    $path.AddArc(252 - $d, 4, $d, $d, 270, 90)
    $path.AddArc(252 - $d, 252 - $d, $d, $d, 0, 90)
    $path.AddArc(4, 252 - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    $rect = New-Object System.Drawing.RectangleF 0, 0, 256, 256
    $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, ([System.Drawing.Color]::FromArgb(255, 47, 140, 255)), ([System.Drawing.Color]::FromArgb(255, 10, 75, 194)), 90
    $g.FillPath($brush, $path)

    # Una «G» cuyo arco termina en flecha (actualizar)
    $white = [System.Drawing.Color]::White
    $pen = New-Object System.Drawing.Pen $white, 28
    $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
    $g.DrawArc($pen, 54, 54, 148, 148, 0, 310)
    $g.DrawLine($pen, 202, 128, 134, 128)
    $head = [System.Drawing.PointF[]]@(
        (New-Object System.Drawing.PointF 205, 98),
        (New-Object System.Drawing.PointF 201, 40),
        (New-Object System.Drawing.PointF 150, 102))
    $g.FillPolygon((New-Object System.Drawing.SolidBrush $white), $head)

    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
    , $ms.ToArray()
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 256
$pngs = $sizes | ForEach-Object { , (New-IconPng $_) }

$out = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter $out
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]
    $w.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
    $w.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
    $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$pngs[$i].Length); $w.Write([uint32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $w.Write($p) }
$w.Flush()
$dest = Join-Path $PSScriptRoot '..\GitUpdater.App\app.ico'
[System.IO.File]::WriteAllBytes([System.IO.Path]::GetFullPath($dest), $out.ToArray())
"Icono creado: $([System.IO.Path]::GetFullPath($dest))"
