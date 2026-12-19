using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GCopilotUI.Core.Models;
using GCopilotUI.Core.Services;
using GCopilotUI.Core.Services.Abstractions;

namespace GCopilotUI.App.ViewModels;

// ViewModel root untuk MainWindow: orkestrasi Chat utama, SettingsModal (General / MCP & Tools / Runtime & Auth), Startup Preflight, toast, dan live logs
public sealed partial class MainWindowViewModel : ObservableObject
{
    private readonly PortableStorageService _storage;
    private readonly LogService _logger;
    private readonly ICopilotBinaryService _binaryService;
    private readonly ICopilotAuthService _authService;
    private readonly StartupPreflightService _preflightService;
    private readonly AcpClientService _acpClient;
    private readonly WorkspaceService _workspaceService;
    private readonly McpConfigService _mcpConfigService;
    private readonly SessionStoreService _sessionStore;
    private readonly GitHubUpdateService _updateService;
    private readonly GitHubAvatarService _avatarService;
    private readonly ICopilotQuotaService _quotaService;
    private readonly SemaphoreSlim _preflightLock = new(1, 1);

    private AppSettings _settings;
    private PreflightCheckResult _lastPreflight = new();
    private TaskCompletionSource<bool>? _confirmTcs;
    private CancellationTokenSource? _deviceLoginCts;

    [ObservableProperty] private bool _isSettingsModalOpen;
    [ObservableProperty] private SettingsSection _activeSettingsSection = SettingsSection.General;
    [ObservableProperty] private bool _isMaximized;
    [ObservableProperty] private bool _isLogDrawerOpen;
    [ObservableProperty] private string _logSearchQuery = string.Empty;
    [ObservableProperty] private string _logLevelFilter = "ALL";

    // Status hasil Startup Preflight Check & ACP Engine di custom titlebar + banner Chat
    [ObservableProperty] private PreflightReadinessState _preflightState = PreflightReadinessState.Checking;
    [ObservableProperty] private string _preflightBadgeText = "Checking...";
    [ObservableProperty] private string _preflightBannerHeadline = string.Empty;
    [ObservableProperty] private string _preflightBannerMessage = string.Empty;
    [ObservableProperty] private bool _showPreflightBanner;
    [ObservableProperty] private bool _isCheckingEnvironment;

    [ObservableProperty] private AcpEngineState _engineState = AcpEngineState.Stopped;
    [ObservableProperty] private string _engineBadgeText = "ACP: Idle";
    [ObservableProperty] private string _activeWorkspaceName = "No Project";
    [ObservableProperty] private string _activeWorkspacePath = string.Empty;
    [ObservableProperty] private bool _isAppUpdateAvailable;
    [ObservableProperty] private string _appUpdateBadgeText = string.Empty;

    // Custom Modals (zero OS dialog)
    [ObservableProperty] private bool _isSetupModalOpen;
    [ObservableProperty] private bool _isAboutModalOpen;
    [ObservableProperty] private bool _isConfirmModalOpen;
    [ObservableProperty] private string _confirmTitle = string.Empty;
    [ObservableProperty] private string _confirmMessage = string.Empty;
    [ObservableProperty] private string _confirmActionText = "Confirm";

    // Device Code Login Modal
    [ObservableProperty] private bool _isDeviceLoginModalOpen;
    [ObservableProperty] private bool _isDeviceLoginRunning;
    [ObservableProperty] private string _deviceVerificationUri = "https://github.com/login/device";
    [ObservableProperty] private string _deviceUserCode = "----";
    [ObservableProperty] private string _deviceLoginStatus = "Starting GitHub Copilot CLI login...";
    [ObservableProperty] private bool _deviceLoginSucceeded;

