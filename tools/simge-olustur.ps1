# YBT program simgesi (Revizyon 39): src\Timing.Desktop\Assets\ybt-simge-256.png (kullanıcının verdiği özgün 256x256 görsel,
# DEĞİŞTİRİLMEZ) → src\Timing.Desktop\Assets\YBT.ico (16, 20, 24, 32, 40, 48, 64, 96, 128, 256 px; 32 bit, PNG sıkıştırmalı).
# 256 px kare özgün görselin pikselleriyle birebir aynıdır (yalnızca 24 → 32 bit kap biçimi; betik her pikseli karşılaştırır);
# küçük boyutlar yalnızca yüksek kaliteli küçültmedir (renk / şekil / kırpma yok).
# Kullanım: powershell -ExecutionPolicy Bypass -File .\tools\simge-olustur.ps1
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$assets = Join-Path $PSScriptRoot '..\src\Timing.Desktop\Assets'
$source = Join-Path $assets 'ybt-simge-256.png'
$target = Join-Path $assets 'YBT.ico'
$master = [IO.File]::ReadAllBytes($source)
$img = [System.Drawing.Image]::FromFile((Resolve-Path $source))
if ($img.Width -ne 256 -or $img.Height -ne 256) { throw "Kaynak 256x256 olmalı: $($img.Width)x$($img.Height)" }

$sizes = 16, 20, 24, 32, 40, 48, 64, 96, 128, 256
$frames = @()
foreach ($s in $sizes) {
    if ($s -eq 256) {
        # Özgün PNG 24 bit (RGB, alfa yok); ICO içindeki PNG kareleri 32 bit RGBA olmalı (aksi hâlde Windows / WIC kareyi atlar).
        # Yalnızca kap biçimi değişir: pikseller birebir kopyalanır (alfa 255) ve aşağıda tek tek karşılaştırılır.
        $full = New-Object System.Drawing.Bitmap 256, 256, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $src = New-Object System.Drawing.Bitmap $img
        for ($y = 0; $y -lt 256; $y++) { for ($x = 0; $x -lt 256; $x++) { $full.SetPixel($x, $y, $src.GetPixel($x, $y)) } }
        $ms = New-Object IO.MemoryStream
        $full.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        $ms.Position = 0
        $check = New-Object System.Drawing.Bitmap $ms
        for ($y = 0; $y -lt 256; $y++) { for ($x = 0; $x -lt 256; $x++) {
            if ($check.GetPixel($x, $y).ToArgb() -ne $src.GetPixel($x, $y).ToArgb()) { throw "256 px kare özgün görselden farklı: ($x, $y)" } } }
        $check.Dispose(); $src.Dispose(); $full.Dispose()
        $frames += , $ms.ToArray()
        continue
    }
    $bmp = New-Object System.Drawing.Bitmap $s, $s, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
    $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
    $attr = New-Object System.Drawing.Imaging.ImageAttributes
    $attr.SetWrapMode([System.Drawing.Drawing2D.WrapMode]::TileFlipXY)   # kenarda saydam / açık halka oluşmasın
    $g.DrawImage($img, (New-Object System.Drawing.Rectangle 0, 0, $s, $s), 0, 0, 256, 256, [System.Drawing.GraphicsUnit]::Pixel, $attr)
    $g.Dispose()
    $ms = New-Object IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    $frames += , $ms.ToArray()
}
$img.Dispose()

$out = New-Object IO.MemoryStream
$w = New-Object IO.BinaryWriter $out
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $d = $frames[$i]
    $w.Write([byte]($s % 256)); $w.Write([byte]($s % 256)); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$d.Length); $w.Write([uint32]$offset)
    $offset += $d.Length
}
foreach ($d in $frames) { $w.Write($d) }
$w.Flush()
[IO.File]::WriteAllBytes((Join-Path (Resolve-Path $assets) 'YBT.ico'), $out.ToArray())
"Tamam: $target ($($out.Length) bayt; $($sizes -join ', ') px)"
