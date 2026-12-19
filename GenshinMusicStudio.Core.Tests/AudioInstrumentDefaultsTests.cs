using Xunit;

namespace GenshinMusicStudio.Core.Tests;

public sealed class AudioInstrumentDefaultsTests
{
    [Fact]
    public void Resolve_MissingSelectionUsesDefaultLyre()
    {
        using var root = new TemporaryDirectory();
        var lyre = root.CreateDirectory("Lyre");

        var resolved = AudioInstrumentDefaults.Resolve(null, root.Path);

        Assert.Equal(lyre, resolved);
    }

    [Fact]
    public void Resolve_ExplicitEmptySelectionKeepsWindowsSynthesizer()
    {
        using var root = new TemporaryDirectory();
        root.CreateDirectory("Lyre");

        var resolved = AudioInstrumentDefaults.Resolve(string.Empty, root.Path);

        Assert.Equal(string.Empty, resolved);
    }

    [Fact]
    public void Resolve_OldBuildPathUsesCurrentBundledLyre()
    {
        using var root = new TemporaryDirectory();
        var lyre = root.CreateDirectory("Lyre");
        var oldBuild = Path.Combine(root.Path, "old-build", "Assets", "Instruments", "Lyre");
        Directory.CreateDirectory(oldBuild);

        var resolved = AudioInstrumentDefaults.Resolve(oldBuild, root.Path);

        Assert.Equal(lyre, resolved);
    }

    [Fact]
    public void Resolve_UnknownSavedDirectoryKeepsExternalInstrument()
    {
        using var root = new TemporaryDirectory();
        root.CreateDirectory("Lyre");
        var external = Path.Combine(root.Path, "external", "Custom");
        Directory.CreateDirectory(external);

        var resolved = AudioInstrumentDefaults.Resolve(external, root.Path);

        Assert.Equal(external, resolved);
    }

    [Fact]
    public void BundledBanquetDrum_IsAvailableWithSameFourKeySamplesAsFestiveDrum()
    {
        var repoRoot = FindRepoRoot();
        var instrumentsRoot = Path.Combine(
            repoRoot,
            "GenshinMusicStudio.WinUI",
            "Assets",
            "Instruments");
        var festive = Path.Combine(instrumentsRoot, "DunDun");
        var banquet = Path.Combine(instrumentsRoot, "BanquetDrum");

        foreach (var folder in new[] { festive, banquet })
        {
            Assert.True(Directory.Exists(folder), folder);
            var meta = File.ReadAllText(Path.Combine(folder, "meta.json"));
            Assert.Contains("\"shape\": \"genshin-1x4\"", meta);
            Assert.True(File.Exists(Path.Combine(folder, "0.mp3")));
            Assert.True(File.Exists(Path.Combine(folder, "1.mp3")));
        }

        // 绮筵之鼓与荒泷·盛世豪鼓同音，直接使用同一套咔/咚采样。
        Assert.Equal(
            File.ReadAllBytes(Path.Combine(festive, "0.mp3")),
            File.ReadAllBytes(Path.Combine(banquet, "0.mp3")));
        Assert.Equal(
            File.ReadAllBytes(Path.Combine(festive, "1.mp3")),
            File.ReadAllBytes(Path.Combine(banquet, "1.mp3")));
    }

    private static string FindRepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "GenshinMusicStudio.WinUI")))
            {
                return directory.FullName;
            }
            directory = directory.Parent;
        }
        throw new InvalidOperationException("Repository root not found.");
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public TemporaryDirectory()
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "GenshinMusicStudio.Tests",
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public string CreateDirectory(string name)
        {
            var path = System.IO.Path.Combine(Path, name);
            Directory.CreateDirectory(path);
            return path;
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, recursive: true);
            }
            catch
            {
            }
        }
    }
}
