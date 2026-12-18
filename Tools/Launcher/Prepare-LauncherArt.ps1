param(
    [Parameter(Mandatory)] [string]$SourceDirectory,
    [Parameter(Mandatory)] [string]$OutputDirectory
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$backgrounds = @(Get-ChildItem -LiteralPath $SourceDirectory -File -Filter '*.png')
if ($backgrounds.Count -eq 0) { throw 'No launcher backgrounds were found.' }

[void][IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory))
$jpeg = [Drawing.Imaging.ImageCodecInfo]::GetImageEncoders() |
    Where-Object MimeType -eq 'image/jpeg' | Select-Object -First 1
$settings = [Drawing.Imaging.EncoderParameters]::new(1)
$settings.Param[0] = [Drawing.Imaging.EncoderParameter]::new([Drawing.Imaging.Encoder]::Quality, [long]90)

try {
    foreach ($background in $backgrounds) {
        $image = [Drawing.Image]::FromFile($background.FullName)
        try {
            $width = [Math]::Min(1920, $image.Width)
            $height = [int][Math]::Round($image.Height * $width / $image.Width)
            $copy = [Drawing.Bitmap]::new($width, $height, [Drawing.Imaging.PixelFormat]::Format24bppRgb)
            try {
                $graphics = [Drawing.Graphics]::FromImage($copy)
                try {
                    $graphics.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
                    $graphics.DrawImage($image, 0, 0, $width, $height)
                }
                finally { $graphics.Dispose() }

                $destination = Join-Path $OutputDirectory ($background.BaseName + '.jpg')
                $copy.Save([IO.Path]::GetFullPath($destination), $jpeg, $settings)
            }
            finally { $copy.Dispose() }
        }
        finally { $image.Dispose() }
    }
}
finally { $settings.Dispose() }
