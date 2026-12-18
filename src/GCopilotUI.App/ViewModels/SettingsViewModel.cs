using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GCopilotUI.Core.Models;
using GCopilotUI.Core.Services;

namespace GCopilotUI.App.ViewModels;

// ViewModel untuk tab Settings (approval policy, startup guided check, animasi, default model/effort, transport, data dir, update & About)
public sealed partial class SettingsViewModel : ObservableObject
{
    public static string CurrentAppVersion => AppVersionInfo.CurrentVersion;

    private readonly PortableStorageService _storage;
    private readonly GitHubUpdateService _updateService;
    private readonly Func<AppSettings> _getSettings;
    private readonly Action<AppSettings> _saveSettings;
    private readonly Action<ToolApprovalPolicy> _applyApprovalPolicy;
    private readonly Action<bool, bool> _applyAnimationPreferences;
    private readonly Action _onSettingsSaved;
    private readonly Action _openAboutModal;
    private readonly Action<string, string, ToastKind> _showToast;
    private readonly Action _testNotification;
    private readonly Action _prepareForRestart;
    private readonly Action _requestAppExit;

    private AppUpdateCheckResult? _latestUpdateResult;
    private bool _isLoadingSettings;

    [ObservableProperty] private ToolApprovalPolicy _approvalPolicy = ToolApprovalPolicy.AskEveryTime;
    [ObservableProperty] private AcpTransportMode _transportMode = AcpTransportMode.Stdio;
    [ObservableProperty] private string _tcpPortText = "3099";
    [ObservableProperty] private string _defaultModel = string.Empty;
    [ObservableProperty] private string _defaultReasoningEffort = "medium";
    [ObservableProperty] private bool _showSetupModalOnStartup = true;
    [ObservableProperty] private bool _autoStartEngineWhenReady;
    [ObservableProperty] private bool _enableDesktopNotifications = true;
    [ObservableProperty] private bool _enableNotificationSound = true;
    [ObservableProperty] private bool _notifyOnlyWhenUnfocused = true;
    [ObservableProperty] private bool _forceSmoothAnimations = true;
    [ObservableProperty] private bool _reducedMotion;
    [ObservableProperty] private bool _autoCheckUpdatesOnStartup = true;
    [ObservableProperty] private bool _isCheckingUpdate;
    [ObservableProperty] private bool _isUpdatingApp;
    [ObservableProperty] private bool _canSelfUpdate;
    [ObservableProperty] private string _updateStatusMessage = $"Installed version: v{AppVersionInfo.CurrentVersion}";
    [ObservableProperty] private string _latestReleaseUrl = string.Empty;

    public SettingsViewModel(
        PortableStorageService storage,
        GitHubUpdateService updateService,
        Func<AppSettings> getSettings,
        Action<AppSettings> saveSettings,
        Action<ToolApprovalPolicy> applyApprovalPolicy,
        Action<bool, bool> applyAnimationPreferences,
        Action onSettingsSaved,
        Action openAboutModal,
        Action<string, string, ToastKind> showToast,
        Action testNotification,
        Action prepareForRestart,
        Action requestAppExit)
    {
        _storage = storage;
        _updateService = updateService;
        _getSettings = getSettings;
        _saveSettings = saveSettings;
        _applyApprovalPolicy = applyApprovalPolicy;
        _applyAnimationPreferences = applyAnimationPreferences;
        _onSettingsSaved = onSettingsSaved;
        _openAboutModal = openAboutModal;
        _showToast = showToast;
        _testNotification = testNotification;
        _prepareForRestart = prepareForRestart;
        _requestAppExit = requestAppExit;
    }

    public IReadOnlyList<ToolApprovalPolicy> ApprovalPolicies { get; } =
    [
        ToolApprovalPolicy.AskEveryTime,
        ToolApprovalPolicy.ReadOnlyAuto,
        ToolApprovalPolicy.AutoApprove
    ];

    public IReadOnlyList<AcpTransportMode> TransportModes { get; } =
    [
        AcpTransportMode.Stdio,
        AcpTransportMode.Tcp
    ];

    public IReadOnlyList<string> ReasoningEfforts { get; } = ["low", "medium", "high", "xhigh", "max"];

    public string DataDirectoryPath => _storage.DataDirectory;
    public string CopilotHomeDirectoryPath => _storage.CopilotHomeDirectory;
    public bool IsTcpTransport => TransportMode == AcpTransportMode.Tcp;
    public bool HasReleaseUrl => !string.IsNullOrWhiteSpace(LatestReleaseUrl);

