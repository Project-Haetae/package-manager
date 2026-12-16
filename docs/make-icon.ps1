# Draws the app icon (src/App/Assets/haetae.ico) from the Haetae figure in docs/logo.svg.
# Usage: pwsh docs/make-icon.ps1   (Windows: uses GDI+ from System.Drawing)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$root = Split-Path $PSScriptRoot -Parent
$svg = Get-Content -Raw (Join-Path $PSScriptRoot 'logo.svg')
$paths = [regex]::Matches($svg, '<path d="([^"]+)"') | ForEach-Object { $_.Groups[1].Value }

# the figure's own box (in its 100-unit drawing), to center it
$minX = 16; $maxX = 94; $minY = 7; $maxY = 90

function Draw([int]$size) {
    $bmp = New-Object Drawing.Bitmap $size, $size, ([Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'; $g.Clear([Drawing.Color]::Transparent)
    # rounded square in the app's background colour
    $r = $size * 0.22; $d = $r * 2; $w = $size - 1
    $bg = New-Object Drawing.Drawing2D.GraphicsPath
    $bg.AddArc(0, 0, $d, $d, 180, 90); $bg.AddArc($w - $d, 0, $d, $d, 270, 90)
    $bg.AddArc($w - $d, $w - $d, $d, $d, 0, 90); $bg.AddArc(0, $w - $d, $d, $d, 90, 90); $bg.CloseFigure()
    $g.FillPath((New-Object Drawing.SolidBrush ([Drawing.ColorTranslator]::FromHtml('#262626'))), $bg)
    # the figure, fitted to 76% of the square; thicker lines when small so it stays readable
    $scale = $size * 0.76 / [Math]::Max($maxX - $minX, $maxY - $minY)
    $ox = ($size - ($maxX - $minX) * $scale) / 2 - $minX * $scale
    $oy = ($size - ($maxY - $minY) * $scale) / 2 - $minY * $scale
    $stroke = if ($size -le 16) { 1.6 } elseif ($size -le 24) { 1.9 } elseif ($size -le 32) { 2.3 } else { [Math]::Max(2.5, 4.6 * $scale) }
    $pen = New-Object Drawing.Pen ([Drawing.ColorTranslator]::FromHtml('#E8E8E8')), $stroke
    $pen.StartCap = 'Round'; $pen.EndCap = 'Round'; $pen.LineJoin = 'Round'
    foreach ($p in $paths) {
        $gp = New-Object Drawing.Drawing2D.GraphicsPath
        $t = [regex]::Matches($p, '[MCL]|-?[\d.]+') | ForEach-Object { $_.Value }
        $i = 0; $cx = 0; $cy = 0; $cmd = ''
        function Pt($a, $b) { New-Object Drawing.PointF ([float]($ox + [double]$a * $scale)), ([float]($oy + [double]$b * $scale)) }
        while ($i -lt $t.Count) {
            if ($t[$i] -match '^[MCL]$') { $cmd = $t[$i]; $i++ }
            switch ($cmd) {
                'M' { $cx = $t[$i]; $cy = $t[$i + 1]; $i += 2; $gp.StartFigure() }
                'L' { $gp.AddLine((Pt $cx $cy), (Pt $t[$i] $t[$i + 1])); $cx = $t[$i]; $cy = $t[$i + 1]; $i += 2 }
                'C' { $gp.AddBezier((Pt $cx $cy), (Pt $t[$i] $t[$i + 1]), (Pt $t[$i + 2] $t[$i + 3]), (Pt $t[$i + 4] $t[$i + 5])); $cx = $t[$i + 4]; $cy = $t[$i + 5]; $i += 6 }
            }
        }
        $g.DrawPath($pen, $gp)
    }
    $g.Dispose()
    $ms = New-Object IO.MemoryStream
    $bmp.Save($ms, [Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
    return , $ms.ToArray()
}

# an .ico holding one PNG per size (Windows Vista and later read PNG entries)
$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$pngs = $sizes | ForEach-Object { , (Draw $_) }
$out = New-Object IO.MemoryStream
$bw = New-Object IO.BinaryWriter $out
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($k = 0; $k -lt $sizes.Count; $k++) {
    $s = $sizes[$k]; $len = $pngs[$k].Length
    $bw.Write([byte]($(if ($s -ge 256) { 0 } else { $s }))); $bw.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
    $bw.Write([byte]0); $bw.Write([byte]0); $bw.Write([uint16]1); $bw.Write([uint16]32)
    $bw.Write([uint32]$len); $bw.Write([uint32]$offset); $offset += $len
}
foreach ($p in $pngs) { $bw.Write($p) }
$dir = Join-Path $root 'src/App/Assets'
New-Item -ItemType Directory -Force $dir | Out-Null
[IO.File]::WriteAllBytes((Join-Path $dir 'haetae.ico'), $out.ToArray())
Write-Host "haetae.ico: $($sizes -join ', ') px"
