using GCopilotUI.Core.Models;
using GCopilotUI.Core.Services;
using Xunit;

namespace GCopilotUI.Core.Tests;

public sealed class PortableStorageTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"gcopilot-storage-{Guid.NewGuid():N}");

    [Fact]
    public void EnsureDirectories_CreatesFullPortableLayoutUnderDataFolder()
    {
        var storage = new PortableStorageService(_tempRoot);
        storage.EnsureDirectories();

        Assert.True(Directory.Exists(storage.DataDirectory));
        Assert.True(Directory.Exists(storage.BinDirectory));
        Assert.True(Directory.Exists(storage.CopilotHomeDirectory));
        Assert.True(Directory.Exists(storage.SessionsDirectory));
        Assert.True(Directory.Exists(storage.LogsDirectory));
        Assert.StartsWith(storage.DataDirectory, storage.PastedImagesDirectory, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith(storage.DataDirectory, storage.SettingsFilePath, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith(storage.DataDirectory, storage.SecretsFilePath, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith(storage.DataDirectory, storage.WindowStateFilePath, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SaveAndLoadSettings_RoundTripsValuesAndFallsBackWhenCorrupt()
    {
        var storage = new PortableStorageService(_tempRoot);
        var original = new AppSettings
        {
            DefaultModel = "claude-sonnet-4.5",
            DefaultReasoningEffort = "high",
            ApprovalPolicy = ToolApprovalPolicy.ReadOnlyAuto,
            TransportMode = AcpTransportMode.Tcp,
            TcpPort = 4123,
            ShowSetupModalOnStartup = false,
            EnableSandbox = true,
            ForceSmoothAnimations = false,
            ReducedMotion = true
        };

        storage.SaveSettings(original);
        var loaded = storage.LoadSettings();

        Assert.Equal("claude-sonnet-4.5", loaded.DefaultModel);
        Assert.Equal("high", loaded.DefaultReasoningEffort);
        Assert.Equal(ToolApprovalPolicy.ReadOnlyAuto, loaded.ApprovalPolicy);
        Assert.Equal(AcpTransportMode.Tcp, loaded.TransportMode);
        Assert.Equal(4123, loaded.TcpPort);
        Assert.False(loaded.ShowSetupModalOnStartup);
        Assert.True(loaded.EnableSandbox);
        Assert.False(loaded.ForceSmoothAnimations);
        Assert.True(loaded.ReducedMotion);

        // Uji fallback aman saat settings.json rusak
        File.WriteAllText(storage.SettingsFilePath, "{ broken json");
        var fallback = storage.LoadSettings();
        Assert.NotNull(fallback);
        Assert.Equal(ToolApprovalPolicy.AskEveryTime, fallback.ApprovalPolicy);
    }

    [Fact]
    public void SaveAndLoadWindowState_PreservesCoordinatesAndMaximizedState()
    {
        var storage = new PortableStorageService(_tempRoot);
        storage.SaveWindowState(new WindowStateData
        {
            X = 120,
            Y = 80,
            Width = 1440,
            Height = 900,
            IsMaximized = true
        });

        var loaded = storage.LoadWindowState();
        Assert.Equal(120, loaded.X);
        Assert.Equal(80, loaded.Y);
        Assert.Equal(1440, loaded.Width);
        Assert.Equal(900, loaded.Height);
        Assert.True(loaded.IsMaximized);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            try { Directory.Delete(_tempRoot, recursive: true); } catch { }
        }
    }
}
