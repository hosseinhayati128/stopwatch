param([string]$ResourceDir)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$target = New-Item -ItemType Directory -Path "$ResourceDir\drawable-nodpi"
# Package only the two map textures and the Skull cell from PirateArtwork.RenderPart.
function Export-NikaResource($source, $name, $width, $height) {
    $image = [Drawing.Image]::FromFile("$PSScriptRoot\..\StopwatchOverlay.Desktop\Assets\$source")
    $bitmap = [Drawing.Bitmap]::new($width,$height)
    $graphics = [Drawing.Graphics]::FromImage($bitmap)
    try {
        $graphics.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $graphics.PixelOffsetMode = [Drawing.Drawing2D.PixelOffsetMode]::Half
        $rect = [Drawing.Rectangle]::new(0,0,$width,$height)
        if ($name -eq 'skull') {
            $graphics.DrawImage($image,$rect,[int]($image.Width/4),[int]($image.Height/2),
                [int]($image.Width/4),[int]($image.Height/2),[Drawing.GraphicsUnit]::Pixel)
            $bitmap.Save("$($target.FullName)\$name.png",[Drawing.Imaging.ImageFormat]::Png)
        } else {
            $graphics.DrawImage($image,$rect)
            $bitmap.Save("$($target.FullName)\$name.jpg",[Drawing.Imaging.ImageFormat]::Jpeg)
        }
    } finally {
        $graphics.Dispose()
        $bitmap.Dispose()
        $image.Dispose()
    }
}
Export-NikaResource 'Todo\navigator-parchment.png' parchment 360 480
Export-NikaResource 'Todo\header-map.png' chart 360 120
Export-NikaResource 'Pirate\icons.png' skull 96 96
