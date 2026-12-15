using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GCopilotUI.Core.Models;
using GCopilotUI.Core.Services;

namespace GCopilotUI.App.ViewModels;

// ViewModel untuk tab Settings (approval policy, startup guided check, default model/effort, transport, data dir, update & About)
public sealed partial class SettingsViewModel : ObservableObject
{
    public static string CurrentAppVersion => AppVersionInfo.CurrentVersion;

    private readonly PortableStorageService _storage;
    private readonly GitHubUpdateService _updateService;
    private readonly Func<AppSettings> _getSettings;
    private readonly Action<AppSettings> _saveSettings;
    private readonly Action<ToolApprovalPolicy> _applyApprovalPolicy;
    private readonly Action _onSettingsSaved;
    private readonly Action _openAboutModal;
    private readonly Action<string, string, ToastKind> _showToast;
    private readonly Action _testNotification;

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
    [ObservableProperty] private bool _isCheckingUpdate;
    [ObservableProperty] private string _updateStatusMessage = $"Installed version: v{AppVersionInfo.CurrentVersion}";
    [ObservableProperty] private string _latestReleaseUrl = string.Empty;

    public SettingsViewModel(
        PortableStorageService storage,
        GitHubUpdateService updateService,
        Func<AppSettings> getSettings,
        Action<AppSettings> saveSettings,
        Action<ToolApprovalPolicy> applyApprovalPolicy,
        Action onSettingsSaved,
        Action openAboutModal,
        Action<string, string, ToastKind> showToast,
        Action testNotification)
    {
        _storage = storage;
        _updateService = updateService;
        _getSettings = getSettings;
        _saveSettings = saveSettings;
        _applyApprovalPolicy = applyApprovalPolicy;
        _onSettingsSaved = onSettingsSaved;
        _openAboutModal = openAboutModal;
        _showToast = showToast;
        _testNotification = testNotification;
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

    public void LoadFromSettings()
    {
        var s = _getSettings();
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
    }

    [RelayCommand]
    private void TestNotification()
    {
        var s = _getSettings();
        s.EnableDesktopNotifications = EnableDesktopNotifications;
        s.EnableNotificationSound = EnableNotificationSound;
        s.NotifyOnlyWhenUnfocused = NotifyOnlyWhenUnfocused;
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

        _saveSettings(s);
        _applyApprovalPolicy(s.ApprovalPolicy);
        _onSettingsSaved();
        _showToast("Settings Saved", "Portable settings saved to data/settings.json.", ToastKind.Success);
    }

    [RelayCommand]
    private void OpenDataFolder()
    {
        _storage.EnsureDirectories();
        OpenPathInExplorer?.Invoke(_storage.DataDirectory);
    }

    [RelayCommand]
    private async Task CheckForUpdatesAsync()
    {
        if (IsCheckingUpdate)
        {
            return;
        }

        IsCheckingUpdate = true;
        UpdateStatusMessage = "Checking GitHub Releases...";
        try
        {
            var result = await _updateService.CheckForUpdatesAsync(CurrentAppVersion).ConfigureAwait(true);
            UpdateStatusMessage = result.Message;
            LatestReleaseUrl = result.UpdateAvailable ? result.ReleaseUrl : string.Empty;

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
