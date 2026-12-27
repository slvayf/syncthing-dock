# Generates SyncthingDock app icons (multi-size ICO, PNG previews).
# Run with Windows PowerShell 5.1:  powershell -NoProfile -ExecutionPolicy Bypass -File tools\make-icon.ps1
param([string]$RepoRoot)

Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName PresentationCore
Add-Type -AssemblyName WindowsBase

$root = if ($RepoRoot) { $RepoRoot } else { Split-Path -Parent $PSScriptRoot }
$assets = Join-Path $root 'src\SyncthingDock\Assets'
New-Item -ItemType Directory -Force -Path $assets | Out-Null

# The badge uses the same Phosphor Bold rescan glyph as the UI button (Icon.ArrowsClockwise).
$stylesPath = Join-Path $root 'src\SyncthingDock\Themes\Styles.xaml'
$stylesText = Get-Content -LiteralPath $stylesPath -Raw -Encoding UTF8
$glyphMatch = [regex]::Match($stylesText, '<Geometry x:Key="Icon\.ArrowsClockwise">([^<]+)</Geometry>')
if (-not $glyphMatch.Success) { throw 'Icon.ArrowsClockwise not found in Styles.xaml' }
$glyphGeometry = [System.Windows.Media.Geometry]::Parse($glyphMatch.Groups[1].Value.Trim())
$flatGlyph = $glyphGeometry.GetFlattenedPathGeometry(0.05, [System.Windows.Media.ToleranceType]::Absolute)
$syncGlyphPath = New-Object System.Drawing.Drawing2D.GraphicsPath
if ($flatGlyph.FillRule -eq [System.Windows.Media.FillRule]::Nonzero) {
    $syncGlyphPath.FillMode = [System.Drawing.Drawing2D.FillMode]::Winding
} else {
    $syncGlyphPath.FillMode = [System.Drawing.Drawing2D.FillMode]::Alternate
}
foreach ($fig in $flatGlyph.Figures) {
    $points = New-Object System.Collections.Generic.List[System.Drawing.PointF]
    $points.Add([System.Drawing.PointF]::new([single]$fig.StartPoint.X, [single]$fig.StartPoint.Y))
    foreach ($seg in $fig.Segments) {
        if ($seg -is [System.Windows.Media.PolyLineSegment]) {
            foreach ($p in $seg.Points) {
                $points.Add([System.Drawing.PointF]::new([single]$p.X, [single]$p.Y))
            }
        } elseif ($seg -is [System.Windows.Media.LineSegment]) {
            $points.Add([System.Drawing.PointF]::new([single]$seg.Point.X, [single]$seg.Point.Y))
        }
    }
    if ($points.Count -ge 3) { $syncGlyphPath.AddPolygon($points.ToArray()) }
}

function New-IconBitmap([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.Clear([System.Drawing.Color]::Transparent)

    $r = [single]($size * 0.235)
    $d = $r * 2
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc(0, 0, $d, $d, 180, 90)
    $path.AddArc($size - $d, 0, $d, $d, 270, 90)
    $path.AddArc($size - $d, $size - $d, $d, $d, 0, 90)
    $path.AddArc(0, $size - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    $rect = New-Object System.Drawing.RectangleF(0, 0, $size, $size)
    $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush($rect, [System.Drawing.Color]::FromArgb(14, 165, 233), [System.Drawing.Color]::FromArgb(99, 102, 241), 45)
    $g.FillPath($brush, $path)

    # soft top highlight
    $hl = New-Object System.Drawing.Drawing2D.LinearGradientBrush($rect, [System.Drawing.Color]::FromArgb(46, 255, 255, 255), [System.Drawing.Color]::FromArgb(0, 255, 255, 255), 90)
    $g.FillPath($hl, $path)

    # Phosphor Bold arrows-clockwise (Icon.ArrowsClockwise), scaled to fit inside the badge.
    $glyphScale = ($size * 0.55) / 200.0
    $g.TranslateTransform([single]($size / 2.0), [single]($size / 2.0))
    $g.TranslateTransform([single](-128.0 * $glyphScale), [single](-128.0 * $glyphScale))
    $g.ScaleTransform([single]$glyphScale, [single]$glyphScale)
    $g.FillPath([System.Drawing.Brushes]::White, $syncGlyphPath)
    $g.ResetTransform()

    $g.Dispose()
    return $bmp
}

$sizes = 16, 20, 24, 32, 48, 64, 128, 256
$blobs = @()
foreach ($s in $sizes) {
    $bmp = New-IconBitmap $s
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $blobs += ,$ms.ToArray()
    if ($s -eq 256) { $bmp.Save((Join-Path $assets 'logo.png'), [System.Drawing.Imaging.ImageFormat]::Png) }
    if ($s -eq 64) { $bmp.Save((Join-Path $assets 'logo64.png'), [System.Drawing.Imaging.ImageFormat]::Png) }
    $bmp.Dispose()
    $ms.Dispose()
}

# ---- write ICO (PNG-compressed entries) ----
$ico = New-Object System.IO.MemoryStream
$bw = New-Object System.IO.BinaryWriter($ico)
$bw.Write([uint16]0)
$bw.Write([uint16]1)
$bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]
    $w = if ($s -ge 256) { [byte]0 } else { [byte]$s }
    $bw.Write($w); $bw.Write($w)
    $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([uint16]1); $bw.Write([uint16]32)
    $bw.Write([uint32]$blobs[$i].Length)
    $bw.Write([uint32]$offset)
    $offset += $blobs[$i].Length
}
foreach ($b in $blobs) { $bw.Write($b) }
$bw.Flush()
[System.IO.File]::WriteAllBytes((Join-Path $assets 'app.ico'), $ico.ToArray())
$bw.Dispose(); $ico.Dispose()

Write-Output "icons written to $assets"
Get-ChildItem $assets | Select-Object Name, Length
