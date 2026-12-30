param(
    [string]$OutputName = "GenshinMusicStudio-win-x64"
)

$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $PSScriptRoot
$releaseRoot = Join-Path $root "release"
if ([string]::IsNullOrWhiteSpace($OutputName) -or
    $OutputName.IndexOfAny([IO.Path]::GetInvalidFileNameChars()) -ge 0 -or
    $OutputName.IndexOf("..", [StringComparison]::Ordinal) -ge 0) {
    throw "Invalid output name: $OutputName"
}
$appDir = Join-Path $releaseRoot $OutputName
$runtimeDir = Join-Path $appDir "app"
$launcherName = "GenshinMusicStudio.WinUI.exe"
$zipPath = Join-Path $releaseRoot ($OutputName + ".zip")
$hashPath = Join-Path $releaseRoot ($OutputName + ".zip.sha256")

$resolvedRoot = [IO.Path]::GetFullPath($root)
$resolvedRelease = [IO.Path]::GetFullPath($releaseRoot)
if (-not $resolvedRelease.StartsWith($resolvedRoot, [StringComparison]::OrdinalIgnoreCase)) {
    throw "Release path is outside the repository: $resolvedRelease"
}

if (Test-Path -LiteralPath $appDir) {
    Remove-Item -LiteralPath $appDir -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $runtimeDir | Out-Null

$project = Join-Path $root "GenshinMusicStudio.WinUI\GenshinMusicStudio.WinUI.csproj"
dotnet build $project -c Release -p:Platform=x64 -p:PublishTrimmed=false -p:PublishReadyToRun=false
if ($LASTEXITCODE -ne 0) {
    throw "WinUI release build failed with exit code $LASTEXITCODE."
}
$buildRoot = Join-Path $root "GenshinMusicStudio.WinUI\bin\x64\Release"
$buildCandidates = @(
    Get-ChildItem -LiteralPath $buildRoot -Directory -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -like "net8.0-windows*" } |
        ForEach-Object { Join-Path $_.FullName "win-x64" } |
        Where-Object {
            (Test-Path -LiteralPath (Join-Path $_ "GenshinMusicStudio.WinUI.exe") -PathType Leaf)
        } |
        Sort-Object -Descending
)
if ($buildCandidates.Count -eq 0) {
    throw "Release build output was not found under: $buildRoot"
}
$buildDir = $buildCandidates[0]
Copy-Item -Path (Join-Path $buildDir "*") -Destination $runtimeDir -Recurse -Force

# Bundle the standalone yt-dlp executable into app\tools so both local builds and
# GitHub Actions produce a package that can download media out of the box.
$cacheDir = Join-Path $releaseRoot ".cache"
New-Item -ItemType Directory -Force -Path $cacheDir | Out-Null
$cachedYtDlp = Join-Path $cacheDir "yt-dlp.exe"
if (-not (Test-Path -LiteralPath $cachedYtDlp -PathType Leaf)) {
    $tempYtDlp = Join-Path $cacheDir "yt-dlp.download.exe"
    try {
        Write-Host "Downloading bundled yt-dlp..."
        Invoke-WebRequest -Uri "https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp.exe" -OutFile $tempYtDlp -UseBasicParsing
        & $tempYtDlp --version | Out-Null
        if ($LASTEXITCODE -ne 0) {
            throw "Downloaded yt-dlp failed the --version check (exit code $LASTEXITCODE)."
        }
        Move-Item -LiteralPath $tempYtDlp -Destination $cachedYtDlp -Force
    }
    finally {
        if (Test-Path -LiteralPath $tempYtDlp -PathType Leaf) {
            Remove-Item -LiteralPath $tempYtDlp -Force -ErrorAction SilentlyContinue
        }
    }
}
$bundledToolsDir = Join-Path $runtimeDir "tools"
New-Item -ItemType Directory -Force -Path $bundledToolsDir | Out-Null
Copy-Item -LiteralPath $cachedYtDlp -Destination (Join-Path $bundledToolsDir "yt-dlp.exe") -Force

$debugExtensions = @("*.pdb", "*.xml", "*.lib")
foreach ($extension in $debugExtensions) {
    Get-ChildItem -LiteralPath $runtimeDir -Recurse -Filter $extension -File | Remove-Item -Force
}

