using GenshinMusicStudio.Core;

namespace GenshinMusicStudio_WinUI.Services;

public static class NativeStudioService
{
    public static async Task<Dictionary<string, string?>?> RunAsync(
        StudioTaskRequest request, Action<StudioEvent>? emit, CancellationToken cancellationToken)
    {
        switch (request.Action)
        {
            case "status": return await Task.Run(() => Status(emit), cancellationToken);
            case "download_audio": await DownloadAsync(request, false, emit, cancellationToken); return null;
            case "install_yt_dlp":
                await ToolInstaller.InstallYtDlpAsync(text => emit?.Invoke(new StudioEvent { Type = "log", Text = text }), cancellationToken);
                emit?.Invoke(new StudioEvent { Type = "done", Output = L10n.T("svc.ytDlpInstallDone") });
                return Status(emit);
            case "install_ffmpeg":
                await ToolInstaller.InstallFfmpegAsync(text => emit?.Invoke(new StudioEvent { Type = "log", Text = text }), cancellationToken);
                emit?.Invoke(new StudioEvent { Type = "done", Output = L10n.T("svc.ffmpegInstallDone") });
                return Status(emit);
            case "install_missing_tools":
                await ToolInstaller.InstallMissingDownloadToolsAsync(text => emit?.Invoke(new StudioEvent { Type = "log", Text = text }), cancellationToken);
                emit?.Invoke(new StudioEvent { Type = "done", Output = L10n.T("svc.missingToolsInstallDone") });
                return Status(emit);
            case "download_video": await DownloadAsync(request, true, emit, cancellationToken); return null;
            case "full_pipeline": await FullPipelineAsync(request, emit, cancellationToken); return null;
            case "transcribe_url": await TranscribeUrlAsync(request, emit, cancellationToken); return null;
            case "local_full": await LocalFullAsync(request, emit, cancellationToken); return null;
            case "transcribe": await TranscribeOnlyAsync(request, emit, cancellationToken); return null;
            case "convert_midi": ConvertMidiOnly(request, emit); return null;
            case "visual_pipeline": await VisualPipelineAsync(request, emit, cancellationToken); return null;
            case "visual_local": await VisualLocalAsync(request, emit, cancellationToken); return null;
            case "evaluate": return Evaluate(request, emit);
            default: throw new InvalidOperationException(L10n.F("svc.unsupportedAction", request.Action));
        }
    }

    private static Dictionary<string, string?> Status(Action<StudioEvent>? emit)
    {
        var status = new Dictionary<string, string?>
        {
            ["yt-dlp"] = DescribeTool("yt-dlp"),
            ["ffmpeg"] = DescribeTool("ffmpeg"),
            ["Basic Pitch ONNX"] = FindModelPathOrNull(),
            ["ONNX Runtime"] = L10n.T("env.onnxRuntimeBundled"),
        };
        return status;
    }

    private static string? DescribeTool(string name)
    {
        var path = NativeAudioTools.FindTool(name);
        return path is null ? null : ToolInstaller.DescribeTool(path);
    }

    private static Dictionary<string, string?> Evaluate(StudioTaskRequest request, Action<StudioEvent>? emit)
    {
        var reference = request.ReferencePath ?? throw new InvalidOperationException(L10n.T("svc.selectRefMidi"));
        var prediction = request.PredictionPath ?? throw new InvalidOperationException(L10n.T("svc.selectPredMidi"));
        var metrics = MidiModelEvaluator.Evaluate(reference, prediction);
        emit?.Invoke(new StudioEvent { Type = "done", Output = L10n.T("svc.evalDone") });
        return metrics.ToDictionary(pair => pair.Key, pair => (string?)pair.Value);
    }