    public MainWindowViewModel(
        PortableStorageService storage,
        LogService logger,
        ICopilotBinaryService binaryService,
        ICopilotAuthService authService,
        StartupPreflightService preflightService,
        AcpClientService acpClient,
        WorkspaceService workspaceService,
        McpConfigService mcpConfigService,
        SessionStoreService sessionStore,
        GitHubUpdateService updateService)
    {
        _storage = storage;
        _logger = logger;
        _binaryService = binaryService;
        _authService = authService;
        _preflightService = preflightService;
        _acpClient = acpClient;
        _workspaceService = workspaceService;
        _mcpConfigService = mcpConfigService;
        _sessionStore = sessionStore;
        _updateService = updateService;
        _avatarService = new GitHubAvatarService(_storage);
        _quotaService = new CopilotQuotaService(_logger, _authService);

        _settings = _storage.LoadSettings();
        IsLogDrawerOpen = _settings.ShowLiveLogsDrawer;

        // Pastikan workspace default tersedia (fallback ke direktori kerja saat ini jika belum ada)
        EnsureDefaultWorkspace();

        Chat = new ChatViewModel(
            _acpClient,
            _sessionStore,
            _mcpConfigService,
            _workspaceService,
            _quotaService,
            _logger,
            EnsureEngineReadyAsync,
            () => ActiveWorkspacePath,
            SetActiveWorkspace,
            ClearActiveWorkspace,
            RemoveWorkspaceById,
            () => _settings,
            SaveSettings,
            policy =>
            {
                if (Settings is not null)
                {
                    Settings.ApprovalPolicy = policy;
                }
            },
            () => OpenSettingsModal("General"),
            ShowToast,
            ConfirmAsync,
            (title, message, kind) => NotifyDesktop?.Invoke(title, message, kind, false));

        McpTools = new McpToolsViewModel(
            _mcpConfigService,
            _storage,
            () => _settings,
            SaveSettings,
            ShowToast);

        RuntimeAuth = new RuntimeAuthViewModel(
            _binaryService,
            _authService,
            _acpClient,
            () => _settings,
            SaveSettings,
            RunPreflightInternalAsync,
            StartDeviceCodeLoginModalAsync,
            EnsureEngineReadyAsync,
            StopEngineAsync,
            ShowToast);

        Settings = new SettingsViewModel(
            _storage,
            _updateService,
            () => _settings,
            SaveSettings,
            policy => _acpClient.UpdateApprovalPolicy(policy),
            (forceSmooth, reducedMotion) => ApplyAnimationPreferences?.Invoke(forceSmooth, reducedMotion),
            () => Chat.SyncFromSettings(),
            () => IsAboutModalOpen = true,
            ShowToast,
            () => NotifyDesktop?.Invoke(
                "Notification Test",
                "Desktop notification and chime sound are working.",
                DesktopNotificationKind.Completed,
                true),
            () => PrepareForRestart?.Invoke(),
            () => Dispatcher.UIThread.Post(() => RequestWindowClose?.Invoke()));

        _acpClient.StateChanged += OnAcpStateChanged;
        _logger.EntryAdded += OnLogEntryAdded;
        _logger.EntriesCleared += OnLogEntriesCleared;

        foreach (var existingLog in _logger.GetEntries())
        {
            AllLogs.Add(existingLog);
        }
        RebuildFilteredLogs();
    }

    public ChatViewModel Chat { get; }
    public McpToolsViewModel McpTools { get; }
    public RuntimeAuthViewModel RuntimeAuth { get; }
    public SettingsViewModel Settings { get; }

    public ObservableCollection<ToastNotificationItem> Toasts { get; } = [];
    public ObservableCollection<LogEntry> AllLogs { get; } = [];
    public ObservableCollection<LogEntry> FilteredLogs { get; } = [];
    public ObservableCollection<PreflightCheckItem> SetupChecklistItems { get; } = [];

    public IReadOnlyList<string> LogLevelOptions { get; } = ["ALL", "INF", "WRN", "ERR", "DBG"];

    public AppSettings CurrentSettings => _settings;
    public Func<string, Task>? CopyToClipboardAsync { get; set; }
    public Func<Task<string?>>? PickFolderDialogAsync { get; set; }
    public Func<Task<string?>>? BrowseExeDialogAsync { get; set; }
    public Func<Task<IReadOnlyList<string>>>? PickContextFilesDialogAsync { get; set; }
    public Func<Task<IReadOnlyList<string>>>? PickImageFilesDialogAsync { get; set; }
    public Func<IReadOnlyList<string>>? PasteClipboardImages { get; set; }
    public Func<string, string, string, Task<string?>>? SaveTextFileDialogAsync { get; set; }
    public Action<string, string, DesktopNotificationKind, bool>? NotifyDesktop { get; set; }
    public Action<bool, bool>? ApplyAnimationPreferences { get; set; }
    public Action? PrepareForRestart { get; set; }
    public Action? RequestWindowClose { get; set; }

