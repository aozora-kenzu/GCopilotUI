using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GCopilotUI.Core.Models;
using GCopilotUI.Core.Services;
using GCopilotUI.Core.Services.Abstractions;

namespace GCopilotUI.App.ViewModels;

// ViewModel untuk tab Runtime & Auth (hasil Startup Preflight, biner Copilot CLI, login Device Flow / PAT / BYOK, & kontrol ACP Engine)
public sealed partial class RuntimeAuthViewModel : ObservableObject, IDisposable
{
    private readonly ICopilotBinaryService _binaryService;
    private readonly ICopilotAuthService _authService;
    private readonly IAcpClientService _acpClient;
    private readonly Func<AppSettings> _getSettings;
    private readonly Action<AppSettings> _saveSettings;
    private readonly Func<bool, Task<PreflightCheckResult>> _runPreflightAsync;
    private readonly Func<Task> _startDeviceLoginModalAsync;
    private readonly Func<CancellationToken, Task<bool>> _startEngineAsync;
    private readonly Func<Task> _stopEngineAsync;
    private readonly Action<string, string, ToastKind> _showToast;

    private CancellationTokenSource? _downloadCts;

    [ObservableProperty] private PreflightReadinessState _readiness = PreflightReadinessState.Checking;
    [ObservableProperty] private string _preflightHeadline = "Checking environment...";
    [ObservableProperty] private string _preflightDescription = "Detecting GitHub Copilot CLI binary and authentication status.";

    [ObservableProperty] private bool _isCliInstalled;
    [ObservableProperty] private string _cliVersion = "Not installed";
    [ObservableProperty] private string _cliSource = "None";
    [ObservableProperty] private string _cliPath = string.Empty;
    [ObservableProperty] private string _customCopilotPath = string.Empty;

    [ObservableProperty] private bool _hasPowerShell7;
    [ObservableProperty] private string _powerShellSummary = "Checking...";

    [ObservableProperty] private bool _isInstallingBinary;
    [ObservableProperty] private double _downloadPercent;
    [ObservableProperty] private string _downloadStage = string.Empty;
    [ObservableProperty] private string _lastInstallVerification = string.Empty;
    [ObservableProperty] private bool _isLastInstallError;

    [ObservableProperty] private bool _isAuthenticated;
    [ObservableProperty] private string _authAccountLabel = "Not Signed In";
    [ObservableProperty] private string _authModeLabel = "None";
    [ObservableProperty] private string _authDetail = string.Empty;
    [ObservableProperty] private bool _hasStoredPat;
    [ObservableProperty] private bool _hasStoredByokKey;
    [ObservableProperty] private bool _hasOAuthSession;

    [ObservableProperty] private string _patInput = string.Empty;

    [ObservableProperty] private bool _byokEnabled;
    [ObservableProperty] private string _byokProviderType = "openai";
    [ObservableProperty] private string _byokBaseUrl = string.Empty;
    [ObservableProperty] private string _byokModelName = string.Empty;
    [ObservableProperty] private string _byokWireApi = "completions";
    [ObservableProperty] private string _byokApiKeyInput = string.Empty;

    [ObservableProperty] private AcpEngineState _engineState = AcpEngineState.Stopped;
    [ObservableProperty] private string _engineDetail = "Stopped";
    [ObservableProperty] private string _enginePidText = "-";

    public RuntimeAuthViewModel(
        ICopilotBinaryService binaryService,
        ICopilotAuthService authService,
        IAcpClientService acpClient,
        Func<AppSettings> getSettings,
        Action<AppSettings> saveSettings,
        Func<bool, Task<PreflightCheckResult>> runPreflightAsync,
        Func<Task> startDeviceLoginModalAsync,
        Func<CancellationToken, Task<bool>> startEngineAsync,
        Func<Task> stopEngineAsync,
        Action<string, string, ToastKind> showToast)
    {
        _binaryService = binaryService;
        _authService = authService;
        _acpClient = acpClient;
        _getSettings = getSettings;
        _saveSettings = saveSettings;
        _runPreflightAsync = runPreflightAsync;
        _startDeviceLoginModalAsync = startDeviceLoginModalAsync;
        _startEngineAsync = startEngineAsync;
        _stopEngineAsync = stopEngineAsync;
        _showToast = showToast;

        _acpClient.StateChanged += OnEngineStateChanged;
    }

    public ObservableCollection<PreflightCheckItem> PreflightItems { get; } = [];
    public IReadOnlyList<string> ByokProviderTypes { get; } = ["openai", "anthropic", "azure"];
    public IReadOnlyList<string> ByokWireApis { get; } = ["completions", "responses"];

    public Func<Task<string?>>? BrowseExeDialogAsync { get; set; }

    public bool IsEngineRunning => EngineState == AcpEngineState.Running;
    public bool CanStartOrRestartEngine => EngineState != AcpEngineState.Starting;
    public bool HasInstallVerification => !string.IsNullOrWhiteSpace(LastInstallVerification);

    partial void OnEngineStateChanged(AcpEngineState value)
    {
        OnPropertyChanged(nameof(IsEngineRunning));
        OnPropertyChanged(nameof(CanStartOrRestartEngine));
    }