    private static async Task DownloadAsync(StudioTaskRequest request, bool video,
        Action<StudioEvent>? emit, CancellationToken cancellationToken)
    {
        var urls = request.Urls ?? new List<string>();
        if (urls.Count == 0) throw new InvalidOperationException(L10n.T("svc.enterAtLeastOneUrl"));
        var output = request.WorkDir ?? Path.Combine(StudioTaskRunner.WorkspaceRoot, "工作区");
        for (var i = 0; i < urls.Count; i++)
        {
            emit?.Invoke(new StudioEvent { Type = "status", Text = L10n.F(video ? "svc.downloadVideoProgress" : "svc.downloadAudioProgress", i + 1, urls.Count) });
            await NativeAudioTools.DownloadMediaAsync(urls[i], Path.Combine(output, "downloads"), video,
                request.CookiesFile, request.Browser, request.AllowPlaylist,
                text => emit?.Invoke(new StudioEvent { Type = "log", Text = text }), cancellationToken);
            emit?.Invoke(new StudioEvent { Type = "progress", Value = (i + 1) * 100.0 / urls.Count });
        }
        emit?.Invoke(new StudioEvent { Type = "done", Output = Path.Combine(output, "downloads") });
    }

    private static async Task FullPipelineAsync(StudioTaskRequest request,
        Action<StudioEvent>? emit, CancellationToken cancellationToken)
    {
        var urls = request.Urls ?? new List<string>();
        if (urls.Count == 0) throw new InvalidOperationException(L10n.T("svc.enterAtLeastOneUrl"));
        var work = request.WorkDir ?? Path.Combine(StudioTaskRunner.WorkspaceRoot, "工作区");
        var output = request.OutDir ?? Path.Combine(StudioTaskRunner.WorkspaceRoot, "AI扒谱输出");
        var nameHint = urls.Count == 1 ? SafeBaseName(request.FileNameHint) : null;
        using var engine = new BasicPitchNative(FindModelPath());
        for (var i = 0; i < urls.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            emit?.Invoke(new StudioEvent { Type = "status", Text = L10n.F("svc.basicPitchProgress", i + 1, urls.Count) });
            var files = await NativeAudioTools.DownloadMediaAsync(urls[i], Path.Combine(work, "downloads"), false,
                request.CookiesFile, request.Browser, request.AllowPlaylist,
                text => emit?.Invoke(new StudioEvent { Type = "log", Text = text }), cancellationToken);
            foreach (var audioPath in files)
            {
                await TranscribeAndConvertAsync(engine, audioPath, output, request, emit, cancellationToken, nameHint);
            }
            emit?.Invoke(new StudioEvent { Type = "progress", Value = (i + 1) * 100.0 / urls.Count });
        }
        emit?.Invoke(new StudioEvent { Type = "done", Output = output });
    }

    private static async Task TranscribeUrlAsync(StudioTaskRequest request,
        Action<StudioEvent>? emit, CancellationToken cancellationToken)
    {
        var urls = request.Urls ?? new List<string>();
        if (urls.Count == 0) throw new InvalidOperationException(L10n.T("svc.enterAtLeastOneUrl"));
        var work = request.WorkDir ?? Path.Combine(StudioTaskRunner.WorkspaceRoot, "工作区");
        var outDir = request.OutDir ?? Path.Combine(StudioTaskRunner.WorkspaceRoot, "AI扒谱输出");
        var nameHint = urls.Count == 1 ? SafeBaseName(request.FileNameHint) : null;
        Directory.CreateDirectory(outDir);
        using var engine = new BasicPitchNative(FindModelPath());
        for (var i = 0; i < urls.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            emit?.Invoke(new StudioEvent { Type = "status", Text = L10n.F("svc.transcribeUrlProgress", i + 1, urls.Count) });
            var files = await NativeAudioTools.DownloadMediaAsync(urls[i], Path.Combine(work, "downloads"), false,
                request.CookiesFile, request.Browser, request.AllowPlaylist,
                text => emit?.Invoke(new StudioEvent { Type = "log", Text = text }), cancellationToken);
            foreach (var audioPath in files)
            {
                var (notes, duration) = await engine.TranscribeAsync(audioPath, cancellationToken: cancellationToken);
                var baseName = nameHint ?? Path.GetFileNameWithoutExtension(audioPath);
                var midiPath = Path.Combine(outDir, baseName + "_basic_pitch.mid");
                NativeMidiWriter.WriteNotes(midiPath, notes, duration);
                emit?.Invoke(new StudioEvent { Type = "log", Text = L10n.F("svc.aiTranscribeDone", notes.Count, midiPath) });
            }
            emit?.Invoke(new StudioEvent { Type = "progress", Value = (i + 1) * 100.0 / urls.Count });
        }
        emit?.Invoke(new StudioEvent { Type = "done", Output = outDir });
    }

