[CmdletBinding()]
param(
    [switch]$Rebuild,
    [switch]$SkipTests
)

$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

$root = $PSScriptRoot
$releaseRoot = Join-Path $root "release"
$outputName = "GenshinMusicStudio-win-x64"
$appDir = Join-Path $releaseRoot $outputName
$exePath = Join-Path $appDir "GenshinMusicStudio.WinUI.exe"

if ($Rebuild -or -not (Test-Path -LiteralPath $exePath -PathType Leaf)) {
    & (Join-Path $root "build.ps1") -SkipTests:$SkipTests
}

if (-not (Test-Path -LiteralPath $exePath -PathType Leaf)) {
    throw "Executable was not found: $exePath"
}

Start-Process -FilePath $exePath -WorkingDirectory $appDir