    partial void OnLastInstallVerificationChanged(string value) => OnPropertyChanged(nameof(HasInstallVerification));

    public void CancelPendingDownloads()
    {
        try
        {
            _downloadCts?.Cancel();
        }
        catch
        {
            // Abaikan error cancel saat shutdown
        }
    }

    public void Dispose()
    {
        _acpClient.StateChanged -= OnEngineStateChanged;
        CancelPendingDownloads();
    }

    public void LoadSettings()
    {
        var s = _getSettings();
        CustomCopilotPath = s.CustomCopilotPath;
        ByokEnabled = s.Byok.Enabled;
        ByokProviderType = string.IsNullOrWhiteSpace(s.Byok.ProviderType) ? "openai" : s.Byok.ProviderType;
        ByokBaseUrl = s.Byok.BaseUrl;
        ByokModelName = s.Byok.ModelName;
        ByokWireApi = string.IsNullOrWhiteSpace(s.Byok.WireApi) ? "completions" : s.Byok.WireApi;
    }

    public void ApplyPreflightResult(PreflightCheckResult result)
    {
        Readiness = result.Readiness;
        PreflightHeadline = result.Headline;
        PreflightDescription = result.Description;

        PreflightItems.Clear();
        foreach (var item in result.Items)
        {
            PreflightItems.Add(item);
        }

        IsCliInstalled = result.BinaryStatus.IsInstalled;
        CliVersion = result.BinaryStatus.IsInstalled ? result.BinaryStatus.Version : "Not installed";
        CliSource = result.BinaryStatus.SourceKind.ToString();
        CliPath = result.BinaryStatus.ExecutablePath;

        HasPowerShell7 = result.BinaryStatus.HasPowerShell7;
        PowerShellSummary = result.BinaryStatus.HasPowerShell7
            ? $"PowerShell {result.BinaryStatus.PowerShellVersion}"
            : string.IsNullOrWhiteSpace(result.BinaryStatus.PowerShellVersion)
                ? "Not detected"
                : $"{result.BinaryStatus.PowerShellVersion} (pwsh 7 recommended)";

        IsAuthenticated = result.AuthStatus.IsAuthenticated;
        AuthAccountLabel = result.AuthStatus.AccountLabel;
        AuthModeLabel = result.AuthStatus.ActiveMode.ToString();
        AuthDetail = result.AuthStatus.Detail;
        HasStoredPat = result.AuthStatus.HasStoredPat;
        HasStoredByokKey = result.AuthStatus.HasStoredByokKey;
        HasOAuthSession = result.AuthStatus.HasOAuthSession;
    }

    [RelayCommand]
    public async Task RecheckEnvironmentAsync()
    {
        await _runPreflightAsync(false).ConfigureAwait(true);
    }

    [RelayCommand]
    public async Task InstallOrUpdatePortableCliAsync()
    {
        if (IsInstallingBinary)
        {
            return;
        }

        IsInstallingBinary = true;
        DownloadPercent = 2;
        DownloadStage = "Preparing download...";
        _downloadCts = new CancellationTokenSource();

        try
        {
            var progress = new Progress<BinaryDownloadProgress>(p =>
            {
                Dispatcher.UIThread.Post(() =>
                {
                    DownloadPercent = p.Percentage;
                    DownloadStage = p.Stage;
                });
            });

            var result = await _binaryService.InstallOrUpdatePortableAsync(progress, _downloadCts.Token).ConfigureAwait(true);
            if (result.Success)
            {
                IsLastInstallError = false;
                LastInstallVerification = result.ChecksumVerified && !string.IsNullOrWhiteSpace(result.Sha256Hash)
                    ? $"SHA-256 verified: {result.Sha256Hash[..Math.Min(16, result.Sha256Hash.Length)]}..."
                    : result.Message;
                _showToast("Copilot CLI Installed", result.Message, ToastKind.Success);
                await _runPreflightAsync(false).ConfigureAwait(true);
            }
            else
            {
                IsLastInstallError = true;
                LastInstallVerification = result.Message;
                _showToast("Install Failed", result.Message, ToastKind.Error);
            }
        }
        finally
        {
            IsInstallingBinary = false;
            _downloadCts?.Dispose();
            _downloadCts = null;
        }
    }

    [RelayCommand]
    private void CancelBinaryInstall()
    {
        _downloadCts?.Cancel();
    }

