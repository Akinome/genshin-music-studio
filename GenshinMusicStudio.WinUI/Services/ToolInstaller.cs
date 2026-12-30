using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;

namespace GenshinMusicStudio_WinUI.Services;

public static class ToolInstaller
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string?> VersionCache = new();

    private const string YtDlpUrl = "https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp.exe";
    private const string FfmpegUrl = "https://www.gyan.dev/ffmpeg/builds/ffmpeg-release-essentials.zip";
    private const string FfmpegFallbackUrl = "https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-win64-gpl.zip";

    public static List<string> FindMissingDownloadTools()
    {
        var missing = new List<string>();
        if (NativeAudioTools.FindTool("yt-dlp") is null) missing.Add("yt-dlp");
        if (NativeAudioTools.FindTool("ffmpeg") is null) missing.Add("ffmpeg");
        return missing;
    }

    public static async Task InstallMissingDownloadToolsAsync(Action<string>? log, CancellationToken cancellationToken)
    {
        if (NativeAudioTools.FindTool("yt-dlp") is null)
            await InstallYtDlpAsync(log, cancellationToken);
        if (NativeAudioTools.FindTool("ffmpeg") is null)
            await InstallFfmpegAsync(log, cancellationToken);
    }

    public static async Task InstallYtDlpAsync(Action<string>? log, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(NativeAudioTools.UserToolsDirectory);
        var target = Path.Combine(NativeAudioTools.UserToolsDirectory, "yt-dlp.exe");
        var temp = Path.Combine(NativeAudioTools.UserToolsDirectory, "yt-dlp.download.exe");
        try
        {
            log?.Invoke(L10n.T("svc.downloadingYtDlp"));
            await DownloadFileAsync(YtDlpUrl, temp, cancellationToken);
            VerifyExecutable(temp, "--version", "yt-dlp");
            File.Move(temp, target, true);
            log?.Invoke(L10n.F("svc.ytDlpInstalled", target));
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    public static async Task InstallFfmpegAsync(Action<string>? log, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(NativeAudioTools.UserToolsDirectory);
        var tempZip = Path.Combine(Path.GetTempPath(), $"genshin-ffmpeg-{Guid.NewGuid():N}.zip");
        var tempDir = Path.Combine(Path.GetTempPath(), $"genshin-ffmpeg-{Guid.NewGuid():N}");
        try
        {
            try
            {
                log?.Invoke(L10n.T("svc.downloadingFfmpeg"));
                await DownloadFileAsync(FfmpegUrl, tempZip, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                log?.Invoke(L10n.F("svc.ffmpegFallback", ex.Message));
                await DownloadFileAsync(FfmpegFallbackUrl, tempZip, cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();
            log?.Invoke(L10n.T("svc.extractingFfmpeg"));
            ZipFile.ExtractToDirectory(tempZip, tempDir, overwriteFiles: true);
            var ffmpegSource = Directory.EnumerateFiles(tempDir, "ffmpeg.exe", SearchOption.AllDirectories)
                .FirstOrDefault(p => string.Equals(Path.GetFileName(Path.GetDirectoryName(p)), "bin", StringComparison.OrdinalIgnoreCase));
            var ffprobeSource = Directory.EnumerateFiles(tempDir, "ffprobe.exe", SearchOption.AllDirectories)
                .FirstOrDefault(p => string.Equals(Path.GetFileName(Path.GetDirectoryName(p)), "bin", StringComparison.OrdinalIgnoreCase));
            if (ffmpegSource is null || ffprobeSource is null)
                throw new InvalidOperationException(L10n.T("svc.archiveMissingFfmpeg"));

            var ffmpegTarget = Path.Combine(NativeAudioTools.UserToolsDirectory, "ffmpeg.exe");
            var ffprobeTarget = Path.Combine(NativeAudioTools.UserToolsDirectory, "ffprobe.exe");
            var ffmpegTemp = Path.Combine(NativeAudioTools.UserToolsDirectory, "ffmpeg.download.exe");
            var ffprobeTemp = Path.Combine(NativeAudioTools.UserToolsDirectory, "ffprobe.download.exe");
            File.Copy(ffmpegSource, ffmpegTemp, true);
            File.Copy(ffprobeSource, ffprobeTemp, true);
            VerifyExecutable(ffmpegTemp, "-version", "ffmpeg");
            File.Move(ffmpegTemp, ffmpegTarget, true);
            File.Move(ffprobeTemp, ffprobeTarget, true);
            log?.Invoke(L10n.F("svc.ffmpegInstalled", ffmpegTarget));
        }
        finally
        {
            if (File.Exists(tempZip)) File.Delete(tempZip);
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            foreach (var partial in new[] { "ffmpeg.download.exe", "ffprobe.download.exe" })
            {
                var path = Path.Combine(NativeAudioTools.UserToolsDirectory, partial);
                if (File.Exists(path)) File.Delete(path);
            }
        }
    }

    public static string DescribeTool(string path)
    {
        var fileName = Path.GetFileNameWithoutExtension(path);
        var version = TryGetVersion(path, fileName.Equals("yt-dlp", StringComparison.OrdinalIgnoreCase) ? "--version" : "-version");
        return version is null ? path : $"{version}  ·  {path}";
    }

    private static string? TryGetVersion(string exePath, string argument)
    {
        var key = $"{exePath}|{argument}|{File.GetLastWriteTimeUtc(exePath).Ticks}";
        if (VersionCache.TryGetValue(key, out var cached)) return cached;
        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = argument,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            });
            if (process is null) return null;
            var outputTask = process.StandardOutput.ReadToEndAsync();
            if (!process.WaitForExit(5000)) NativeAudioTools.KillTree(process);
            var line = outputTask.GetAwaiter().GetResult().Split('\n').FirstOrDefault();
            var version = string.IsNullOrWhiteSpace(line) ? null : line.Trim();
            VersionCache[key] = version;
            return version;
        }
        catch
        {
            return null;
        }
    }

    private static void VerifyExecutable(string path, string argument, string label)
    {
        if (new FileInfo(path).Length < 1_000_000)
            throw new InvalidOperationException(L10n.F("svc.downloadIncomplete", label));
        if (TryGetVersion(path, argument) is null)
            throw new InvalidOperationException(L10n.F("svc.downloadCannotRun", label));
    }

    private static async Task DownloadFileAsync(string url, string destination, CancellationToken cancellationToken)
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("GenshinMusicStudio/1.0");
        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        await using var input = await response.Content.ReadAsStreamAsync(cancellationToken);
        await using var output = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None);
        await input.CopyToAsync(output, cancellationToken);
    }
}