    private static async Task LocalFullAsync(StudioTaskRequest request,
        Action<StudioEvent>? emit, CancellationToken cancellationToken)
    {
        var input = request.Path ?? throw new InvalidOperationException(L10n.T("svc.missingInput"));
        var outDir = request.OutDir ?? Path.Combine(StudioTaskRunner.WorkspaceRoot, "本地处理输出");
        if (IsMidi(input))
        {
            var midi = ConvertMidiFile(input, Path.Combine(outDir, "genshin"), request, emit);
            emit?.Invoke(new StudioEvent { Type = "done", Output = outDir, Midi = midi });
            return;
        }

        using var engine = new BasicPitchNative(FindModelPath());
        var result = await TranscribeAndConvertAsync(engine, input, outDir, request, emit, cancellationToken, null);
        emit?.Invoke(new StudioEvent { Type = "done", Output = outDir, Midi = result });
    }

    private static async Task TranscribeOnlyAsync(StudioTaskRequest request,
        Action<StudioEvent>? emit, CancellationToken cancellationToken)
    {
        var input = request.Path ?? throw new InvalidOperationException(L10n.T("svc.missingInput"));
        var outDir = request.OutDir ?? Path.Combine(StudioTaskRunner.WorkspaceRoot, "本地处理输出", "扒谱MIDI");
        Directory.CreateDirectory(outDir);
        if (IsMidi(input))
        {
            var target = Path.Combine(outDir, Path.GetFileNameWithoutExtension(input) + "_copy.mid");
            File.Copy(input, target, true);
            emit?.Invoke(new StudioEvent { Type = "done", Output = outDir, Midi = target });
            return;
        }

        using var engine = new BasicPitchNative(FindModelPath());
        emit?.Invoke(new StudioEvent { Type = "status", Text = L10n.T("svc.inference") });
        var (notes, duration) = await engine.TranscribeAsync(input, cancellationToken: cancellationToken);
        if (notes.Count == 0) throw new InvalidOperationException(L10n.T("svc.noNotesRecognized"));
        var midiPath = Path.Combine(outDir, Path.GetFileNameWithoutExtension(input) + "_basic_pitch.mid");
        NativeMidiWriter.WriteNotes(midiPath, notes, duration);
        emit?.Invoke(new StudioEvent { Type = "done", Output = outDir, Midi = midiPath });
    }

    private static void ConvertMidiOnly(StudioTaskRequest request, Action<StudioEvent>? emit)
    {
        var input = request.Path ?? throw new InvalidOperationException(L10n.T("svc.missingMidiInput"));
        var outDir = request.OutDir ?? Path.Combine(StudioTaskRunner.WorkspaceRoot, "本地处理输出");
        var midi = ConvertMidiFile(input, outDir, request, emit);
        emit?.Invoke(new StudioEvent { Type = "done", Output = outDir, Midi = midi });
    }

    private static string ConvertMidiFile(string input, string outDir, StudioTaskRequest request,
        Action<StudioEvent>? emit)
    {
        if (!IsMidi(input)) throw new InvalidOperationException(L10n.T("svc.midiConvertNeedsMidi"));
        Directory.CreateDirectory(outDir);
        var (parsed, duration) = MidiSequenceReader.Read(input);
        if (parsed.Count == 0) throw new InvalidOperationException(L10n.T("svc.noPlayableNonDrum"));
        var source = parsed.Select(n => new NativeNote(n.Start, n.End, n.Pitch, n.Velocity / 127.0)).ToList();
        var converted = NativeGenshinConverter.Convert(source, duration, ToOptions(request));
        emit?.Invoke(new StudioEvent { Type = "log", Text = DescribeTranspose(converted) });
        var output = Path.Combine(outDir, Path.GetFileNameWithoutExtension(input) + "_genshin.mid");
        NativeMidiWriter.WriteNotes(output, converted.Notes, converted.DurationSeconds, minimumNoteDurationSeconds: 0.03);
        return output;
    }