    public string AppVersionDisplay => $"v{AppVersionInfo.CurrentVersion}";
    public string AboutSubtitleDisplay => "Portable Windows Desktop GUI for GitHub Copilot CLI via ACP";
    public string AboutStackDisplay => ".NET 10 · Avalonia UI 12 · CommunityToolkit.Mvvm";
    public string AppFolderPath => Path.TrimEndingDirectorySeparator(Path.GetFullPath(_storage.BaseDirectory));
    public string DataFolderPath => Path.TrimEndingDirectorySeparator(Path.GetFullPath(_storage.DataDirectory));
    public bool HasAnyModalOpen => IsSetupModalOpen || IsAboutModalOpen || IsConfirmModalOpen || IsDeviceLoginModalOpen || IsSettingsModalOpen;
    public bool IsGeneralSection => ActiveSettingsSection == SettingsSection.General;
    public bool IsMcpToolsSection => ActiveSettingsSection == SettingsSection.McpTools;
    public bool IsRuntimeAuthSection => ActiveSettingsSection == SettingsSection.RuntimeAuth;
    public bool IsCliMissing => PreflightState == PreflightReadinessState.CliMissing;
    public bool IsAuthRequired => PreflightState == PreflightReadinessState.AuthRequired;
    public string SetupModalDismissText => PreflightState == PreflightReadinessState.Ready ? "Close" : "Skip for Now";

    partial void OnActiveSettingsSectionChanged(SettingsSection value)
    {
        OnPropertyChanged(nameof(IsGeneralSection));
        OnPropertyChanged(nameof(IsMcpToolsSection));
        OnPropertyChanged(nameof(IsRuntimeAuthSection));
    }

    partial void OnIsSettingsModalOpenChanged(bool value) => OnPropertyChanged(nameof(HasAnyModalOpen));
    partial void OnIsSetupModalOpenChanged(bool value) => OnPropertyChanged(nameof(HasAnyModalOpen));
    partial void OnIsAboutModalOpenChanged(bool value) => OnPropertyChanged(nameof(HasAnyModalOpen));
    partial void OnIsConfirmModalOpenChanged(bool value) => OnPropertyChanged(nameof(HasAnyModalOpen));
    partial void OnIsDeviceLoginModalOpenChanged(bool value) => OnPropertyChanged(nameof(HasAnyModalOpen));
    partial void OnPreflightStateChanged(PreflightReadinessState value)
    {
        OnPropertyChanged(nameof(IsCliMissing));
        OnPropertyChanged(nameof(IsAuthRequired));
        OnPropertyChanged(nameof(SetupModalDismissText));
    }

    partial void OnIsLogDrawerOpenChanged(bool value)
    {
        _settings.ShowLiveLogsDrawer = value;
        SaveSettings(_settings);
    }

    partial void OnLogSearchQueryChanged(string value) => RebuildFilteredLogs();
    partial void OnLogLevelFilterChanged(string value) => RebuildFilteredLogs();

    // Inisialisasi awal aplikasi + otomatis menjalankan Startup Preflight Check (CLI terpasang/login)
    public async Task InitializeAsync()
    {
        WireChildPlatformDelegates();

        McpTools.LoadFromDisk();
        RuntimeAuth.LoadSettings();
        Settings.LoadFromSettings();
        Chat.InitializeFromSettings();

        _logger.Info("App", $"GCopilotUI v{SettingsViewModel.CurrentAppVersion} started (Portable Data: {_storage.DataDirectory}).");

        // Pemeriksaan otomatis saat aplikasi pertama kali dibuka
        var preflight = await RunPreflightInternalAsync(showModalIfActionRequired: _settings.ShowSetupModalOnStartup).ConfigureAwait(true);

        if (preflight.Readiness == PreflightReadinessState.Ready && _settings.AutoStartEngineWhenReady)
        {
            _ = EnsureEngineReadyAsync(CancellationToken.None);
        }

        if (_settings.AutoCheckUpdatesOnStartup)
        {
            _ = CheckForUpdatesSilentlyOnStartupAsync();
        }
    }

