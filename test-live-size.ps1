[CmdletBinding()]
param([switch]$AllowSystemChanges)
$ErrorActionPreference = 'Stop'
if (-not $AllowSystemChanges) {
    throw 'This test temporarily changes the system cursor, then restores it. Opt in with -AllowSystemChanges. Normal test.ps1 is non-mutating.'
}
$identity = [Security.Principal.WindowsIdentity]::GetCurrent().Name
if ($identity -match 'CodexSandbox') {
    throw 'Run this test as the interactive desktop user, not a Codex sandbox account.'
}
if (Get-Process -Name PixelCursor -ErrorAction SilentlyContinue) {
    throw 'Close PixelCursor before testing to avoid concurrent changes to cursor settings.'
}
$compilerRoot = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path -LiteralPath (Join-Path $compilerRoot 'csc.exe'))) {
    $compilerRoot = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319'
}
$releaseDir = Join-Path $PSScriptRoot 'artifacts\PixelCursor'
$liveOutput = Join-Path $PSScriptRoot ('artifacts\test-work\live-size-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $liveOutput | Out-Null
Copy-Item -LiteralPath (Join-Path $releaseDir 'PixelCursor.Core.dll') -Destination $liveOutput
$arguments = @('/nologo', '/utf8output', '/langversion:5', '/warn:4', '/target:exe',
    ('/out:' + (Join-Path $liveOutput 'LiveCursorSizeTests.exe')),
    '/reference:System.dll', '/reference:System.Core.dll', '/reference:System.Runtime.Serialization.dll',
    ('/reference:' + (Join-Path $liveOutput 'PixelCursor.Core.dll')),
    ('/win32manifest:' + (Join-Path $PSScriptRoot 'src\PixelCursor.App\app.manifest')),
    (Join-Path $PSScriptRoot 'tests\LiveCursorSizeTests.cs'))
& (Join-Path $compilerRoot 'csc.exe') @arguments
if ($LASTEXITCODE -ne 0) { throw 'Live regression compilation failed; no system cursor changes were made.' }
& (Join-Path $liveOutput 'LiveCursorSizeTests.exe') --exercise (Join-Path $releaseDir 'themes\blue-maid') (Join-Path $liveOutput 'data') --allow-system-changes
if ($LASTEXITCODE -ne 0) { throw "Live regression failed. Preserve recovery evidence in $liveOutput" }
Write-Output "Live verification evidence: $liveOutput"
