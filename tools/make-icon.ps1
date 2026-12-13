# Renders the drawing in src\AeroLite.App\Assets\AppIcon.xaml into the app's aerolite.ico and docs\images\icon.png.
# Run it with Windows PowerShell after changing the drawing.

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase

$root = Split-Path -Parent $PSScriptRoot
$drawingFile = Join-Path $root 'src\AeroLite.App\Assets\AppIcon.xaml'
$iconFile = Join-Path $root 'src\AeroLite.App\Assets\aerolite.ico'
$pngFile = Join-Path $root 'docs\images\icon.png'

# The sizes Windows asks for at the usual display scales. Only the largest is stored as PNG: some icon readers,
# such as System.Drawing in .NET Framework, draw PNG frames of other sizes as noise.
$sizes = 16, 20, 24, 30, 32, 36, 40, 48, 60, 64, 72, 80, 96, 128, 256
$largestBitmapSize = 128

$stream = [IO.File]::OpenRead($drawingFile)
try { $image = ([Windows.Markup.XamlReader]::Load($stream))['AppIconImage'] } finally { $stream.Dispose() }

function Render([int]$size) {
    $visual = New-Object Windows.Media.DrawingVisual
    $context = $visual.RenderOpen()
    $context.DrawImage($image, (New-Object Windows.Rect 0, 0, $size, $size))
    $context.Close()
    $bitmap = New-Object Windows.Media.Imaging.RenderTargetBitmap $size, $size, 96, 96, ([Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    # Icons store straight alpha; the renderer produces premultiplied alpha.
    New-Object Windows.Media.Imaging.FormatConvertedBitmap $bitmap, ([Windows.Media.PixelFormats]::Bgra32), $null, 0
}

function PngBytes($source) {
    $encoder = New-Object Windows.Media.Imaging.PngBitmapEncoder
    $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($source))
    $memory = New-Object IO.MemoryStream
    $encoder.Save($memory)
    $memory.ToArray()
}

# A 32-bit bitmap as stored in an icon: the header gives twice the height, rows run bottom up,
# and an empty one-bit mask follows, since the alpha channel already holds the shape.
function BitmapBytes($source, [int]$size) {
    $stride = $size * 4
    $pixels = New-Object byte[] ($stride * $size)
    $source.CopyPixels($pixels, $stride, 0)
    $maskStride = [int][Math]::Ceiling($size / 32.0) * 4

    $memory = New-Object IO.MemoryStream
    $writer = New-Object IO.BinaryWriter $memory
    $writer.Write([int]40)
    $writer.Write([int]$size)
    $writer.Write([int]($size * 2))
    $writer.Write([int16]1)
    $writer.Write([int16]32)
    $writer.Write([int]0)
    $writer.Write([int]($stride * $size + $maskStride * $size))
    $writer.Write([int]0); $writer.Write([int]0); $writer.Write([int]0); $writer.Write([int]0)
    for ($row = $size - 1; $row -ge 0; $row--) { $writer.Write($pixels, $row * $stride, $stride) }
    $writer.Write((New-Object byte[] ($maskStride * $size)))
    $writer.Flush()
    $memory.ToArray()
}

$frames = foreach ($size in $sizes) {
    $bitmap = Render $size
    $bytes = if ($size -le $largestBitmapSize) { BitmapBytes $bitmap $size } else { PngBytes $bitmap }
    [pscustomobject]@{ Size = $size; Bytes = $bytes }
}

$memory = New-Object IO.MemoryStream
$writer = New-Object IO.BinaryWriter $memory
$writer.Write([int16]0)
$writer.Write([int16]1)
$writer.Write([int16]$frames.Count)
$offset = 6 + 16 * $frames.Count
foreach ($frame in $frames) {
    $side = if ($frame.Size -ge 256) { 0 } else { $frame.Size }
    $writer.Write([byte]$side)
    $writer.Write([byte]$side)
    $writer.Write([byte]0)
    $writer.Write([byte]0)
    $writer.Write([int16]1)
    $writer.Write([int16]32)
    $writer.Write([int]$frame.Bytes.Length)
    $writer.Write([int]$offset)
    $offset += $frame.Bytes.Length
}
foreach ($frame in $frames) { $writer.Write([byte[]]$frame.Bytes) }
$writer.Flush()
[IO.File]::WriteAllBytes($iconFile, $memory.ToArray())
[IO.File]::WriteAllBytes($pngFile, (PngBytes (Render 256)))

"{0} ({1} sizes, {2:N0} bytes)" -f $iconFile, $frames.Count, $memory.Length
$pngFile
