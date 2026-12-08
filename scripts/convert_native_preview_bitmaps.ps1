param([Parameter(Mandatory=$true)][string]$Directory)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
# Lossless encoding only; the pixels are native Inno PrintWindow renders.
Get-ChildItem -LiteralPath $Directory -Filter '*.bmp' -File | ForEach-Object {
    $image = [System.Drawing.Bitmap]::FromFile($_.FullName)
    try {
        $target = [IO.Path]::ChangeExtension($_.FullName, '.png')
        $image.Save($target, [System.Drawing.Imaging.ImageFormat]::Png)
    } finally { $image.Dispose() }
}