    private static async Task<string> TranscribeAndConvertAsync(BasicPitchNative engine, string input, string outDir,
        StudioTaskRequest request, Action<StudioEvent>? emit, CancellationToken cancellationToken, string? fileNameHint)
    {
        Directory.CreateDirectory(outDir);
        emit?.Invoke(new StudioEvent { Type = "status", Text = L10n.F("svc.inferenceFile", Path.GetFileName(input)) });
        var (rawNotes, audioDuration) = await engine.TranscribeAsync(input, cancellationToken: cancellationToken);
        if (rawNotes.Count == 0) throw new InvalidOperationException(L10n.T("svc.noNotesRecognized"));

        var duration = Math.Max(audioDuration, rawNotes.Max(n => n.End));
        var baseName = fileNameHint ?? Path.GetFileNameWithoutExtension(input);
        var rawDir = Path.Combine(outDir, "raw");
        var optimizedDir = Path.Combine(outDir, "optimized");
        var genshinDir = Path.Combine(outDir, "genshin");
        Directory.CreateDirectory(rawDir);
        Directory.CreateDirectory(optimizedDir);
        Directory.CreateDirectory(genshinDir);

        var rawMidi = Path.Combine(rawDir, baseName + "_raw.mid");
        NativeMidiWriter.WriteNotes(rawMidi, rawNotes, duration);
        emit?.Invoke(new StudioEvent { Type = "log", Text = L10n.F("svc.rawNotesCount", rawNotes.Count) });

        var optimizedNotes = NativeArrangement.OptimizeNotes(rawNotes, gridMs: 20, minimumMs: 25, mergeGapMs: 10);
        var optimizedMidi = Path.Combine(optimizedDir, baseName + "_optimized.mid");
        NativeMidiWriter.WriteNotes(optimizedMidi, optimizedNotes, duration);
        emit?.Invoke(new StudioEvent { Type = "log", Text = L10n.F("svc.mergeQuantizeDone", optimizedNotes.Count) });

        var converted = NativeGenshinConverter.Convert(optimizedNotes, duration, ToOptions(request));
        if (converted.Notes.Count == 0) throw new InvalidOperationException(L10n.T("svc.noNotesAfterConvert"));
        emit?.Invoke(new StudioEvent { Type = "log", Text = DescribeTranspose(converted) });
        var outputMidi = Path.Combine(genshinDir, baseName + "_genshin.mid");
        NativeMidiWriter.WriteNotes(outputMidi, converted.Notes, converted.DurationSeconds, minimumNoteDurationSeconds: 0.03);
        emit?.Invoke(new StudioEvent
        {
            Type = "log",
            Text = L10n.F("svc.genshinDone", converted.Notes.Count, converted.Scale, outputMidi),
        });
        emit?.Invoke(new StudioEvent { Type = "status", Text = L10n.F("svc.generated", Path.GetFileName(outputMidi)), Midi = outputMidi });
        return outputMidi;
    }

    private static NativeConvertOptions ToOptions(StudioTaskRequest request) => new(
        MelodyOnly: request.MelodyOnly, PreserveDuration: request.PreserveDuration, MinGapMs: request.MinGapMs,
        AutoTranspose: request.AutoTranspose);

    private static string DescribeTranspose(NativeConvertResult result)
    {
        var label = result.TransposeSemitones == 0
            ? L10n.T("svc.keepOriginalKey")
            : L10n.F("svc.transposeSemitones", result.TransposeSemitones);
        return result.RemainingBlackNotes == 0
            ? L10n.F("svc.transposeAllWhite", label)
            : L10n.F("svc.transposeRemainingBlack", label, result.RemainingBlackNotes);
    }

    private static bool IsMidi(string path)
        => path.EndsWith(".mid", StringComparison.OrdinalIgnoreCase) ||
           path.EndsWith(".midi", StringComparison.OrdinalIgnoreCase);

