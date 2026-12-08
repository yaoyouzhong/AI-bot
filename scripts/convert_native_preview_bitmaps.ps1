param([Parameter(Mandatory=$true)][string]$Directory)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
# Lossless encoding only; the pixels are native Inno WM_PRINT client-area renders.
Get-ChildItem -LiteralPath $Directory -Filter '*.bmp' -File | ForEach-Object {
    $image = [System.Drawing.Bitmap]::FromFile($_.FullName)
    try {
        $colors = [Collections.Generic.HashSet[int]]::new()
        for ($y = 0; $y -lt $image.Height; $y += 3) {
            for ($x = 0; $x -lt $image.Width; $x += 3) {
                [void]$colors.Add($image.GetPixel($x, $y).ToArgb())
            }
        }
        if ($colors.Count -lt 16) { throw "Native preview is blank: $($_.Name)" }
        $target = [IO.Path]::ChangeExtension($_.FullName, '.png')
        $image.Save($target, [System.Drawing.Imaging.ImageFormat]::Png)
    } finally { $image.Dispose() }
}
