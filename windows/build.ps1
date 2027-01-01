# Windows PowerShell 5.1 or PowerShell 7, x64. No downloads or package restore.
[CmdletBinding()]
param([switch]$Test, [switch]$SpeechTest, [switch]$GuiTest, [switch]$Package)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = Split-Path -Parent $PSScriptRoot
$build = Join-Path $root 'build'
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $fx 'csc.exe'
$speech = Get-ChildItem (Join-Path $env:WINDIR 'Microsoft.NET\assembly\GAC_MSIL\System.Speech') -Filter 'System.Speech.dll' -Recurse | Select-Object -First 1
if (!(Test-Path $csc) -or !$speech) { throw 'Install .NET Framework 4.8 on Windows x64.' }
if ([IO.DriveInfo]::new([IO.Path]::GetPathRoot($root)).AvailableFreeSpace -lt 50MB) { throw 'Need at least 50 MB of free space.' }
New-Item -ItemType Directory -Path $build -Force | Out-Null
$stage = Join-Path $build ('win-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stage | Out-Null
function Publish-BuildFile([string]$source,[string]$name) {
    $dest = Join-Path $build $name
    $tmp = $dest + '.' + [guid]::NewGuid().ToString('N') + '.tmp'
    [IO.File]::Copy($source,$tmp)
    if ((Get-FileHash -LiteralPath $source).Hash -ne (Get-FileHash -LiteralPath $tmp).Hash) { throw 'Copy validation failed.' }
    if ([IO.File]::Exists($dest)) { [IO.File]::Replace($tmp,$dest,$dest + '.bak') }
    else { [IO.File]::Move($tmp,$dest) }
    Write-Host ('Ready: ' + $dest)
}
# Rasterize the original project's waveform at multiple icon sizes.
Add-Type -AssemblyName System.Drawing
$wave = [xml][IO.File]::ReadAllText((Join-Path $root 'packaging\AppIcon.icon\Assets\wave.svg'))
$icon = Join-Path $stage 'VoiceDive.ico'
$images = @()
$sizes = @(16,24,32,48,64,128,256)
foreach ($size in $sizes) {
    $bmp = [Drawing.Bitmap]::new($size,$size)
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.ScaleTransform($size/1024.0,$size/1024.0)
    $brush = [Drawing.Drawing2D.LinearGradientBrush]::new([Drawing.Point]::new(0,0),[Drawing.Point]::new(0,1024),[Drawing.Color]::FromArgb(37,180,242),[Drawing.Color]::FromArgb(4,35,77))
    $g.FillEllipse($brush,0,0,1024,1024)
    $pen = [Drawing.Pen]::new([Drawing.Color]::White,78)
    $pen.StartCap = $pen.EndCap = 'Round'
    foreach ($bar in $wave.svg.rect) {
        $x = [float]$bar.x + 39
        $g.DrawLine($pen,$x,([float]$bar.y + 39),$x,([float]$bar.y + [float]$bar.height - 39))
    }
    $stream = [IO.MemoryStream]::new()
    $bmp.Save($stream,[Drawing.Imaging.ImageFormat]::Png)
    $images += ,$stream.ToArray()
    $stream.Dispose(); $pen.Dispose(); $brush.Dispose(); $g.Dispose(); $bmp.Dispose()
}
$writer = [IO.BinaryWriter]::new([IO.File]::Create($icon))
try {
    $writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    for ($i=0; $i -lt $sizes.Count; $i++) {
        $width = [byte]($sizes[$i] % 256)
        $writer.Write($width); $writer.Write($width); $writer.Write([uint16]0)
        $writer.Write([uint16]1); $writer.Write([uint16]32)
        $writer.Write([int]$images[$i].Length); $writer.Write([int]$offset)
        $offset += $images[$i].Length
    }
    foreach ($image in $images) { $writer.Write([byte[]]$image) }
} finally { $writer.Dispose() }
$refs = @('System','System.Core','System.Drawing','System.Windows.Forms','System.Security','System.Net.Http','System.Web.Extensions','System.Xml','System.Runtime','System.Runtime.WindowsRuntime','System.Runtime.InteropServices.WindowsRuntime')
$argsCommon = @('/nologo','/noconfig','/codepage:65001','/optimize+','/platform:x64','/warn:4','/warnaserror+',"/win32icon:$icon","/win32manifest:$PSScriptRoot\app.manifest")
$argsCommon += @($refs | ForEach-Object { "/r:$fx\$_.dll" })
$argsCommon += @('WindowsBase','UIAutomationClient','UIAutomationTypes') | ForEach-Object { "/r:$fx\WPF\$_.dll" }
$argsCommon += "/r:$($speech.FullName)"
# The desktop CLR resolves these WinRT contracts from the installed Windows image.
$argsCommon += @('Foundation','Graphics','Globalization','Media','Storage') | ForEach-Object { "/r:$env:WINDIR\System32\WinMetadata\Windows.$_.winmd" }
$argsCommon += @(Get-ChildItem "$PSScriptRoot\src\*.cs" | Sort-Object Name | ForEach-Object { $_.FullName })
$app = Join-Path $stage 'VoiceDive.exe'
& $csc /target:winexe "/out:$app" /main:VoiceDive.Program @argsCommon
if ($LASTEXITCODE -ne 0) { throw 'Application build failed.' }
[void][Reflection.AssemblyName]::GetAssemblyName($app)
if ($Test -or $GuiTest -or $SpeechTest -or $Package) {
    $check = Join-Path $stage 'Checks.exe'
    $testSources = @(Get-ChildItem "$PSScriptRoot\tests\*.cs" | ForEach-Object { $_.FullName })
    & $csc /target:exe "/out:$check" /main:VoiceDive.Checks @argsCommon @testSources
    if ($LASTEXITCODE -ne 0) { throw 'Test build failed.' }
    & $check
    if ($LASTEXITCODE -ne 0) { throw 'Core tests failed.' }
    if ($SpeechTest) {
        & $check --speech
        $speechExit = $LASTEXITCODE
    }
    if ($GuiTest) {
        & $check --gui
        $guiExit = $LASTEXITCODE
        if (Test-Path (Join-Path $stage 'preview.png')) {
            Publish-BuildFile (Join-Path $stage 'preview.png') 'VoiceDive-preview.png'
            foreach ($view in 'vision','preview-approval','icon') {
                $file = Join-Path $stage ($view+'.png')
                if (Test-Path -LiteralPath $file) { Publish-BuildFile $file ('VoiceDive-'+$view+'.png') }
            }
        }
        if ($guiExit -ne 0) { throw 'Desktop tests failed.' }
    }
    if ($SpeechTest -and $speechExit -ne 0) { throw 'Speech tests failed.' }
}
if ($Package) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $bundle = Join-Path $stage 'VoiceDive-Windows-x64'
    New-Item -ItemType Directory -Path $bundle | Out-Null
    Copy-Item -LiteralPath $app,"$root\LICENSE","$PSScriptRoot\README.md" -Destination $bundle
    $zip = $bundle + '.zip'
    [IO.Compression.ZipFile]::CreateFromDirectory($bundle,$zip)
    $archive = [IO.Compression.ZipFile]::OpenRead($zip)
    try {
        if ($archive.Entries.Count -ne 3 -or !$archive.GetEntry('VoiceDive.exe') -or !$archive.GetEntry('LICENSE') -or !$archive.GetEntry('README.md')) { throw 'Incomplete package.' }
        foreach ($entry in $archive.Entries) {
            $stream = $entry.Open()
            try {
                $hash = (Get-FileHash -InputStream $stream).Hash
                if ($hash -ne (Get-FileHash -LiteralPath (Join-Path $bundle $entry.Name)).Hash) { throw 'Package hash mismatch.' }
            } finally { $stream.Dispose() }
        }
    } finally { $archive.Dispose() }
    Publish-BuildFile $zip 'VoiceDive-Windows-x64.zip'
}
Publish-BuildFile $app 'VoiceDive.exe'
# Delete only the isolated output directory just created by this run.
if ((Split-Path -Parent (Resolve-Path -LiteralPath $stage).Path) -eq $build -and (Split-Path -Leaf $stage) -match '^win-[a-f0-9]{32}$') {
    Remove-Item -LiteralPath $stage -Recurse -Force
}
