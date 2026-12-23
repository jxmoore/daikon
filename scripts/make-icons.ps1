# Draws the Daikon icon as vectors and writes the .ico and the browser extension's .png files.
# Run with Windows PowerShell from any folder: the results are committed, so a build does not need this.
Add-Type -AssemblyName PresentationCore, WindowsBase
$root = Split-Path $PSScriptRoot -Parent
$assets = Join-Path $root 'src\Daikon\Assets'
$ext = Join-Path $root 'extension\icons'
New-Item -ItemType Directory -Force $assets, $ext | Out-Null

function New-Brush([string]$from, [string]$to) {
    $a = [Windows.Media.ColorConverter]::ConvertFromString($from)
    $b = [Windows.Media.ColorConverter]::ConvertFromString($to)
    New-Object Windows.Media.LinearGradientBrush $a, $b, 60
}

function Get-IconPng([int]$size) {
    $visual = New-Object Windows.Media.DrawingVisual
    $dc = $visual.RenderOpen()
    $dc.PushTransform((New-Object Windows.Media.ScaleTransform ($size / 64), ($size / 64)))

    $dc.DrawRoundedRectangle((New-Brush '#22A565' '#0B6B4F'), $null, (New-Object Windows.Rect 1, 1, 62, 62), 15, 15)

    # The radish hangs from the top right to the bottom left.
    $dc.PushTransform((New-Object Windows.Media.RotateTransform 40, 32, 32))
    $leaf = New-Brush '#D5F57A' '#93D945'
    foreach ($d in 'M32,20 C22,17 18,8 21,0 C29,3 33,11 32,20 Z', 'M32,20 C42,17 46,8 43,0 C35,3 31,11 32,20 Z', 'M32,20 C27,12 28,2 32,-4 C36,2 37,12 32,20 Z') {
        $dc.DrawGeometry($leaf, $null, [Windows.Media.Geometry]::Parse($d))
    }
    $body = [Windows.Media.Geometry]::Parse('M32,17 C41,17 44,22 43,30 C42,42 37,55 32,64 C27,55 22,42 21,30 C20,22 23,17 32,17 Z')
    $dc.DrawGeometry((New-Brush '#FFFFFF' '#E3EFE6'), $null, $body)
    if ($size -ge 32) {
        $pen = New-Object Windows.Media.Pen (New-Object Windows.Media.SolidColorBrush ([Windows.Media.ColorConverter]::ConvertFromString('#A9C9B4'))), 1.8
        $pen.StartLineCap = 'Round'; $pen.EndLineCap = 'Round'
        foreach ($d in 'M23.5,31 L29,32', 'M41,37 L36.5,38', 'M27,45 L31,45.6') {
            $dc.DrawGeometry($null, $pen, [Windows.Media.Geometry]::Parse($d))
        }
    }
    $dc.Pop(); $dc.Pop(); $dc.Close()

    $bitmap = New-Object Windows.Media.Imaging.RenderTargetBitmap $size, $size, 96, 96, ([Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    $encoder = New-Object Windows.Media.Imaging.PngBitmapEncoder
    $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $stream = New-Object IO.MemoryStream
    $encoder.Save($stream)
    , $stream.ToArray()
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 256
$images = @{}
foreach ($s in $sizes) { $images[$s] = Get-IconPng $s }

$out = New-Object IO.MemoryStream
$w = New-Object IO.BinaryWriter $out
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
foreach ($s in $sizes) {
    $w.Write([byte]($s % 256)); $w.Write([byte]($s % 256)); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$images[$s].Length); $w.Write([uint32]$offset)
    $offset += $images[$s].Length
}
foreach ($s in $sizes) { $w.Write([byte[]]$images[$s]) }
[IO.File]::WriteAllBytes((Join-Path $assets 'daikon.ico'), $out.ToArray())
[IO.File]::WriteAllBytes((Join-Path $assets 'daikon.png'), $images[256])
foreach ($s in 16, 32, 48, 128) { [IO.File]::WriteAllBytes((Join-Path $ext "$s.png"), (Get-IconPng $s)) }