    public Action<string>? OpenPathInExplorer { get; set; }
    public Action<string>? OpenUrlInBrowser { get; set; }

    partial void OnTransportModeChanged(AcpTransportMode value) => OnPropertyChanged(nameof(IsTcpTransport));
    partial void OnLatestReleaseUrlChanged(string value) => OnPropertyChanged(nameof(HasReleaseUrl));

    partial void OnForceSmoothAnimationsChanged(bool value)
    {
        if (_isLoadingSettings)
        {
            return;
        }

        var (nextForce, nextReduced) = AnimationPolicyHelper.ApplyForceSmoothToggle(value, ReducedMotion);
        _isLoadingSettings = true;
        try
        {
            ForceSmoothAnimations = nextForce;
            ReducedMotion = nextReduced;
        }
        finally
        {
            _isLoadingSettings = false;
        }

        PersistAndApplyAnimationSettings();
    }

    partial void OnReducedMotionChanged(bool value)
    {
        if (_isLoadingSettings)
        {
            return;
        }

        var (nextForce, nextReduced) = AnimationPolicyHelper.ApplyReducedMotionToggle(value, ForceSmoothAnimations);
        _isLoadingSettings = true;
        try
        {
            ForceSmoothAnimations = nextForce;
            ReducedMotion = nextReduced;
        }
        finally
        {
            _isLoadingSettings = false;
        }

        PersistAndApplyAnimationSettings();
    }

    partial void OnAutoCheckUpdatesOnStartupChanged(bool value)
    {
        if (_isLoadingSettings)
        {
            return;
        }

        var s = _getSettings();
        s.AutoCheckUpdatesOnStartup = value;
        _saveSettings(s);
    }

    private void PersistAndApplyAnimationSettings()
    {
        var s = _getSettings();
        s.ForceSmoothAnimations = ForceSmoothAnimations;
        s.ReducedMotion = ReducedMotion;
        _saveSettings(s);
        _applyAnimationPreferences(ForceSmoothAnimations, ReducedMotion);
    }

    public void LoadFromSettings()
    {
        var s = _getSettings();
        AnimationPolicyHelper.Normalize(s);

        _isLoadingSettings = true;
        try
        {
            ApprovalPolicy = s.ApprovalPolicy;
            TransportMode = s.TransportMode;
            TcpPortText = Math.Clamp(s.TcpPort, 1024, 65535).ToString();
            DefaultModel = s.DefaultModel;
            DefaultReasoningEffort = string.IsNullOrWhiteSpace(s.DefaultReasoningEffort) ? "medium" : s.DefaultReasoningEffort;
            ShowSetupModalOnStartup = s.ShowSetupModalOnStartup;
            AutoStartEngineWhenReady = s.AutoStartEngineWhenReady;
            EnableDesktopNotifications = s.EnableDesktopNotifications;
            EnableNotificationSound = s.EnableNotificationSound;
            NotifyOnlyWhenUnfocused = s.NotifyOnlyWhenUnfocused;
            ForceSmoothAnimations = s.ForceSmoothAnimations;
            ReducedMotion = s.ReducedMotion;
            AutoCheckUpdatesOnStartup = s.AutoCheckUpdatesOnStartup;
        }
        finally
        {
            _isLoadingSettings = false;
        }

        _applyAnimationPreferences(ForceSmoothAnimations, ReducedMotion);
    }

    [RelayCommand]
    private void TestNotification()
    {
        var s = _getSettings();
        s.EnableDesktopNotifications = EnableDesktopNotifications;
        s.EnableNotificationSound = EnableNotificationSound;
        s.NotifyOnlyWhenUnfocused = NotifyOnlyWhenUnfocused;
        s.AutoCheckUpdatesOnStartup = AutoCheckUpdatesOnStartup;
        _saveSettings(s);
        _testNotification();
    }

