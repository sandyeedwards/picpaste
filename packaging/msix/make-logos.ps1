# Makes the MSIX logo images (packaging\msix\Assets\*.png) from assets\PicPaste.ico.
# Run again only if the icon changes:  powershell -ExecutionPolicy Bypass -File packaging\msix\make-logos.ps1
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore, WindowsBase

$root = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$icoPath = Join-Path $root 'assets\PicPaste.ico'
$outDir = Join-Path $PSScriptRoot 'Assets'
New-Item -ItemType Directory -Path $outDir -Force | Out-Null

# The largest image in the .ico gives the sharpest result when scaled down.
$stream = [System.IO.File]::OpenRead($icoPath)
$decoder = New-Object System.Windows.Media.Imaging.IconBitmapDecoder($stream,
    [System.Windows.Media.Imaging.BitmapCreateOptions]::PreservePixelFormat,
    [System.Windows.Media.Imaging.BitmapCacheOption]::OnLoad)
$stream.Dispose()
$source = $decoder.Frames | Sort-Object PixelWidth -Descending | Select-Object -First 1

$sizes = [ordered]@{
    'Square150x150Logo.png' = 150
    'Square44x44Logo.png'   = 44
    'StoreLogo.png'         = 50
}
foreach ($name in $sizes.Keys) {
    $size = $sizes[$name]
    $visual = New-Object System.Windows.Media.DrawingVisual
    [System.Windows.Media.RenderOptions]::SetBitmapScalingMode($visual, [System.Windows.Media.BitmapScalingMode]::HighQuality)
    $dc = $visual.RenderOpen()
    $dc.DrawImage($source, (New-Object System.Windows.Rect(0, 0, $size, $size)))
    $dc.Close()
    $bitmap = New-Object System.Windows.Media.Imaging.RenderTargetBitmap($size, $size, 96, 96, [System.Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    $encoder = New-Object System.Windows.Media.Imaging.PngBitmapEncoder
    $encoder.Frames.Add([System.Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $out = [System.IO.File]::Create((Join-Path $outDir $name))
    $encoder.Save($out)
    $out.Dispose()
    Write-Host "  $name ($size px, from the $($source.PixelWidth) px icon image)"
}
