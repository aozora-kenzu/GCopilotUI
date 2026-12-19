using GCopilotUI.Core.Models;
using GCopilotUI.Core.Services;
using GCopilotUI.Core.Services.Abstractions;
using Xunit;

namespace GCopilotUI.Core.Tests;

public sealed class StartupPreflightServiceTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"gcopilot-preflight-{Guid.NewGuid():N}");

    [Fact]
    public async Task RunAsync_WhenCliMissing_ReturnsCliMissingWithActionItems()
    {
        var storage = new PortableStorageService(_tempRoot);
        var logger = new LogService(storage);
        var binary = new StubBinaryService(new BinaryStatusInfo
        {
            IsInstalled = false,
            SourceKind = BinarySourceKind.None,
            HasPowerShell7 = false,
            PowerShellVersion = "Windows PowerShell 5.1"
        });
        var auth = new StubAuthService(new AuthStatusInfo
        {
            IsAuthenticated = false,
            ActiveMode = AuthMode.None
        });

        var svc = new StartupPreflightService(binary, auth, logger);
        var result = await svc.RunAsync(new AppSettings());

        Assert.Equal(PreflightReadinessState.CliMissing, result.Readiness);
        Assert.True(result.RequiresUserAction);
        Assert.Equal(3, result.Items.Count);
        Assert.Contains(result.Items, i => i.Key == "copilot-cli" && i.State == PreflightItemState.ActionRequired);
        Assert.Contains(result.Items, i => i.Key == "powershell" && i.State == PreflightItemState.Warning);
    }

    [Fact]
    public async Task RunAsync_WhenCliInstalledButNotSignedIn_ReturnsAuthRequired()
    {
        var storage = new PortableStorageService(_tempRoot);
        var logger = new LogService(storage);
        var binary = new StubBinaryService(new BinaryStatusInfo
        {
            IsInstalled = true,
            Version = "1.2.3",
            SourceKind = BinarySourceKind.Portable,
            ExecutablePath = storage.PortableCopilotExecutablePath,
            HasPowerShell7 = true,
            PowerShellVersion = "7.5.0"
        });
        var auth = new StubAuthService(new AuthStatusInfo
        {
            IsAuthenticated = false,
            ActiveMode = AuthMode.None
        });

        var svc = new StartupPreflightService(binary, auth, logger);
        var result = await svc.RunAsync(new AppSettings());

        Assert.Equal(PreflightReadinessState.AuthRequired, result.Readiness);
        Assert.True(result.RequiresUserAction);
        Assert.Contains(result.Items, i => i.Key == "copilot-cli" && i.State == PreflightItemState.Ok);
        Assert.Contains(result.Items, i => i.Key == "authentication" && i.State == PreflightItemState.ActionRequired);
        Assert.Contains(result.Items, i => i.Key == "powershell" && i.State == PreflightItemState.Ok);
    }

    [Theory]
    [InlineData(AuthMode.OAuthDeviceFlow, "GitHub OAuth (@octocat)")]
    [InlineData(AuthMode.FineGrainedPat, "Fine-Grained PAT (DPAPI)")]
    [InlineData(AuthMode.ByokProvider, "BYOK (openai)")]
    public async Task RunAsync_WhenCliAndAuthReady_ReturnsReadyAcrossAuthModes(AuthMode mode, string accountLabel)
    {
        var storage = new PortableStorageService(_tempRoot);
        var logger = new LogService(storage);
        var binary = new StubBinaryService(new BinaryStatusInfo
        {
            IsInstalled = true,
            Version = "1.4.0",
            SourceKind = BinarySourceKind.SystemPath,
            ExecutablePath = "copilot.exe",
            HasPowerShell7 = true,
            PowerShellVersion = "7.5.1"
        });
        var auth = new StubAuthService(new AuthStatusInfo
        {
            IsAuthenticated = true,
            ActiveMode = mode,
            AccountLabel = accountLabel
        });

        var svc = new StartupPreflightService(binary, auth, logger);
        var result = await svc.RunAsync(new AppSettings());

        Assert.Equal(PreflightReadinessState.Ready, result.Readiness);
        Assert.False(result.RequiresUserAction);
        Assert.All(result.Items, item => Assert.Equal(PreflightItemState.Ok, item.State));
        Assert.Contains(accountLabel, result.Description);
    }

    [Fact]
    public async Task RunAsync_WhenDetectorThrows_ReturnsErrorStateGracefully()
    {
        var storage = new PortableStorageService(_tempRoot);
        var logger = new LogService(storage);
        var binary = new ThrowingBinaryService();
        var auth = new StubAuthService(new AuthStatusInfo());

        var svc = new StartupPreflightService(binary, auth, logger);
        var result = await svc.RunAsync(new AppSettings());

        Assert.Equal(PreflightReadinessState.Error, result.Readiness);
        Assert.Single(result.Items);
        Assert.Equal(PreflightItemState.Error, result.Items[0].State);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            try { Directory.Delete(_tempRoot, recursive: true); } catch { }
        }
    }

    private sealed class StubBinaryService(BinaryStatusInfo status) : ICopilotBinaryService
    {
        public Task<BinaryStatusInfo> DetectAsync(string? customPath = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(status);

        public Task<CopilotReleaseInfo?> GetLatestReleaseAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<CopilotReleaseInfo?>(null);

        public Task<BinaryInstallResult> InstallOrUpdatePortableAsync(
            IProgress<BinaryDownloadProgress>? progress = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new BinaryInstallResult { Success = true });
    }

    private sealed class ThrowingBinaryService : ICopilotBinaryService
    {
        public Task<BinaryStatusInfo> DetectAsync(string? customPath = null, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Simulated disk read error");

        public Task<CopilotReleaseInfo?> GetLatestReleaseAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<CopilotReleaseInfo?>(null);

        public Task<BinaryInstallResult> InstallOrUpdatePortableAsync(
            IProgress<BinaryDownloadProgress>? progress = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new BinaryInstallResult { Success = false });
    }

    private sealed class StubAuthService(AuthStatusInfo status) : ICopilotAuthService
    {
        public Task<AuthStatusInfo> CheckAuthStatusAsync(
            BinaryStatusInfo binaryStatus,
            AppSettings settings,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(status);

        public Task<DeviceLoginResult> RunDeviceCodeLoginAsync(
            string copilotExecutablePath,
            Action<DeviceCodeInfo> onDeviceCodeReceived,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new DeviceLoginResult { Success = true });

        public void SavePat(string token) { }
        public void ClearPat() { }
        public string? GetPat() => null;
        public string? GetPortableOAuthAccount() => null;
        public string? TryReadPortableOAuthToken() => null;
        public void SaveByokApiKey(string apiKey) { }
        public void ClearByokApiKey() { }
        public string? GetByokApiKey() => null;
        public Task<bool> SignOutOAuthAsync(string? copilotExecutablePath, CancellationToken cancellationToken = default) =>
            Task.FromResult(true);
        public Dictionary<string, string> BuildChildEnvironmentVariables(AppSettings settings) => new();
    }
}