    [RelayCommand]
    private void SaveSettings()
    {
        var parsedPort = int.TryParse(TcpPortText?.Trim(), out var portVal) ? portVal : 3099;
        var clampedPort = Math.Clamp(parsedPort, 1024, 65535);
        TcpPortText = clampedPort.ToString();

        var s = _getSettings();
        s.ApprovalPolicy = ApprovalPolicy;
        s.TransportMode = TransportMode;
        s.TcpPort = clampedPort;
        s.DefaultModel = (DefaultModel ?? string.Empty).Trim();
        s.DefaultReasoningEffort = string.IsNullOrWhiteSpace(DefaultReasoningEffort) ? "medium" : DefaultReasoningEffort.Trim();
        s.ShowSetupModalOnStartup = ShowSetupModalOnStartup;
        s.AutoStartEngineWhenReady = AutoStartEngineWhenReady;
        s.EnableDesktopNotifications = EnableDesktopNotifications;
        s.EnableNotificationSound = EnableNotificationSound;
        s.NotifyOnlyWhenUnfocused = NotifyOnlyWhenUnfocused;
        s.ForceSmoothAnimations = ForceSmoothAnimations;
        s.ReducedMotion = ReducedMotion;
        s.AutoCheckUpdatesOnStartup = AutoCheckUpdatesOnStartup;
        AnimationPolicyHelper.Normalize(s);

        _saveSettings(s);
        _applyApprovalPolicy(s.ApprovalPolicy);
        _applyAnimationPreferences(s.ForceSmoothAnimations, s.ReducedMotion);
        _onSettingsSaved();
        _showToast("Settings Saved", "Portable settings saved to data/settings.json.", ToastKind.Success);
    }

    [RelayCommand]
    private void OpenDataFolder()
    {
        _storage.EnsureDirectories();
        OpenPathInExplorer?.Invoke(_storage.DataDirectory);
    }

    public void ApplyUpdateResult(AppUpdateCheckResult result)
    {
        _latestUpdateResult = result;
        UpdateStatusMessage = result.Message;
        LatestReleaseUrl = result.UpdateAvailable ? result.ReleaseUrl : string.Empty;
        CanSelfUpdate = result.CanSelfUpdate;
    }

    [RelayCommand]
    private async Task CheckForUpdatesAsync()
    {
        if (IsCheckingUpdate || IsUpdatingApp)
        {
            return;
        }

        IsCheckingUpdate = true;
        UpdateStatusMessage = "Checking GitHub Releases...";
        try
        {
            var result = await _updateService.CheckForUpdatesAsync(CurrentAppVersion).ConfigureAwait(true);
            ApplyUpdateResult(result);

            _showToast(
                result.UpdateAvailable ? "Update Available" : "Update Check",
                result.Message,
                result.UpdateAvailable ? ToastKind.Success : ToastKind.Info);
        }
        finally
        {
            IsCheckingUpdate = false;
        }
    }

    [RelayCommand]
    private async Task UpdateAndRestartAsync()
    {
        if (IsUpdatingApp || _latestUpdateResult is not { CanSelfUpdate: true } update)
        {
            return;
        }

        var currentExe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(currentExe) ||
            !currentExe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(Path.GetFileName(currentExe), "dotnet.exe", StringComparison.OrdinalIgnoreCase))
        {
            _showToast("Self-Update Unavailable", "Self-replace update is only available when running the published GCopilotUI.exe.", ToastKind.Warning);
            return;
        }

        IsUpdatingApp = true;
        try
        {
            var updatesDir = Path.Combine(_storage.DataDirectory, "updates");
            var progress = new Progress<string>(msg => UpdateStatusMessage = msg);
            var stagedExe = await _updateService.DownloadAndVerifyUpdateAsync(update, updatesDir, progress).ConfigureAwait(true);

            UpdateStatusMessage = $"Applying update v{update.LatestVersion} and restarting...";
            // Lepaskan mutex single-instance sebelum menutup aplikasi agar proses baru tidak pernah terblokir
            _prepareForRestart();
            GitHubUpdateService.LaunchSelfReplaceUpdater(updatesDir, Environment.ProcessId, currentExe, stagedExe);
            _requestAppExit();
        }
        catch (Exception ex)
        {
            UpdateStatusMessage = $"Update failed: {ex.Message}";
            _showToast("Update Failed", ex.Message, ToastKind.Error);
        }
        finally
        {
            IsUpdatingApp = false;
        }
    }

    [RelayCommand]
    private void OpenReleasePage()
    {
        if (!string.IsNullOrWhiteSpace(LatestReleaseUrl))
        {
            OpenUrlInBrowser?.Invoke(LatestReleaseUrl);
        }
    }

    [RelayCommand]
    private void OpenAbout() => _openAboutModal();
}
