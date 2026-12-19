[CmdletBinding()]
param(
    [switch]$SkipTests,
    [switch]$Run,
    [switch]$OpenFolder
)

$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

$root = $PSScriptRoot
$releaseRoot = Join-Path $root "release"
$outputName = "GenshinMusicStudio-win-x64"
$appDir = Join-Path $releaseRoot $outputName
$exePath = Join-Path $appDir "GenshinMusicStudio.WinUI.exe"
$zipPath = Join-Path $releaseRoot ($outputName + ".zip")

Push-Location $root
try {
    if (-not $SkipTests) {
        Write-Host "=== Running core tests ==="
        & dotnet test "GenshinMusicStudio.Core.Tests\GenshinMusicStudio.Core.Tests.csproj" -c Release --nologo
        if ($LASTEXITCODE -ne 0) {
            throw "Core tests failed with exit code $LASTEXITCODE."
        }
    }

    Write-Host "=== Building Windows x64 release ==="
    & (Join-Path $root "packaging\package_release.ps1") -OutputName $outputName
    if ($LASTEXITCODE -ne 0) {
        throw "Release build failed with exit code $LASTEXITCODE."
    }

    if (-not (Test-Path -LiteralPath $exePath -PathType Leaf)) {
        throw "Executable was not created: $exePath"
    }

    Write-Host ""
    Write-Host "Build completed."
    Write-Host "Executable: $exePath"
    Write-Host "Archive:    $zipPath"

    if ($Run) {
        Write-Host "Launching the application..."
        Start-Process -FilePath $exePath -WorkingDirectory $appDir
    }
    elseif ($OpenFolder) {
        Start-Process -FilePath "explorer.exe" -ArgumentList $appDir
    }
}
finally {
    Pop-Location
}
