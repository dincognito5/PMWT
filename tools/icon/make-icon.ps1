# Draws PMWT's icon (a watch: steel case, strap ends, crown, hands at 10:10 and a green seconds hand) and writes
#   src/TickScope.Desktop/Assets/pmwt.ico   for the exe and the windows (16-256 px, each size drawn on its own)
#   src/TickScope.Desktop/Assets/pmwt.png   256 px, for the Linux menu entry
# Usage (Windows):  powershell -ExecutionPolicy Bypass -File tools\icon\make-icon.ps1
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$assets = Join-Path $root 'src\TickScope.Desktop\Assets'
New-Item -ItemType Directory -Force $assets | Out-Null

function C([string]$hex, [int]$alpha = 255) {
    $v = [Convert]::ToInt32($hex.TrimStart('#'), 16)
    [System.Drawing.Color]::FromArgb($alpha, ($v -shr 16) -band 255, ($v -shr 8) -band 255, $v -band 255)
}

function Draw-Watch([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'; $g.Clear([System.Drawing.Color]::Transparent)
    $s = $size / 256.0
    $small = $size -le 24
    $cx = 124 * $s; $cy = 128 * $s                      # a little left of centre: the crown sits on the right

    # Strap ends above and below the case.
    $strap = New-Object System.Drawing.SolidBrush (C '#3A3F47')
    $sw = 96 * $s
    $g.FillRectangle($strap, [single]($cx - $sw / 2), [single](6 * $s), [single]$sw, [single](70 * $s))
    $g.FillRectangle($strap, [single]($cx - $sw / 2), [single](180 * $s), [single]$sw, [single](70 * $s))
    if (-not $small) {
        $stitch = New-Object System.Drawing.Pen (C '#5A606A'), ([single][math]::Max(1, 3 * $s))
        $stitch.DashPattern = [single[]](3, 2)
        foreach ($x in ($cx - $sw / 2 + 10 * $s), ($cx + $sw / 2 - 10 * $s)) {
            $g.DrawLine($stitch, [single]$x, [single](10 * $s), [single]$x, [single](70 * $s))
            $g.DrawLine($stitch, [single]$x, [single](186 * $s), [single]$x, [single](246 * $s))
        }
    }

    # Crown, on the right at 3 o'clock.
    $crown = New-Object System.Drawing.SolidBrush (C '#9AA3AE')
    $g.FillRectangle($crown, [single]($cx + 94 * $s), [single]($cy - 14 * $s), [single](22 * $s), [single](28 * $s))

    # Case: a steel ring with a light top and a darker bottom, around a dark dial.
    $r = 100 * $s
    $caseRect = New-Object System.Drawing.RectangleF ([single]($cx - $r)), ([single]($cy - $r)), ([single](2 * $r)), ([single](2 * $r))
    $steel = New-Object System.Drawing.Drawing2D.LinearGradientBrush $caseRect, (C '#E4E8ED'), (C '#6B737D'), 60.0
    $g.FillEllipse($steel, $caseRect)
    $ring = [math]::Max(2, 14 * $s)
    $dr = $r - $ring
    $dial = New-Object System.Drawing.SolidBrush (C '#1C1F24')
    $g.FillEllipse($dial, [single]($cx - $dr), [single]($cy - $dr), [single](2 * $dr), [single](2 * $dr))

    # Hour markers: all twelve when there is room, the four main ones on small sizes.
    $marker = New-Object System.Drawing.Pen (C '#E8ECF1'), ([single][math]::Max(1, 7 * $s))
    $marker.StartCap = 'Round'; $marker.EndCap = 'Round'
    $minor = New-Object System.Drawing.Pen (C '#9AA3AE'), ([single][math]::Max(1, 4 * $s))
    foreach ($h in 0..11) {
        $main = $h % 3 -eq 0
        if ($size -le 32 -and -not $main) { continue }
        $a = $h * [math]::PI / 6
        $outer = $dr - 10 * $s; $inner = $outer - $(if ($main) { 22 } else { 13 }) * $s
        $p = if ($main) { $marker } else { $minor }
        $g.DrawLine($p, [single]($cx + $inner * [math]::Sin($a)), [single]($cy - $inner * [math]::Cos($a)),
            [single]($cx + $outer * [math]::Sin($a)), [single]($cy - $outer * [math]::Cos($a)))
    }

    # Hands at 10:10, and a green seconds hand (the colour PMWT gives good readings).
    function Hand($pen, [double]$angleDeg, [double]$length, [double]$tail = 0) {
        $a = $angleDeg * [math]::PI / 180
        $g.DrawLine($pen, [single]($cx - $tail * [math]::Sin($a)), [single]($cy + $tail * [math]::Cos($a)),
            [single]($cx + $length * [math]::Sin($a)), [single]($cy - $length * [math]::Cos($a)))
    }
    $hand = New-Object System.Drawing.Pen (C '#F4F6F8'), ([single][math]::Max(1.5, 12 * $s)); $hand.StartCap = 'Round'; $hand.EndCap = 'Round'
    Hand $hand 305 (48 * $s)
    $hand.Width = [single][math]::Max(1.5, 9 * $s)
    Hand $hand 60 (68 * $s)
    $second = New-Object System.Drawing.Pen (C '#4ADE80'), ([single][math]::Max(1, 4.5 * $s)); $second.StartCap = 'Round'; $second.EndCap = 'Round'
    Hand $second 168 (72 * $s) (18 * $s)
    $hub = New-Object System.Drawing.SolidBrush (C '#4ADE80')
    $hr = [math]::Max(1.2, 8 * $s)
    $g.FillEllipse($hub, [single]($cx - $hr), [single]($cy - $hr), [single](2 * $hr), [single](2 * $hr))

    $g.Dispose()
    $bmp
}

# .ico with PNG images (Windows Vista and later read these at every size).
$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$pngs = foreach ($size in $sizes) {
    $bmp = Draw-Watch $size
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    if ($size -eq 256) { $bmp.Save((Join-Path $assets 'pmwt.png'), [System.Drawing.Imaging.ImageFormat]::Png) }
    $bmp.Dispose()
    , $ms.ToArray()
}
$ico = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter $ico
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $d = if ($sizes[$i] -ge 256) { 0 } else { $sizes[$i] }
    $w.Write([byte]$d); $w.Write([byte]$d); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$pngs[$i].Length); $w.Write([uint32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $w.Write($p) }
$w.Flush()
[System.IO.File]::WriteAllBytes((Join-Path $assets 'pmwt.ico'), $ico.ToArray())
"wrote $(Join-Path $assets 'pmwt.ico') ($($sizes -join ', ') px) and pmwt.png"
