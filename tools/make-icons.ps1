# Renders the svg pairs in assets with headless Edge and packs src/CalendarPadding/Assets/app.ico, app-256.png and app-warning.ico.
# Also renders the menu bar template svgs to menubar.png and menubar-warning.png.
param(
    [string]$Edge = 'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe',
    [string]$Work = (Join-Path $env:TEMP 'calendar-padding-icons')
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $root 'src\CalendarPadding\Assets'
$smallSizes = 16, 20, 24
New-Item -ItemType Directory -Force $Work, $out | Out-Null
$edgeProfile = Join-Path $Work 'profile'

# Renders $Svg at $Size pixels to a png in $Work and returns its bytes.
function Get-IconPng([string]$Svg, [int]$Size, [string]$Name) {
    $png = Join-Path $Work "$Name-$Size.png"
    Remove-Item $png -ErrorAction SilentlyContinue
    $page = Join-Path $Work "$Name-$Size.html"
    $svgUri = ([System.Uri](Join-Path $root "assets\$Svg")).AbsoluteUri
    Set-Content -Path $page -Encoding utf8 -Value "<!DOCTYPE html><html><body style=`"margin:0;background:transparent;overflow:hidden`"><img src=`"$svgUri`" width=`"$Size`" height=`"$Size`" style=`"display:block`"></body></html>"
    $pageUri = ([System.Uri]$page).AbsoluteUri
    $edgeArgs = @('--headless=new', '--disable-gpu', '--hide-scrollbars', '--force-device-scale-factor=1', "--user-data-dir=$edgeProfile", '--default-background-color=00000000', "--window-size=$Size,$Size", "--screenshot=$png", $pageUri)
    $process = Start-Process -FilePath $Edge -ArgumentList $edgeArgs -PassThru -WindowStyle Hidden
    $deadline = (Get-Date).AddSeconds(30)
    while (-not (Test-Path $png) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 200 }
    if (-not (Test-Path $png)) { throw "No render for $Name at $Size" }
    Start-Sleep -Milliseconds 500
    Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue
    return , [System.IO.File]::ReadAllBytes($png)
}

# Renders $SmallSvg at the small sizes and $Svg at the others, packs them into the .ico at $Ico and returns the pngs by size.
function New-Icon([string]$Svg, [string]$SmallSvg, [int[]]$Sizes, [string]$Ico) {
    $name = [System.IO.Path]::GetFileNameWithoutExtension($Ico)
    $pngs = @{}
    foreach ($size in $Sizes) {
        $source = if ($smallSizes -contains $size) { $SmallSvg } else { $Svg }
        $pngs[$size] = Get-IconPng $source $size $name
    }
    $stream = New-Object System.IO.MemoryStream
    $writer = New-Object System.IO.BinaryWriter($stream)
    $writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$Sizes.Count)
    $offset = 6 + 16 * $Sizes.Count
    foreach ($size in $Sizes) {
        $dim = if ($size -ge 256) { 0 } else { $size }
        $writer.Write([byte]$dim); $writer.Write([byte]$dim); $writer.Write([byte]0); $writer.Write([byte]0)
        $writer.Write([uint16]1); $writer.Write([uint16]32)
        $writer.Write([uint32]$pngs[$size].Length); $writer.Write([uint32]$offset)
        $offset += $pngs[$size].Length
    }
    foreach ($size in $Sizes) { $writer.Write($pngs[$size]) }
    $writer.Flush()
    [System.IO.File]::WriteAllBytes($Ico, $stream.ToArray())
    return $pngs
}

$app = New-Icon 'app-icon.svg' 'app-icon-small.svg' @(16, 20, 24, 32, 40, 48, 64, 256) (Join-Path $out 'app.ico')
[System.IO.File]::WriteAllBytes((Join-Path $out 'app-256.png'), $app[256])
New-Icon 'app-icon-warning.svg' 'app-icon-small-warning.svg' @(16, 20, 24, 32, 40, 48, 64) (Join-Path $out 'app-warning.ico') | Out-Null
$menubarSize = 36
[System.IO.File]::WriteAllBytes((Join-Path $out 'menubar.png'), (Get-IconPng 'menubar-template.svg' $menubarSize 'menubar'))
[System.IO.File]::WriteAllBytes((Join-Path $out 'menubar-warning.png'), (Get-IconPng 'menubar-template-warning.svg' $menubarSize 'menubar-warning'))
Get-CimInstance Win32_Process -Filter "Name='msedge.exe'" | Where-Object { $_.CommandLine -like "*$edgeProfile*" } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