    private async Task CheckForUpdatesSilentlyOnStartupAsync()
    {
        try
        {
            var result = await _updateService.CheckForUpdatesAsync(SettingsViewModel.CurrentAppVersion).ConfigureAwait(true);
            Settings.ApplyUpdateResult(result);
            if (result.UpdateAvailable)
            {
                IsAppUpdateAvailable = true;
                AppUpdateBadgeText = $"Update v{result.LatestVersion}";
                ShowToast("Update Available", $"GCopilotUI v{result.LatestVersion} is available in Settings → General.", ToastKind.Info);
            }
        }
        catch
        {
            // Abaikan error network background saat startup
        }
    }

    [RelayCommand]
    private void OpenUpdateSettings() => OpenSettingsModal("General");

    public void KillEngineImmediate() => _acpClient.KillProcessImmediate();

    public async Task ShutdownAsync()
    {
        try
        {
            _acpClient.StateChanged -= OnAcpStateChanged;
            _logger.EntryAdded -= OnLogEntryAdded;
            _logger.EntriesCleared -= OnLogEntriesCleared;

            _confirmTcs?.TrySetResult(false);
            _deviceLoginCts?.Cancel();
            RuntimeAuth.Dispose();
            Chat.Dispose();
            await _acpClient.DisposeAsync().ConfigureAwait(false);
        }
        catch
        {
            // Abaikan error saat shutdown
        }
    }

    [RelayCommand]
    private void OpenSettingsModal(string? sectionName = null)
    {
        if (!string.IsNullOrWhiteSpace(sectionName) &&
            Enum.TryParse<SettingsSection>(sectionName, ignoreCase: true, out var parsed))
        {
            ActiveSettingsSection = parsed;
        }
        IsSettingsModalOpen = true;
    }

    [RelayCommand]
    private void CloseSettingsModal() => IsSettingsModalOpen = false;

    [RelayCommand]
    private void SelectSettingsSection(string? sectionName)
    {
        if (Enum.TryParse<SettingsSection>(sectionName, ignoreCase: true, out var parsed))
        {
            ActiveSettingsSection = parsed;
        }
    }

    [RelayCommand]
    private void ToggleLogDrawer() => IsLogDrawerOpen = !IsLogDrawerOpen;

    [RelayCommand]
    private async Task RecheckEnvironmentAsync()
    {
        await RunPreflightInternalAsync(showModalIfActionRequired: false).ConfigureAwait(true);
    }

    [RelayCommand]
    private void OpenSetupModal()
    {
        IsSetupModalOpen = true;
    }

    [RelayCommand]
    private void DismissSetupModal()
    {
        IsSetupModalOpen = false;
        ShowPreflightBanner = _lastPreflight.RequiresUserAction;
    }

    [RelayCommand]
    private void GoToRuntimeTabFromModal()
    {
        IsSetupModalOpen = false;
        ActiveSettingsSection = SettingsSection.RuntimeAuth;
        IsSettingsModalOpen = true;
    }

    [RelayCommand]
    private async Task InstallCliFromSetupModalAsync()
    {
        await RuntimeAuth.InstallOrUpdatePortableCliAsync().ConfigureAwait(true);
        if (PreflightState == PreflightReadinessState.Ready)
        {
            IsSetupModalOpen = false;
        }
    }

    [RelayCommand]
    private async Task BrowseBinaryFromSetupModalAsync()
    {
        await RuntimeAuth.BrowseCustomBinaryAsync().ConfigureAwait(true);
        if (PreflightState == PreflightReadinessState.Ready)
        {
            IsSetupModalOpen = false;
        }
    }

