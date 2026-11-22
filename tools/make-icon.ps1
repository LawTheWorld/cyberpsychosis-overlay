# Generates assets/cyberpsychosis.ico (original artwork, drawn procedurally).
# Usage: powershell -ExecutionPolicy Bypass -File tools/make-icon.ps1
param([string]$Out = (Join-Path $PSScriptRoot '..\assets\cyberpsychosis.ico'))
Add-Type -AssemblyName System.Drawing

function New-Frame([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)
    $c = [single]($s * 0.22)
    $pts = @(
        (New-Object System.Drawing.PointF ($c), 0),
        (New-Object System.Drawing.PointF ($s - 1), 0),
        (New-Object System.Drawing.PointF ($s - 1), ($s - 1 - $c)),
        (New-Object System.Drawing.PointF ($s - 1 - $c), ($s - 1)),
        (New-Object System.Drawing.PointF 0, ($s - 1)),
        (New-Object System.Drawing.PointF 0, $c))
    $g.FillPolygon((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 10, 8, 12))), $pts)
    $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 255, 42, 77)), ([single][Math]::Max(1, $s / 16))
    $g.DrawPolygon($pen, $pts)
    # Glitched "C": cyan ghost offset behind a crimson arc.
    $w = [single]([Math]::Max(1.5, $s / 7))
    $r = New-Object System.Drawing.RectangleF ($s * 0.27), ($s * 0.27), ($s * 0.46), ($s * 0.46)
    $cyan = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(220, 41, 243, 255)), $w
    $red = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 255, 42, 77)), $w
    $g.DrawArc($cyan, ($r.X - $s * 0.04), $r.Y, $r.Width, $r.Height, 50, 260)
    $g.DrawArc($red, $r.X, $r.Y, $r.Width, $r.Height, 50, 260)
    # Tear slice.
    if ($s -ge 32) {
        $g.FillRectangle((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 41, 243, 255))), ($s * 0.55), ($s * 0.47), ($s * 0.3), [single][Math]::Max(1, $s / 24))
    }
    $g.Dispose()
    return $bmp
}

$sizes = 16, 24, 32, 48, 64, 128, 256
$pngs = foreach ($s in $sizes) {
    $b = New-Frame $s
    $ms = New-Object System.IO.MemoryStream
    $b.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $b.Dispose()
    , $ms.ToArray()
}
$dir = Split-Path $Out
if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Force $dir | Out-Null }
$fs = [System.IO.File]::Create($Out)
$bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $d = $pngs[$i]
    $bw.Write([byte]($(if ($s -ge 256) { 0 } else { $s }))); $bw.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
    $bw.Write([byte]0); $bw.Write([byte]0); $bw.Write([uint16]1); $bw.Write([uint16]32)
    $bw.Write([uint32]$d.Length); $bw.Write([uint32]$offset)
    $offset += $d.Length
}
foreach ($d in $pngs) { $bw.Write($d) }
$bw.Close()
Write-Host "Wrote $Out"
