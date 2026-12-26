param([string]$NotificationPng = '')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Add-Type -AssemblyName System.Drawing
# Convert the cleaned, user-supplied PNG into a multi-resolution ICO. No network/runtime dependency.
$source = [Drawing.Image]::FromFile((Join-Path $root 'assets/asana.png'))
$frames = [Collections.Generic.List[byte[]]]::new()
$sizes = @(16,24,32,48,64,128,256)
try {
    foreach ($size in $sizes) {
        $bitmap = [Drawing.Bitmap]::new($size, $size, [Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $graphics = [Drawing.Graphics]::FromImage($bitmap)
        $stream = [IO.MemoryStream]::new()
        try {
            $graphics.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
            $graphics.PixelOffsetMode = [Drawing.Drawing2D.PixelOffsetMode]::HighQuality
            $graphics.Clear([Drawing.Color]::Transparent)
            $graphics.DrawImage($source, [Drawing.Rectangle]::new(0,0,$size,$size))
            $bitmap.Save($stream, [Drawing.Imaging.ImageFormat]::Png)
            $frames.Add($stream.ToArray())
            if ($NotificationPng -and $size -eq 128) {
                # Windows may invert single-colour notification icons. Keep light and
                # dark pixels in the empty margin even when reduced to 16px. The ICO
                # above is already encoded, so only the notification PNG is affected.
                $margin = 8
                $light = [Drawing.Color]::FromArgb(2,255,255,255)
                $dark = [Drawing.Color]::FromArgb(2,0,0,0)
                for ($y = 0; $y -lt $size; $y++) {
                    $tone = if ($y -lt $size / 2) { $light } else { $dark }
                    for ($x = 0; $x -lt $size; $x++) {
                        if ($x -ge $margin -and $x -lt ($size - $margin) -and
                            $y -ge $margin -and $y -lt ($size - $margin)) { continue }
                        if ($bitmap.GetPixel($x,$y).A -eq 0) { $bitmap.SetPixel($x,$y,$tone) }
                    }
                }
                $bitmap.Save($NotificationPng, [Drawing.Imaging.ImageFormat]::Png)
            }
        } finally { $graphics.Dispose(); $bitmap.Dispose(); $stream.Dispose() }
    }
} finally { $source.Dispose() }
$file = [IO.File]::Create((Join-Path $root 'assets/asana.ico'))
$writer = [IO.BinaryWriter]::new($file)
try {
    $writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $dimension = if ($sizes[$i] -eq 256) { 0 } else { $sizes[$i] }
        $writer.Write([byte]$dimension); $writer.Write([byte]$dimension)
        $writer.Write([byte]0); $writer.Write([byte]0)
        $writer.Write([uint16]1); $writer.Write([uint16]32)
        $writer.Write([uint32]$frames[$i].Length); $writer.Write([uint32]$offset)
        $offset += $frames[$i].Length
    }
    foreach ($frame in $frames) { $writer.Write($frame) }
} finally { $writer.Dispose(); $file.Dispose() }
Write-Host '7サイズのアイコンを生成しました。'
