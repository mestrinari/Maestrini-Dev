param(
    [string]$SourcePath = (Join-Path $PSScriptRoot '../../assets/Cantando.png'),
    [string]$DestinationPath = (Join-Path $PSScriptRoot '../../assets/Cantando.ico')
)

# Format conversion for the Windows file association; preserves the supplied artwork and aspect ratio.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore
Add-Type -AssemblyName WindowsBase
$source = [IO.Path]::GetFullPath($SourcePath)
$destination = [IO.Path]::GetFullPath($DestinationPath)
$stream = [IO.File]::OpenRead($source)
try {
    $decoder = [Windows.Media.Imaging.BitmapDecoder]::Create($stream,
        [Windows.Media.Imaging.BitmapCreateOptions]::PreservePixelFormat,
        [Windows.Media.Imaging.BitmapCacheOption]::OnLoad)
    $image = $decoder.Frames[0]
    $image.Freeze()
} finally { $stream.Dispose() }

$sizes = @(16, 24, 32, 48, 64, 128, 256)
$frames = [Collections.Generic.List[byte[]]]::new()
foreach ($size in $sizes) {
    $scale = [Math]::Min($size / [double]$image.PixelWidth, $size / [double]$image.PixelHeight)
    $width = $image.PixelWidth * $scale
    $height = $image.PixelHeight * $scale
    $visual = [Windows.Media.DrawingVisual]::new()
    $context = $visual.RenderOpen()
    try {
        $context.DrawImage($image, [Windows.Rect]::new(($size - $width) / 2, ($size - $height) / 2, $width, $height))
    } finally { $context.Close() }
    $bitmap = [Windows.Media.Imaging.RenderTargetBitmap]::new($size, $size, 96, 96, [Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    $encoder = [Windows.Media.Imaging.PngBitmapEncoder]::new()
    $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $buffer = [IO.MemoryStream]::new()
    try { $encoder.Save($buffer); $frames.Add($buffer.ToArray()) } finally { $buffer.Dispose() }
}

$output = [IO.File]::Open($destination, [IO.FileMode]::Create, [IO.FileAccess]::Write)
$writer = [IO.BinaryWriter]::new($output)
try {
    $writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    for ($index = 0; $index -lt $sizes.Count; $index++) {
        $dimension = $sizes[$index]
        if ($dimension -eq 256) { $dimension = 0 }
        $writer.Write([byte]$dimension); $writer.Write([byte]$dimension)
        $writer.Write([byte]0); $writer.Write([byte]0)
        $writer.Write([uint16]1); $writer.Write([uint16]32)
        $writer.Write([uint32]$frames[$index].Length); $writer.Write([uint32]$offset)
        $offset += $frames[$index].Length
    }
    foreach ($frame in $frames) { $writer.Write([byte[]]$frame) }
} finally { $writer.Dispose(); $output.Dispose() }
[pscustomobject]@{ Source = $source; Destination = $destination; Sizes = ($sizes -join ', '); Bytes = (Get-Item -LiteralPath $destination).Length }
