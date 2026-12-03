# Draws the app icon (src\app.ico) at 16-256 px: the header's Wi-Fi logo plus a green "locked on" target badge.
# Run once after changing the design; Build.ps1 embeds the .ico into the exe.

Add-Type -AssemblyName System.Drawing
$root = Split-Path -Parent $PSScriptRoot
$out  = Join-Path $root 'src\app.ico'

$bg     = [Drawing.Color]::FromArgb(13, 15, 20)
$accent = [Drawing.Color]::FromArgb(56, 189, 248)
$purple = [Drawing.Color]::FromArgb(167, 139, 250)
$good   = [Drawing.Color]::FromArgb(52, 211, 153)

function RoundRect([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object Drawing.Drawing2D.GraphicsPath
    $d = 2 * $r
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

function Draw([int]$n) {
    $bmp = New-Object Drawing.Bitmap $n, $n, ([Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([Drawing.Color]::Transparent)

    $m = [Math]::Max(0.5, $n * 0.03)
    $s = $n - 2 * $m
    $path = RoundRect $m $m $s $s ($n * 0.22)
    $rect = New-Object Drawing.RectangleF $m, $m, $s, $s
    $grad = New-Object Drawing.Drawing2D.LinearGradientBrush $rect, $accent, $purple, 45.0
    $g.FillPath($grad, $path)
    # soft top highlight
    if ($n -ge 32) {
        $hl = New-Object Drawing.Drawing2D.LinearGradientBrush $rect, ([Drawing.Color]::FromArgb(70, 255, 255, 255)), ([Drawing.Color]::FromArgb(0, 255, 255, 255)), 90.0
        $g.FillPath($hl, $path)
    }

    # Wi-Fi arcs
    $cx = $n * 0.5; $cy = $n * 0.70
    $w = [Math]::Max(1.6, $n * 0.085)
    $pen = New-Object Drawing.Pen $bg, $w
    $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
    $arcs = if ($n -le 16) { 2 } else { 3 }
    $step = if ($n -le 16) { 0.24 } else { 0.165 }
    for ($i = 1; $i -le $arcs; $i++) {
        $r = $n * $step * $i
        $g.DrawArc($pen, [float]($cx - $r), [float]($cy - $r), [float](2 * $r), [float](2 * $r), 225, 90)
    }
    $dot = [Math]::Max(2.2, $n * 0.11)
    $g.FillEllipse((New-Object Drawing.SolidBrush $bg), [float]($cx - $dot / 2), [float]($cy - $dot / 2), [float]$dot, [float]$dot)

    # "locked on this access point" badge
    if ($n -ge 32) {
        $br = $n * 0.36
        $bx = $n - $br - $n * 0.01; $by = $n - $br - $n * 0.01
        $g.FillEllipse((New-Object Drawing.SolidBrush $bg), [float]$bx, [float]$by, [float]$br, [float]$br)
        $gp = New-Object Drawing.Pen $good, ([Math]::Max(1.2, $n * 0.035))
        $ir = $br * 0.56
        $icx = $bx + $br / 2; $icy = $by + $br / 2
        $g.DrawEllipse($gp, [float]($icx - $ir / 2), [float]($icy - $ir / 2), [float]$ir, [float]$ir)
        $t = $br * 0.36
        $g.DrawLine($gp, [float]$icx, [float]($icy - $t), [float]$icx, [float]($icy - $ir / 2 + $gp.Width * 0.2))
        $g.DrawLine($gp, [float]$icx, [float]($icy + $t), [float]$icx, [float]($icy + $ir / 2 - $gp.Width * 0.2))
        $g.DrawLine($gp, [float]($icx - $t), [float]$icy, [float]($icx - $ir / 2 + $gp.Width * 0.2), [float]$icy)
        $g.DrawLine($gp, [float]($icx + $t), [float]$icy, [float]($icx + $ir / 2 - $gp.Width * 0.2), [float]$icy)
        $cd = $br * 0.14
        $g.FillEllipse((New-Object Drawing.SolidBrush $good), [float]($icx - $cd / 2), [float]($icy - $cd / 2), [float]$cd, [float]$cd)
    }
    $g.Dispose()
    return $bmp
}

# ICO container with PNG-compressed images
$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$pngs = foreach ($n in $sizes) {
    $b = Draw $n
    $ms = New-Object IO.MemoryStream
    $b.Save($ms, [Drawing.Imaging.ImageFormat]::Png)
    $b.Dispose()
    , $ms.ToArray()
}
$fs = [IO.File]::Create($out)
$w = New-Object IO.BinaryWriter $fs
$w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $n = $sizes[$i]
    $w.Write([byte]($n % 256)); $w.Write([byte]($n % 256)); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([UInt16]1); $w.Write([UInt16]32)
    $w.Write([UInt32]$pngs[$i].Length); $w.Write([UInt32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $w.Write($p) }
$w.Close()

# preview sheet
$sheet = New-Object Drawing.Bitmap 560, 280
$g = [Drawing.Graphics]::FromImage($sheet)
$g.Clear($bg)
$x = 10
foreach ($n in 16, 24, 32, 48, 64, 128) { $b = Draw $n; $g.DrawImage($b, $x, 270 - $n); $x += $n + 14; $b.Dispose() }
$b = Draw 256; $g.DrawImage($b, 300, 12, 256, 256); $b.Dispose()
$g.Dispose()
$sheet.Save((Join-Path $root 'tools\icon-preview.png'))
Write-Host "Wrote $out"
