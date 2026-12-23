[CmdletBinding()]
param([switch]$SkipAssets, [switch]$Package)
$ErrorActionPreference = 'Stop'
$projectRoot = $PSScriptRoot
$frameworkRoot = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path -LiteralPath (Join-Path $frameworkRoot 'csc.exe'))) {
    $frameworkRoot = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319'
}
$compiler = Join-Path $frameworkRoot 'csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { throw 'Windows and .NET Framework 4.8 are required.' }
$releaseDir = Join-Path $projectRoot 'artifacts\PixelCursor'
$toolDir = Join-Path $projectRoot 'artifacts\tools'
New-Item -ItemType Directory -Path $releaseDir,$toolDir -Force | Out-Null

function Compile-CSharp([string]$Output, [string]$Target, [string[]]$Sources, [string[]]$References, [string[]]$Extra = @()) {
    if ($Sources.Count -eq 0) { throw "Missing sources for $Output" }
    $compilerArguments = @('/nologo', '/utf8output', '/langversion:5', '/optimize+', '/warn:4', ('/target:' + $Target), ('/out:' + $Output))
    foreach ($reference in $References) { $compilerArguments += '/reference:' + $reference }
    $compilerArguments += $Extra
    $compilerArguments += $Sources
    & $compiler @compilerArguments
    if ($LASTEXITCODE -ne 0) { throw "Compilation failed: $Output" }
}

if (-not $SkipAssets) {
    $assetSources = @(Get-ChildItem -LiteralPath (Join-Path $projectRoot 'tools\CursorAssetBuilder') -Filter '*.cs' -Recurse | ForEach-Object FullName)
    $builder = Join-Path $toolDir 'CursorAssetBuilder.exe'
    Compile-CSharp $builder 'exe' $assetSources @('System.dll','System.Core.dll','System.Drawing.dll','System.Runtime.Serialization.dll')
    foreach ($themeId in @('blue-maid', 'white-dragon')) {
        & $builder (Join-Path $projectRoot "assets\cursor-theme\$themeId-cursor-theme-approved.png") (Join-Path $projectRoot "themes\$themeId") $themeId
        if ($LASTEXITCODE -ne 0) { throw "Cursor asset generation failed for $themeId." }
    }
}

$coreSources = @(Get-ChildItem -LiteralPath (Join-Path $projectRoot 'src\PixelCursor.Core') -Filter '*.cs' -Recurse | ForEach-Object FullName)
$coreDll = Join-Path $releaseDir 'PixelCursor.Core.dll'
Compile-CSharp $coreDll 'library' $coreSources @('System.dll','System.Core.dll','System.Runtime.Serialization.dll')
$appSources = @(Get-ChildItem -LiteralPath (Join-Path $projectRoot 'src\PixelCursor.App') -Filter '*.cs' -Recurse | ForEach-Object FullName)
$appReferences = @('System.dll','System.Core.dll','System.Xaml.dll', $coreDll,
    (Join-Path $frameworkRoot 'WPF\WindowsBase.dll'),
    (Join-Path $frameworkRoot 'WPF\PresentationCore.dll'),
    (Join-Path $frameworkRoot 'WPF\PresentationFramework.dll'))
Compile-CSharp (Join-Path $releaseDir 'PixelCursor.exe') 'winexe' $appSources $appReferences @('/win32manifest:' + (Join-Path $projectRoot 'src\PixelCursor.App\app.manifest'))
Copy-Item -LiteralPath (Join-Path $projectRoot 'src\PixelCursor.App\MainView.xaml') -Destination $releaseDir -Force
Copy-Item -LiteralPath (Join-Path $projectRoot 'src\PixelCursor.App\App.config') -Destination (Join-Path $releaseDir 'PixelCursor.exe.config') -Force
Copy-Item -LiteralPath (Join-Path $projectRoot 'themes') -Destination $releaseDir -Recurse -Force
if (Test-Path -LiteralPath (Join-Path $projectRoot 'README.md')) { Copy-Item -LiteralPath (Join-Path $projectRoot 'README.md') -Destination (Join-Path $releaseDir '使用说明.md') -Force }
$releaseDocs = Join-Path $releaseDir 'docs'
$releaseImages = Join-Path $releaseDocs 'images'
New-Item -ItemType Directory -Path $releaseImages -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $projectRoot 'docs\theme-format.md') -Destination $releaseDocs -Force
Copy-Item -LiteralPath (Join-Path $projectRoot 'docs\images\pixel-cursor-overview.png') -Destination $releaseImages -Force
if ($Package) {
    $archive = Join-Path $projectRoot 'artifacts\PixelCursor-v0.2.0-win.zip'
    Compress-Archive -Path (Join-Path $releaseDir '*') -DestinationPath $archive -Force
    Write-Output "Package: $archive"
}
Write-Output "Built: $(Join-Path $releaseDir 'PixelCursor.exe')"
