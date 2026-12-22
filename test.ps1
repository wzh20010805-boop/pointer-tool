[CmdletBinding()]
param([switch]$SkipBuild)
$ErrorActionPreference = 'Stop'
if (-not $SkipBuild) { & (Join-Path $PSScriptRoot 'build.ps1') }
$compilerRoot = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path -LiteralPath (Join-Path $compilerRoot 'csc.exe'))) { $compilerRoot = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319' }
$testCompiler = Join-Path $compilerRoot 'csc.exe'
$testOutput = Join-Path $PSScriptRoot 'artifacts\tests'
$appOutput = Join-Path $PSScriptRoot 'artifacts\PixelCursor'
New-Item -ItemType Directory -Path $testOutput -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $appOutput 'PixelCursor.Core.dll') -Destination $testOutput -Force
$testCore = Join-Path $testOutput 'PixelCursor.Core.dll'

function Build-Test([string]$Name, [string]$Main, [string[]]$Sources, [string[]]$References) {
    $testArgs = @('/nologo','/utf8output','/langversion:5','/target:exe',('/main:' + $Main),('/out:' + (Join-Path $testOutput ($Name + '.exe'))))
    foreach ($ref in $References) { $testArgs += '/reference:' + $ref }
    $testArgs += $Sources
    & $testCompiler @testArgs
    if ($LASTEXITCODE -ne 0) { throw "Test compilation failed: $Name" }
}

Build-Test 'CoreTests' 'CoreTests' @((Join-Path $PSScriptRoot 'tests\CoreTests.cs')) @('System.dll','System.Core.dll','System.Runtime.Serialization.dll',$testCore)
Push-Location $PSScriptRoot
try { & (Join-Path $testOutput 'CoreTests.exe'); if ($LASTEXITCODE -ne 0) { throw 'Core tests failed.' } } finally { Pop-Location }
$encoderSources = @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'tools\CursorAssetBuilder') -Filter '*.cs' -Recurse | ForEach-Object FullName)
Build-Test 'AssetTests' 'AssetTests' (@((Join-Path $PSScriptRoot 'tests\AssetTests.cs')) + $encoderSources) @('System.dll','System.Core.dll','System.Drawing.dll','System.Runtime.Serialization.dll')
$builtInThemes = @('blue-maid', 'white-dragon')
& (Join-Path $testOutput 'AssetTests.exe') (Join-Path $PSScriptRoot 'assets\cursor-theme') @builtInThemes
if ($LASTEXITCODE -ne 0) { throw 'Asset tests failed.' }
Build-Test 'VerifyPackage' 'VerifyPackage' @((Join-Path $PSScriptRoot 'tools\VerifyPackage.cs')) @('System.dll','System.Core.dll','System.Drawing.dll','System.Runtime.Serialization.dll',$testCore)
foreach ($themeId in $builtInThemes) {
    & (Join-Path $testOutput 'VerifyPackage.exe') (Join-Path $appOutput "themes\$themeId")
    if ($LASTEXITCODE -ne 0) { throw "Native bundle validation failed for $themeId." }
}
$uiSources = @((Join-Path $PSScriptRoot 'tests\UiTests.cs')) + @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src\PixelCursor.App') -Filter '*.cs' | ForEach-Object FullName)
$uiReferences = @('System.dll','System.Core.dll','System.Xaml.dll',$testCore,
    (Join-Path $compilerRoot 'WPF\WindowsBase.dll'),
    (Join-Path $compilerRoot 'WPF\PresentationCore.dll'),
    (Join-Path $compilerRoot 'WPF\PresentationFramework.dll'))
Build-Test 'UiTests' 'UiTests' $uiSources $uiReferences
& (Join-Path $testOutput 'UiTests.exe') $appOutput (Join-Path $PSScriptRoot 'artifacts\test-work')
if ($LASTEXITCODE -ne 0) { throw 'UI regression tests failed.' }
$renderFile = Join-Path $PSScriptRoot 'artifacts\ui-preview.png'
$previewProcess = Start-Process -FilePath (Join-Path $appOutput 'PixelCursor.exe') -ArgumentList @('--render-preview', ('"' + $renderFile + '"')) -WindowStyle Hidden -PassThru -Wait
if ($previewProcess.ExitCode -ne 0) {
    $errorFile = $renderFile + '.error.txt'
    if (Test-Path -LiteralPath $errorFile) { Get-Content -LiteralPath $errorFile -Raw }
    throw 'WPF preview smoke test failed.'
}
if (-not (Test-Path -LiteralPath $renderFile)) { throw 'WPF render did not produce an image.' }
Write-Output "PASS: WPF preview exercised all theme states. Render: $renderFile"
$darkRenderFile = Join-Path $PSScriptRoot 'artifacts\ui-preview-dark.png'
$darkPreviewProcess = Start-Process -FilePath (Join-Path $appOutput 'PixelCursor.exe') -ArgumentList @('--render-preview', ('"' + $darkRenderFile + '"'), 'dark') -WindowStyle Hidden -PassThru -Wait
if ($darkPreviewProcess.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $darkRenderFile)) { throw 'WPF dark background preview failed.' }
Write-Output "PASS: WPF dark background render: $darkRenderFile"
Write-Output 'All checks passed. No system cursor scheme was applied.'
