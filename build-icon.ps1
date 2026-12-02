# Build a multi-size .ico (classic DIB format) from the desktop PNG.
Add-Type -AssemblyName System.Drawing
$src = Get-ChildItem (Join-Path $env:USERPROFILE 'Desktop') -Filter 'adobe*.png' |
       Sort-Object Length -Descending | Select-Object -First 1 -ExpandProperty FullName
$out = 'C:\Users\34272\ai_manager_workspace\adobetool\app.ico'
$sizes = @(16, 24, 32, 48, 64, 128, 256)
Write-Host "source: $src"
$img = [System.Drawing.Image]::FromFile($src)
$dibs = New-Object System.Collections.ArrayList

foreach($s in $sizes){
    $bmp = New-Object System.Drawing.Bitmap($s, $s, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)
    $g.DrawImage($img, 0, 0, $s, $s)
    $g.Dispose()

    $rect = New-Object System.Drawing.Rectangle(0, 0, $s, $s)
    $data = $bmp.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::ReadOnly, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $stride = $data.Stride
    $pix = New-Object byte[] ($stride * $s)
    [System.Runtime.InteropServices.Marshal]::Copy($data.Scan0, $pix, 0, $pix.Length)
    $bmp.UnlockBits($data)
    $bmp.Dispose()

    $maskRow = [int]([math]::Ceiling($s / 32.0) * 4)
    $dibLen = 40 + ($s * $s * 4) + ($maskRow * $s)
    $dib = New-Object byte[] $dibLen
    [System.BitConverter]::GetBytes([int]40).CopyTo($dib, 0)
    [System.BitConverter]::GetBytes([int]$s).CopyTo($dib, 4)
    [System.BitConverter]::GetBytes([int]($s * 2)).CopyTo($dib, 8)
    [System.BitConverter]::GetBytes([int16]1).CopyTo($dib, 12)
    [System.BitConverter]::GetBytes([int16]32).CopyTo($dib, 14)
    [System.BitConverter]::GetBytes([int]0).CopyTo($dib, 16)
    [System.BitConverter]::GetBytes([int]($s * $s * 4)).CopyTo($dib, 20)
    $pos = 40
    for($y = $s - 1; $y -ge 0; $y--){
        [System.Array]::Copy($pix, $y * $stride, $dib, $pos, $s * 4)
        $pos += $s * 4
    }
    $null = $dibs.Add(@{ Size = $s; Data = $dib })
}
$img.Dispose()

$count = $dibs.Count
$total = 6 + 16 * $count
foreach($d in $dibs){ $total += $d.Data.Length }
$file = New-Object byte[] $total

[System.BitConverter]::GetBytes([int16]0).CopyTo($file, 0)
[System.BitConverter]::GetBytes([int16]1).CopyTo($file, 2)
[System.BitConverter]::GetBytes([int16]$count).CopyTo($file, 4)

$offset = 6 + 16 * $count
$entryPos = 6
foreach($d in $dibs){
    $s = $d.Size
    $dim = $s
    if($s -ge 256){ $dim = 0 }
    $file[$entryPos] = [byte]$dim
    $file[$entryPos + 1] = [byte]$dim
    $file[$entryPos + 2] = 0
    $file[$entryPos + 3] = 0
    [System.BitConverter]::GetBytes([int16]1).CopyTo($file, $entryPos + 4)
    [System.BitConverter]::GetBytes([int16]32).CopyTo($file, $entryPos + 6)
    [System.BitConverter]::GetBytes([int32]$d.Data.Length).CopyTo($file, $entryPos + 8)
    [System.BitConverter]::GetBytes([int32]$offset).CopyTo($file, $entryPos + 12)
    [System.Array]::Copy($d.Data, 0, $file, $offset, $d.Data.Length)
    $offset += $d.Data.Length
    $entryPos += 16
}

[System.IO.File]::WriteAllBytes($out, $file)
Write-Host ("wrote {0} bytes, {1} sizes" -f $file.Length, $count)