# Keep the Windows App SDK resources for the languages supported by the UI
# (Simplified Chinese, English and Japanese) and drop unused MUI directories.
$supportedLanguages = @("zh-CN", "en-US", "ja-JP")
Get-ChildItem -LiteralPath $runtimeDir -Directory | Where-Object {
    $_.Name -match '^[a-z]{2,3}([-_][A-Za-z]{2,8})*$' -and
    $_.Name -notin $supportedLanguages
} | ForEach-Object {
    Remove-Item -LiteralPath $_.FullName -Recurse -Force
}

Copy-Item -LiteralPath (Join-Path $PSScriptRoot "README-RELEASE.txt") -Destination (Join-Path $appDir "README.txt") -Force
$compiler = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) {
    throw "The Windows .NET Framework compiler was not found: $compiler"
}
$launcherSource = Join-Path $PSScriptRoot "AppLauncher.cs"
$launcherPath = Join-Path $appDir $launcherName
$iconPath = Join-Path $root "GenshinMusicStudio.WinUI\Assets\AppIcon.ico"
& $compiler /nologo /target:winexe /platform:anycpu /optimize+ "/out:$launcherPath" "/win32icon:$iconPath" $launcherSource
if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $launcherPath -PathType Leaf)) {
    throw "Release launcher compilation failed with exit code $LASTEXITCODE."
}
$licenseFiles = @(
    "LICENSE",
    "THIRD_PARTY_NOTICES.md"
)
foreach ($file in $licenseFiles) {
    $source = Join-Path $root $file
    $destination = Join-Path $appDir $file
    Copy-Item -LiteralPath $source -Destination $destination -Force
}

$runtimeExe = Join-Path $runtimeDir $launcherName
if (-not (Test-Path -LiteralPath $runtimeExe -PathType Leaf)) {
    throw "Runtime executable was not packaged: $runtimeExe"
}
if (-not (Test-Path -LiteralPath (Join-Path $runtimeDir "GenshinMusicStudio.WinUI.dll") -PathType Leaf) -or
    -not (Test-Path -LiteralPath (Join-Path $runtimeDir "GenshinMusicStudio.WinUI.deps.json") -PathType Leaf) -or
    -not (Test-Path -LiteralPath (Join-Path $runtimeDir "GenshinMusicStudio.WinUI.runtimeconfig.json") -PathType Leaf) -or
    -not (Test-Path -LiteralPath (Join-Path $runtimeDir "GenshinMusicStudio.WinUI.pri") -PathType Leaf) -or
    -not (Test-Path -LiteralPath (Join-Path $runtimeDir "Microsoft.ui.xaml.dll") -PathType Leaf) -or
    -not (Test-Path -LiteralPath (Join-Path $runtimeDir "Microsoft.WindowsAppRuntime.dll") -PathType Leaf)) {
    throw "The packaged runtime is incomplete."
}
if (-not (Test-Path -LiteralPath (Join-Path $runtimeDir "Assets\Models\nmp.onnx") -PathType Leaf)) {
    throw "The built-in Basic Pitch model was not packaged."
}
if (-not (Test-Path -LiteralPath (Join-Path $bundledToolsDir "yt-dlp.exe") -PathType Leaf)) {
    throw "The bundled yt-dlp executable was not packaged."
}
$unexpectedRootFiles = Get-ChildItem -LiteralPath $appDir -File | Where-Object {
    $_.Name -notin @($launcherName, "README.txt", "LICENSE", "THIRD_PARTY_NOTICES.md")
}
if ($unexpectedRootFiles) {
    throw "Unexpected files in the release root: $($unexpectedRootFiles.Name -join ', ')"
}

if (Test-Path -LiteralPath $zipPath) {
    Remove-Item -LiteralPath $zipPath -Force
}
Compress-Archive -Path (Join-Path $appDir "*") -DestinationPath $zipPath -CompressionLevel Optimal
$zipHash = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash
Set-Content -LiteralPath $hashPath -Value "$zipHash  $OutputName.zip" -Encoding ascii

Write-Host "Release directory: $appDir"
Write-Host "Application files: $runtimeDir"
Write-Host "Release archive:   $zipPath"