    [RelayCommand]
    public async Task BrowseCustomBinaryAsync()
    {
        if (BrowseExeDialogAsync is null)
        {
            return;
        }

        var path = await BrowseExeDialogAsync().ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        CustomCopilotPath = path;
        await SaveCustomBinaryPathAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task SaveCustomBinaryPathAsync()
    {
        var settings = _getSettings();
        settings.CustomCopilotPath = (CustomCopilotPath ?? string.Empty).Trim();
        _saveSettings(settings);
        await _runPreflightAsync(false).ConfigureAwait(true);
        _showToast("Binary Path Updated", "Re-evaluated Copilot CLI binary location.", ToastKind.Info);
    }

    [RelayCommand]
    public async Task SignInDeviceCodeAsync()
    {
        await _startDeviceLoginModalAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task SignOutOAuthAsync()
    {
        var ok = await _authService.SignOutOAuthAsync(CliPath).ConfigureAwait(true);
        if (ok)
        {
            _showToast("Signed Out", "Portable GitHub OAuth session cleared.", ToastKind.Info);
            await _runPreflightAsync(false).ConfigureAwait(true);
        }
        else
        {
            _showToast("Sign Out Error", "Failed to clear OAuth session.", ToastKind.Error);
        }
    }

    [RelayCommand]
    private async Task SavePatAsync()
    {
        var token = (PatInput ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(token))
        {
            _showToast("Token Empty", "Paste a GitHub Fine-Grained PAT with Copilot Requests permission.", ToastKind.Warning);
            return;
        }

        _authService.SavePat(token);
        PatInput = string.Empty;

        var settings = _getSettings();
        settings.PreferredAuthMode = AuthMode.FineGrainedPat;
        _saveSettings(settings);

        await _runPreflightAsync(false).ConfigureAwait(true);
        _showToast("PAT Saved", "Encrypted with Windows DPAPI and stored in data/secrets.dat.", ToastKind.Success);
    }

    [RelayCommand]
    private async Task ClearPatAsync()
    {
        _authService.ClearPat();
        var settings = _getSettings();
        if (settings.PreferredAuthMode == AuthMode.FineGrainedPat)
        {
            settings.PreferredAuthMode = AuthMode.OAuthDeviceFlow;
            _saveSettings(settings);
        }

        await _runPreflightAsync(false).ConfigureAwait(true);
        _showToast("PAT Cleared", "Removed stored GitHub PAT.", ToastKind.Info);
    }

    [RelayCommand]
    private async Task SaveByokConfigAsync()
    {
        var baseUrl = (ByokBaseUrl ?? string.Empty).Trim();
        if (ByokEnabled &&
            (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var parsedUri) ||
             parsedUri.Scheme is not ("http" or "https")))
        {
            _showToast("Invalid Base URL", "Enter a valid http:// or https:// provider Base URL.", ToastKind.Warning);
            return;
        }

        var settings = _getSettings();
        settings.Byok.Enabled = ByokEnabled;
        settings.Byok.ProviderType = string.IsNullOrWhiteSpace(ByokProviderType) ? "openai" : ByokProviderType.Trim();
        settings.Byok.BaseUrl = baseUrl;
        settings.Byok.ModelName = (ByokModelName ?? string.Empty).Trim();
        settings.Byok.WireApi = string.IsNullOrWhiteSpace(ByokWireApi) ? "completions" : ByokWireApi.Trim();

        if (!string.IsNullOrWhiteSpace(ByokApiKeyInput))
        {
            _authService.SaveByokApiKey(ByokApiKeyInput.Trim());
            ByokApiKeyInput = string.Empty;
        }

        if (ByokEnabled)
        {
            settings.PreferredAuthMode = AuthMode.ByokProvider;
        }
        else if (settings.PreferredAuthMode == AuthMode.ByokProvider)
        {
            settings.PreferredAuthMode = !string.IsNullOrWhiteSpace(_authService.GetPat())
                ? AuthMode.FineGrainedPat
                : AuthMode.OAuthDeviceFlow;
        }
        _saveSettings(settings);

        await _runPreflightAsync(false).ConfigureAwait(true);
        _showToast("BYOK Saved", "Provider configuration updated.", ToastKind.Success);
    }

    [RelayCommand]
    private async Task ClearByokKeyAsync()
    {
        _authService.ClearByokApiKey();
        ByokEnabled = false;

        var settings = _getSettings();
        settings.Byok.Enabled = false;
        if (settings.PreferredAuthMode == AuthMode.ByokProvider)
        {
            settings.PreferredAuthMode = !string.IsNullOrWhiteSpace(_authService.GetPat())
                ? AuthMode.FineGrainedPat
                : AuthMode.OAuthDeviceFlow;
        }
        _saveSettings(settings);

        await _runPreflightAsync(false).ConfigureAwait(true);
        _showToast("BYOK Key Cleared", "Removed stored BYOK API key.", ToastKind.Info);
    }

    [RelayCommand]
    private async Task StartOrRestartEngineAsync()
    {
        if (!CanStartOrRestartEngine)
        {
            return;
        }

        if (IsEngineRunning)
        {
            await _stopEngineAsync().ConfigureAwait(true);
        }

        await _startEngineAsync(CancellationToken.None).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task StopEngineAsync()
    {
        await _stopEngineAsync().ConfigureAwait(true);
    }

    private void OnEngineStateChanged(AcpEngineState state, string? detail)
    {
        var pidText = _acpClient.ActiveProcessId?.ToString() ?? "-";
        Dispatcher.UIThread.Post(() =>
        {
            EngineState = state;
            EngineDetail = string.IsNullOrWhiteSpace(detail) ? state.ToString() : detail;
            EnginePidText = pidText;
        });
    }
}