    private static async Task VisualPipelineAsync(StudioTaskRequest request,
        Action<StudioEvent>? emit, CancellationToken cancellationToken)
    {
        var urls = request.Urls ?? new List<string>();
        if (urls.Count == 0) throw new InvalidOperationException(L10n.T("svc.enterAtLeastOneUrl"));
        var work = request.WorkDir ?? Path.Combine(StudioTaskRunner.WorkspaceRoot, "工作区");
        var output = request.OutDir ?? Path.Combine(StudioTaskRunner.WorkspaceRoot, "AI扒谱输出");
        var nameHint = urls.Count == 1 ? SafeBaseName(request.FileNameHint) : null;
        Directory.CreateDirectory(output);
        for (var i = 0; i < urls.Count; i++)
        {
            emit?.Invoke(new StudioEvent { Type = "status", Text = L10n.F("svc.visualProgress", i + 1, urls.Count) });
            var videos = await NativeAudioTools.DownloadMediaAsync(urls[i], Path.Combine(work, "downloads"), true,
                request.CookiesFile, request.Browser, request.AllowPlaylist,
                text => emit?.Invoke(new StudioEvent { Type = "log", Text = text }), cancellationToken);
            foreach (var videoPath in videos)
            {
                await VisualTranscribeFileAsync(videoPath, output, emit, cancellationToken, nameHint);
            }
            emit?.Invoke(new StudioEvent { Type = "progress", Value = (i + 1) * 100.0 / urls.Count });
        }
        emit?.Invoke(new StudioEvent { Type = "done", Output = output });
    }

    private static async Task VisualLocalAsync(StudioTaskRequest request,
        Action<StudioEvent>? emit, CancellationToken cancellationToken)
    {
        var input = request.Path ?? throw new InvalidOperationException(L10n.T("svc.missingInput"));
        var outDir = request.OutDir ?? Path.Combine(StudioTaskRunner.WorkspaceRoot, "本地处理输出");
        Directory.CreateDirectory(outDir);
        await VisualTranscribeFileAsync(input, outDir, emit, cancellationToken, null);
        emit?.Invoke(new StudioEvent { Type = "done", Output = outDir });
    }

    private static async Task VisualTranscribeFileAsync(string videoPath, string outDir,
        Action<StudioEvent>? emit, CancellationToken cancellationToken, string? fileNameHint)
    {
        Directory.CreateDirectory(outDir);
        var result = await VisualTranscriptionService.TranscribeAsync(videoPath, videoPath,
            text => emit?.Invoke(new StudioEvent { Type = "log", Text = text }), cancellationToken);
        var baseName = fileNameHint ?? Path.GetFileNameWithoutExtension(videoPath);
        var midiPath = Path.Combine(outDir, baseName + "_visual.mid");
        NativeMidiWriter.WriteNotes(midiPath, result.Notes, result.Duration, minimumNoteDurationSeconds: 0);
        emit?.Invoke(new StudioEvent { Type = "log", Text = L10n.F("svc.visualDone", result.Notes.Count, midiPath) });
        emit?.Invoke(new StudioEvent { Type = "status", Text = L10n.F("svc.generated", Path.GetFileName(midiPath)), Midi = midiPath });
    }

    private static string? SafeBaseName(string? hint)
    {
        if (string.IsNullOrWhiteSpace(hint)) return null;
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(hint.Where(c => !invalid.Contains(c)).ToArray()).Trim();
        if (cleaned.Length > 120) cleaned = cleaned[..120].Trim();
        return cleaned.Length == 0 ? null : cleaned;
    }

    private static string FindModelPath()
        => FindModelPathOrNull() ?? throw new FileNotFoundException(L10n.T("svc.modelMissingBundled"));

    private static string? FindModelPathOrNull()
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "Assets", "Models", "nmp.onnx"),
            Path.Combine(StudioTaskRunner.WorkspaceRoot, "GenshinMusicStudio.WinUI", "Assets", "Models", "nmp.onnx"),
        };
        return candidates.FirstOrDefault(File.Exists);
    }
}
