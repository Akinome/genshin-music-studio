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
$exeName = "GenshinMusicStudio.WinUI.exe"
$runtimeDir = Join-Path $appDir "app"
$exePath = Join-Path $appDir $exeName
$runtimeExePath = Join-Path $runtimeDir $exeName

if ($Rebuild -or -not (Test-Path -LiteralPath $runtimeExePath -PathType Leaf)) {
    & (Join-Path $root "build.ps1") -SkipTests:$SkipTests
}

if (-not (Test-Path -LiteralPath $exePath -PathType Leaf)) {
    throw "Executable was not found: $exePath"
}

Start-Process -FilePath $exePath -WorkingDirectory $runtimeDir
