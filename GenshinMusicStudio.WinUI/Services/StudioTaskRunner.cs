namespace GenshinMusicStudio_WinUI.Services;

public sealed class StudioTaskRequest
{
    public string Action { get; set; } = string.Empty;
    public List<string>? Urls { get; set; }
    public string? Path { get; set; }
    public string? ReferencePath { get; set; }
    public string? PredictionPath { get; set; }
    public string? WorkDir { get; set; }
    public string? OutDir { get; set; }
    public string? CookiesFile { get; set; }
    public string? Browser { get; set; }
    public bool AllowPlaylist { get; set; }
    public int MinGapMs { get; set; } = 40;
    public bool MelodyOnly { get; set; }
    public bool PreserveDuration { get; set; } = true;
    public bool AutoTranspose { get; set; } = true;
    public string? FileNameHint { get; set; }
}

public sealed class StudioEvent
{
    public string Type { get; set; } = string.Empty;
    public string? Text { get; set; }
    public double? Value { get; set; }
    public string? Output { get; set; }
    public string? Midi { get; set; }
    public Dictionary<string, string?>? Dependencies { get; set; }
}

public sealed class StudioTaskRunner
{
    private readonly object gate = new();
    private CancellationTokenSource? cancellation;

    public event Action<StudioEvent>? EventReceived;
    public event Action<bool>? RunningChanged;

    public bool IsRunning
    {
        get { lock (gate) return cancellation is not null; }
    }

    public static string WorkspaceRoot
    {
        get
        {
            var current = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(current))
            {
                if (Directory.Exists(Path.Combine(current, "GenshinMusicStudio.WinUI")) &&
                    File.Exists(Path.Combine(current, "build.ps1")))
                    return current;
                current = Directory.GetParent(current)?.FullName ?? string.Empty;
            }

            var baseDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
            var parent = Directory.GetParent(baseDir);
            if (string.Equals(Path.GetFileName(baseDir), "app", StringComparison.OrdinalIgnoreCase) &&
                parent is not null &&
                File.Exists(Path.Combine(parent.FullName, "GenshinMusicStudio.WinUI.exe")))
            {
                return parent.FullName;
            }
            return AppContext.BaseDirectory;
        }
    }

    public async Task<Dictionary<string, string?>?> RunAsync(StudioTaskRequest request)
    {
        CancellationTokenSource source;
        lock (gate)
        {
            if (cancellation is not null) throw new InvalidOperationException(L10n.T("svc.taskAlreadyRunning"));
            cancellation = new CancellationTokenSource();
            source = cancellation;
        }

        RunningChanged?.Invoke(true);
        try
        {
            return await NativeStudioService.RunAsync(request, evt => EventReceived?.Invoke(evt), source.Token);
        }
        catch (OperationCanceledException)
        {
            EventReceived?.Invoke(new StudioEvent { Type = "log", Text = L10n.T("svc.taskStopped") });
            throw;
        }
        catch (Exception ex)
        {
            EventReceived?.Invoke(new StudioEvent { Type = "error", Text = ex.Message });
            throw;
        }
        finally
        {
            lock (gate)
            {
                cancellation = null;
            }
            source.Dispose();
            RunningChanged?.Invoke(false);
        }
    }

    public void Cancel()
    {
        lock (gate)
        {
            cancellation?.Cancel();
        }
    }
}
