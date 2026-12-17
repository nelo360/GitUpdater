# Genera GitUpdater.App\app.ico (icono con PNG de 16, 32, 48 y 256 px). Solo hace falta ejecutarlo si se quiere cambiar el diseño.
Add-Type -AssemblyName System.Drawing

function New-IconPng([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)

    # Fondo: cuadrado redondeado con degradado azul
    $r = $size * 0.22
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $path.AddArc(0, 0, $d, $d, 180, 90)
    $path.AddArc($size - $d - 1, 0, $d, $d, 270, 90)
    $path.AddArc($size - $d - 1, $size - $d - 1, $d, $d, 0, 90)
    $path.AddArc(0, $size - $d - 1, $d, $d, 90, 90)
    $path.CloseFigure()
    $rect = New-Object System.Drawing.RectangleF 0, 0, $size, $size
    $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, ([System.Drawing.Color]::FromArgb(255, 38, 132, 255)), ([System.Drawing.Color]::FromArgb(255, 0, 82, 204)), 90
    $g.FillPath($brush, $path)

    # Flecha hacia abajo (traer cambios) sobre una línea (la rama)
    $white = [System.Drawing.Color]::White
    $pen = New-Object System.Drawing.Pen $white, ([single]($size * 0.11))
    $pen.StartCap = 'Round'; $pen.EndCap = 'Round'; $pen.LineJoin = 'Round'
    $cx = $size / 2
    $g.DrawLine($pen, $cx, $size * 0.20, $cx, $size * 0.60)
    $g.DrawLine($pen, $size * 0.32, $size * 0.44, $cx, $size * 0.63)
    $g.DrawLine($pen, $size * 0.68, $size * 0.44, $cx, $size * 0.63)
    $g.DrawLine($pen, $size * 0.26, $size * 0.80, $size * 0.74, $size * 0.80)

    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
    , $ms.ToArray()
}

$sizes = 16, 32, 48, 256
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