    [RelayCommand]
    private async Task SignInFromSetupModalAsync()
    {
        IsSetupModalOpen = false;
        await StartDeviceCodeLoginModalAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task CopyDeviceCodeAndOpenBrowserAsync()
    {
        if (!string.IsNullOrWhiteSpace(DeviceUserCode) && DeviceUserCode != "----" && CopyToClipboardAsync is not null)
        {
            await CopyToClipboardAsync(DeviceUserCode).ConfigureAwait(true);
            ShowToast("Code Copied", $"Copied {DeviceUserCode} to clipboard.", ToastKind.Success);
        }

        OpenUrlInDefaultBrowser(DeviceVerificationUri);
    }

    [RelayCommand]
    private void CancelDeviceLoginModal()
    {
        _deviceLoginCts?.Cancel();
        IsDeviceLoginModalOpen = false;
        IsDeviceLoginRunning = false;
    }

    [RelayCommand]
    private void ConfirmYes()
    {
        IsConfirmModalOpen = false;
        _confirmTcs?.TrySetResult(true);
    }

    [RelayCommand]
    private void ConfirmNo()
    {
        IsConfirmModalOpen = false;
        _confirmTcs?.TrySetResult(false);
    }

    [RelayCommand]
    private void CloseAboutModal() => IsAboutModalOpen = false;

    [RelayCommand]
    private void CloseAllModals()
    {
        if (IsConfirmModalOpen)
        {
            ConfirmNo();
        }

        if (IsDeviceLoginModalOpen)
        {
            CancelDeviceLoginModal();
        }

        IsSetupModalOpen = false;
        IsAboutModalOpen = false;
        IsSettingsModalOpen = false;
    }

    [RelayCommand]
    private void OpenExternalLink(string? url)
    {
        if (!string.IsNullOrWhiteSpace(url))
        {
            OpenUrlInDefaultBrowser(url);
        }
    }

    [RelayCommand]
    private void OpenRuntimeFolder(string? folderPath)
    {
        if (!string.IsNullOrWhiteSpace(folderPath))
        {
            OpenPathInExplorer(folderPath);
        }
    }

    [RelayCommand]
    private void DismissToast(string? toastId)
    {
        var item = Toasts.FirstOrDefault(t => t.Id == toastId);
        if (item is not null)
        {
            Toasts.Remove(item);
        }
    }

    [RelayCommand]
    private async Task CopyLogsAsync()
    {
        if (CopyToClipboardAsync is null)
        {
            return;
        }

        var text = string.Join(Environment.NewLine, FilteredLogs.Select(static l => l.FormatLine()));
        await CopyToClipboardAsync(text).ConfigureAwait(true);
        ShowToast("Logs Copied", $"Copied {FilteredLogs.Count} log entries.", ToastKind.Info);
    }

    [RelayCommand]
    private void ClearLogs()
    {
        _logger.Clear();
    }

    [RelayCommand]
    private void ExportLogs()
    {
        try
        {
            var path = _logger.ExportLogs();
            ShowToast("Logs Exported", $"Saved to {Path.GetFileName(path)}.", ToastKind.Success);
        }
        catch (Exception ex)
        {
            ShowToast("Export Failed", ex.Message, ToastKind.Error);
        }
    }

    private async Task<PreflightCheckResult> RunPreflightInternalAsync(bool showModalIfActionRequired)
    {
        await _preflightLock.WaitAsync().ConfigureAwait(true);
        IsCheckingEnvironment = true;
        PreflightState = PreflightReadinessState.Checking;
        PreflightBadgeText = "Checking CLI...";

        try
        {
            var result = await _preflightService.RunAsync(_settings).ConfigureAwait(true);
            _lastPreflight = result;

            PreflightState = result.Readiness;
            PreflightBannerHeadline = result.Headline;
            PreflightBannerMessage = result.Description;
            ShowPreflightBanner = result.RequiresUserAction;

            PreflightBadgeText = result.Readiness switch
            {
                PreflightReadinessState.Ready => $"CLI {result.BinaryStatus.Version} | {result.AuthStatus.AccountLabel}",
                PreflightReadinessState.AuthRequired => $"CLI {result.BinaryStatus.Version} | Sign In Needed",
                PreflightReadinessState.CliMissing => "Copilot CLI Missing",
                _ => "Check Error"
            };

            SetupChecklistItems.Clear();
            foreach (var item in result.Items)
            {
                SetupChecklistItems.Add(item);
            }

            RuntimeAuth.ApplyPreflightResult(result);

            if (result.AuthStatus.IsAuthenticated && result.AuthStatus.ActiveMode == AuthMode.OAuthDeviceFlow)
            {
                _ = LoadUserAvatarAsync(result.AuthStatus.AccountLabel);
            }
            else
            {
                Chat.SetUserAvatarPath(null);
            }

            if (result.AuthStatus.IsAuthenticated)
            {
                _ = Chat.TryRefreshRealtimeQuotaSilentAsync(force: true);
            }

            if (showModalIfActionRequired && result.RequiresUserAction)
            {
                IsSetupModalOpen = true;
            }
            else if (result.Readiness == PreflightReadinessState.Ready)
            {
                IsSetupModalOpen = false;
            }

            return result;
        }
        finally
        {
            IsCheckingEnvironment = false;
            _preflightLock.Release();
        }
    }

    private async Task StartDeviceCodeLoginModalAsync()
    {
        if (!_lastPreflight.BinaryStatus.IsInstalled || string.IsNullOrWhiteSpace(_lastPreflight.BinaryStatus.ExecutablePath))
        {
            ShowToast("CLI Not Installed", "Install GitHub Copilot CLI before signing in.", ToastKind.Warning);
            IsSetupModalOpen = true;
            return;
        }

        _deviceLoginCts?.Cancel();
        _deviceLoginCts?.Dispose();
        _deviceLoginCts = new CancellationTokenSource();

        DeviceVerificationUri = "https://github.com/login/device";
        DeviceUserCode = "----";
        DeviceLoginStatus = "Requesting GitHub Device Code from Copilot CLI...";
        DeviceLoginSucceeded = false;
        IsDeviceLoginRunning = true;
        IsDeviceLoginModalOpen = true;

        try
        {
            var result = await _authService.RunDeviceCodeLoginAsync(
                _lastPreflight.BinaryStatus.ExecutablePath,
                codeInfo => Dispatcher.UIThread.Post(() =>
                {
                    DeviceVerificationUri = codeInfo.VerificationUri;
                    DeviceUserCode = codeInfo.UserCode;
                    DeviceLoginStatus = "Copy the code below, open GitHub in your browser, and complete authorization.";
                }),
                _deviceLoginCts.Token).ConfigureAwait(true);

            IsDeviceLoginRunning = false;
            DeviceLoginSucceeded = result.Success;
            DeviceLoginStatus = result.Message;

            if (result.Success)
            {
                _settings.PreferredAuthMode = AuthMode.OAuthDeviceFlow;
                SaveSettings(_settings);
                ShowToast("Signed In", result.Message, ToastKind.Success);
                await RunPreflightInternalAsync(showModalIfActionRequired: false).ConfigureAwait(true);
                await Task.Delay(900).ConfigureAwait(true);
                IsDeviceLoginModalOpen = false;
            }
            else if (!_deviceLoginCts.IsCancellationRequested)
            {
                ShowToast("Login Incomplete", result.Message, ToastKind.Warning);
            }
        }
        catch (OperationCanceledException)
        {
            IsDeviceLoginRunning = false;
        }
    }

    private async Task<bool> EnsureEngineReadyAsync(CancellationToken cancellationToken)
    {
        if (_acpClient.State == AcpEngineState.Running)
        {
            return true;
        }

        if (_lastPreflight.Readiness != PreflightReadinessState.Ready)
        {
            await RunPreflightInternalAsync(showModalIfActionRequired: false).ConfigureAwait(true);
        }

        if (!_lastPreflight.BinaryStatus.IsInstalled || string.IsNullOrWhiteSpace(_lastPreflight.BinaryStatus.ExecutablePath))
        {
            IsSetupModalOpen = true;
            ShowToast("Copilot CLI Missing", "Install portable GitHub Copilot CLI first.", ToastKind.Warning);
            return false;
        }

        if (!_lastPreflight.AuthStatus.IsAuthenticated)
        {
            IsSetupModalOpen = true;
            ShowToast("Sign In Required", "Please sign in with GitHub or configure PAT/BYOK first.", ToastKind.Warning);
            return false;
        }

        try
        {
            await _acpClient.StartAsync(_lastPreflight.BinaryStatus.ExecutablePath, _settings, cancellationToken).ConfigureAwait(true);
            return true;
        }
        catch (Exception ex)
        {
            ShowToast("ACP Engine Error", ex.Message, ToastKind.Error);
            return false;
        }
    }

    private async Task StopEngineAsync()
    {
        await _acpClient.StopAsync().ConfigureAwait(true);
        ShowToast("Engine Stopped", "Copilot CLI ACP server stopped.", ToastKind.Info);
    }

    private void SetActiveWorkspace(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
        {
            return;
        }

        var item = _workspaceService.AddOrUpdateWorkspace(_settings, folderPath);
        SaveSettings(_settings);

        ActiveWorkspaceName = item.Name;
        ActiveWorkspacePath = item.FolderPath;
        Chat.OnWorkspaceChanged();
    }

    private void ClearActiveWorkspace()
    {
        _settings.ActiveWorkspaceId = string.Empty;
        SaveSettings(_settings);
        ActiveWorkspaceName = "No Project";
        ActiveWorkspacePath = string.Empty;
        Chat.OnWorkspaceChanged();
    }

    private void RemoveWorkspaceById(string workspaceId)
    {
        var removedActive = string.Equals(_settings.ActiveWorkspaceId, workspaceId, StringComparison.Ordinal);
        _settings.Workspaces.RemoveAll(w => w.Id == workspaceId);
        if (removedActive)
        {
            var next = _settings.Workspaces.FirstOrDefault();
            _settings.ActiveWorkspaceId = next?.Id ?? string.Empty;
            if (next is not null && Directory.Exists(next.FolderPath))
            {
                ActiveWorkspaceName = next.Name;
                ActiveWorkspacePath = next.FolderPath;
            }
            else
            {
                ActiveWorkspaceName = "No Project";
                ActiveWorkspacePath = string.Empty;
            }
        }

        SaveSettings(_settings);
        if (removedActive)
        {
            Chat.OnWorkspaceChanged();
        }
        else
        {
            Chat.RefreshActiveProjectMetadata();
            Chat.RefreshSessionList();
        }
        ShowToast("Project Removed", "Removed project from sidebar list.", ToastKind.Info);
    }

    private void EnsureDefaultWorkspace()
    {
        var active = _settings.Workspaces.FirstOrDefault(w =>
            string.Equals(w.Id, _settings.ActiveWorkspaceId, StringComparison.Ordinal) &&
            Directory.Exists(w.FolderPath));

        if (active is null)
        {
            ActiveWorkspaceName = "No Project";
            ActiveWorkspacePath = string.Empty;
            return;
        }

        ActiveWorkspaceName = active.Name;
        ActiveWorkspacePath = active.FolderPath;
    }

    private void WireChildPlatformDelegates()
    {
        RuntimeAuth.BrowseExeDialogAsync = BrowseExeDialogAsync;
        Chat.PickContextFilesAsync = PickContextFilesDialogAsync;
        Chat.PickImageFilesAsync = PickImageFilesDialogAsync;
        Chat.PasteClipboardImages = PasteClipboardImages;
        Chat.PickFolderAsync = PickFolderDialogAsync;
        Chat.SaveMarkdownFileAsync = SaveTextFileDialogAsync;
        Chat.OpenPathInExplorer = OpenPathInExplorer;
        Chat.OpenTerminalInPath = OpenTerminalInPath;
        Chat.OpenUrlInBrowser = OpenUrlInDefaultBrowser;
        Settings.OpenPathInExplorer = OpenPathInExplorer;
        Settings.OpenUrlInBrowser = OpenUrlInDefaultBrowser;
    }

    private void SaveSettings(AppSettings updated)
    {
        _settings = updated;
        _storage.SaveSettings(updated);
    }

    private Task<bool> ConfirmAsync(string title, string message, string actionText)
    {
        _confirmTcs?.TrySetResult(false);
        _confirmTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        ConfirmTitle = title;
        ConfirmMessage = message;
        ConfirmActionText = string.IsNullOrWhiteSpace(actionText) ? "Confirm" : actionText;
        IsConfirmModalOpen = true;
        return _confirmTcs.Task;
    }

    public void ShowToast(string title, string message, ToastKind kind = ToastKind.Info)
    {
        Dispatcher.UIThread.Post(async () =>
        {
            try
            {
                var toast = new ToastNotificationItem
                {
                    Title = title,
                    Message = SecretMasker.Mask(message),
                    Kind = kind
                };

                Toasts.Add(toast);
                while (Toasts.Count > 4)
                {
                    Toasts.RemoveAt(0);
                }

                await Task.Delay(4200);
                Toasts.Remove(toast);
            }
            catch
            {
                // Abaikan error UI saat penutupan aplikasi
            }
        });
    }

    private void OnAcpStateChanged(AcpEngineState state, string? detail)
    {
        Dispatcher.UIThread.Post(() =>
        {
            EngineState = state;
            EngineBadgeText = state switch
            {
                AcpEngineState.Running => "ACP: Connected",
                AcpEngineState.Starting => "ACP: Starting...",
                AcpEngineState.Error => "ACP: Error",
                _ => "ACP: Idle"
            };
        });
    }

    private void OnLogEntryAdded(LogEntry entry)
    {
        Dispatcher.UIThread.Post(() =>
        {
            AllLogs.Add(entry);
            while (AllLogs.Count > 2000)
            {
                AllLogs.RemoveAt(0);
            }

            if (MatchesLogFilter(entry))
            {
                FilteredLogs.Add(entry);
                while (FilteredLogs.Count > 1500)
                {
                    FilteredLogs.RemoveAt(0);
                }
            }
        });
    }

    private void OnLogEntriesCleared()
    {
        Dispatcher.UIThread.Post(() =>
        {
            AllLogs.Clear();
            FilteredLogs.Clear();
        });
    }

    private void RebuildFilteredLogs()
    {
        FilteredLogs.Clear();
        foreach (var entry in AllLogs)
        {
            if (MatchesLogFilter(entry))
            {
                FilteredLogs.Add(entry);
            }
        }
    }

    private bool MatchesLogFilter(LogEntry entry)
    {
        if (!string.Equals(LogLevelFilter, "ALL", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(entry.LevelTag, LogLevelFilter, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(LogSearchQuery))
        {
            var q = LogSearchQuery.Trim();
            return entry.Source.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                   entry.Message.Contains(q, StringComparison.OrdinalIgnoreCase);
        }

        return true;
    }

    private static void OpenUrlInDefaultBrowser(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("https" or "http" or "mailto"))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = uri.AbsoluteUri,
                UseShellExecute = true
            });
        }
        catch
        {
            // Abaikan error buka browser
        }
    }

    private static void OpenPathInExplorer(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            var normalizedPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{normalizedPath}\"",
                UseShellExecute = true
            });
        }
        catch
        {
            // Abaikan error buka Explorer
        }
    }

    private async Task LoadUserAvatarAsync(string? accountLabel)
    {
        try
        {
            var path = await _avatarService.GetAvatarFilePathAsync(accountLabel).ConfigureAwait(false);
            Dispatcher.UIThread.Post(() => Chat.SetUserAvatarPath(path));
        }
        catch
        {
            // Abaikan kegagalan unduh avatar agar UI tetap ringan
        }
    }

    private static void OpenTerminalInPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            return;
        }

        var normalizedPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var wtArgPath = normalizedPath.EndsWith('\\') ? normalizedPath + "." : normalizedPath;

        // Coba Windows Terminal (wt.exe), lalu fallback ke pwsh.exe atau powershell.exe
        var attempts = new[]
        {
            new ProcessStartInfo { FileName = "wt.exe", Arguments = $"-d \"{wtArgPath}\"", WorkingDirectory = normalizedPath, UseShellExecute = true },
            new ProcessStartInfo { FileName = "pwsh.exe", Arguments = "-NoExit", WorkingDirectory = normalizedPath, UseShellExecute = true },
            new ProcessStartInfo { FileName = "powershell.exe", Arguments = "-NoExit", WorkingDirectory = normalizedPath, UseShellExecute = true }
        };

        foreach (var psi in attempts)
        {
            try
            {
                if (Process.Start(psi) is not null)
                {
                    return;
                }
            }
            catch
            {
                // Coba kandidat terminal berikutnya
            }
        }
    }
}
