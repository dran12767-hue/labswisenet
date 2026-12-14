param([string]$Out)
Add-Type -AssemblyName System.Drawing
function RoundPath($x, $y, $w, $h, $r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $p.AddArc($x, $y, $d, $d, 180, 90); $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90); $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure(); return $p
}
function Draw([int]$s) {
    $b = New-Object System.Drawing.Bitmap $s, $s, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($b)
    $g.SmoothingMode = 'AntiAlias'; $g.Clear([System.Drawing.Color]::Transparent)
    $u = $s / 256.0
    $blue = [System.Drawing.Color]::FromArgb(49, 130, 246)
    $g.FillPath((New-Object System.Drawing.SolidBrush $blue), (RoundPath (8*$u) (8*$u) (240*$u) (240*$u) (56*$u)))
    # 명함 (흰 카드)
    $g.FillPath([System.Drawing.Brushes]::White, (RoundPath (36*$u) (64*$u) (184*$u) (128*$u) (18*$u)))
    # QR 모양
    $ink = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(25, 31, 40))
    $q = 58*$u; $qx = 138*$u; $qy = 90*$u; $m = 68*$u / 7
    foreach ($c in @(@(0,0), @(4,0), @(0,4))) {
        $x = $qx + $c[0]*$m; $y = $qy + $c[1]*$m
        $g.FillRectangle($ink, $x, $y, 3*$m, 3*$m)
        $g.FillRectangle([System.Drawing.Brushes]::White, $x + $m*0.6, $y + $m*0.6, $m*1.8, $m*1.8)
        $g.FillRectangle($ink, $x + $m, $y + $m, $m, $m)
    }
    $g.FillRectangle($ink, $qx + 4*$m, $qy + 4*$m, $m*1.2, $m*1.2)
    $g.FillRectangle($ink, $qx + 5.8*$m, $qy + 5.8*$m, $m*1.2, $m*1.2)
    # 글자 줄
    $accent = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(49, 130, 246))
    $gray = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(209, 214, 219))
    $g.FillPath($accent, (RoundPath (56*$u) (92*$u) (66*$u) (14*$u) (7*$u)))
    $g.FillPath($gray, (RoundPath (56*$u) (118*$u) (52*$u) (10*$u) (5*$u)))
    $g.FillPath($gray, (RoundPath (56*$u) (138*$u) (40*$u) (10*$u) (5*$u)))
    $g.Dispose(); return $b
}
$sizes = 256, 64, 48, 32, 24, 16
$pngs = foreach ($s in $sizes) { $bm = Draw $s; $ms = New-Object System.IO.MemoryStream; $bm.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png); $bm.Dispose(); ,$ms.ToArray() }
$fs = [System.IO.File]::Create($Out); $w = New-Object System.IO.BinaryWriter $fs
$w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$sizes.Count)
$off = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $d = if ($s -ge 256) { 0 } else { $s }
    $w.Write([byte]$d); $w.Write([byte]$d); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([UInt16]1); $w.Write([UInt16]32); $w.Write([UInt32]$pngs[$i].Length); $w.Write([UInt32]$off)
    $off += $pngs[$i].Length
}
foreach ($p in $pngs) { $w.Write($p) }
$w.Close()
# 목록 페이지용 PNG (icon.png)
$bm = Draw 256; $bm.Save((Join-Path (Split-Path $Out) 'icon.png')); $bm.Dispose()


