# Renders assets/app-icon.svg and assets/app-icon-small.svg with headless Edge and packs src/CalendarPadding/Assets/app.ico and app-256.png.
param(
    [string]$Edge = 'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe',
    [string]$Work = (Join-Path $env:TEMP 'calendar-padding-icons')
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $root 'src\CalendarPadding\Assets'
$smallSizes = 16, 20, 24
$sizes = 16, 20, 24, 32, 40, 48, 64, 256
New-Item -ItemType Directory -Force $Work, $out | Out-Null
$edgeProfile = Join-Path $Work 'profile'
$pngs = @{}
foreach ($size in $sizes) {
    $svg = if ($smallSizes -contains $size) { 'app-icon-small.svg' } else { 'app-icon.svg' }
    $png = Join-Path $Work "icon-$size.png"
    Remove-Item $png -ErrorAction SilentlyContinue
    $page = Join-Path $Work "icon-$size.html"
    $svgUri = ([System.Uri](Join-Path $root "assets\$svg")).AbsoluteUri
    Set-Content -Path $page -Encoding utf8 -Value "<!DOCTYPE html><html><body style=`"margin:0;background:transparent;overflow:hidden`"><img src=`"$svgUri`" width=`"$size`" height=`"$size`" style=`"display:block`"></body></html>"
    $pageUri = ([System.Uri]$page).AbsoluteUri
    $edgeArgs = @('--headless=new', '--disable-gpu', '--hide-scrollbars', '--force-device-scale-factor=1', "--user-data-dir=$edgeProfile", '--default-background-color=00000000', "--window-size=$size,$size", "--screenshot=$png", $pageUri)
    $process = Start-Process -FilePath $Edge -ArgumentList $edgeArgs -PassThru -WindowStyle Hidden
    $deadline = (Get-Date).AddSeconds(30)
    while (-not (Test-Path $png) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 200 }
    if (-not (Test-Path $png)) { throw "No render for $size" }
    Start-Sleep -Milliseconds 500
    Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue
    $pngs[$size] = [System.IO.File]::ReadAllBytes($png)
}
Copy-Item (Join-Path $Work 'icon-256.png') (Join-Path $out 'app-256.png') -Force
$stream = New-Object System.IO.MemoryStream
$writer = New-Object System.IO.BinaryWriter($stream)
$writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
foreach ($size in $sizes) {
    $dim = if ($size -ge 256) { 0 } else { $size }
    $writer.Write([byte]$dim); $writer.Write([byte]$dim); $writer.Write([byte]0); $writer.Write([byte]0)
    $writer.Write([uint16]1); $writer.Write([uint16]32)
    $writer.Write([uint32]$pngs[$size].Length); $writer.Write([uint32]$offset)
    $offset += $pngs[$size].Length
}
foreach ($size in $sizes) { $writer.Write($pngs[$size]) }
$writer.Flush()
[System.IO.File]::WriteAllBytes((Join-Path $out 'app.ico'), $stream.ToArray())
Get-CimInstance Win32_Process -Filter "Name='msedge.exe'" | Where-Object { $_.CommandLine -like "*$edgeProfile*" } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
