using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GCopilotUI.Core.Models;
using GCopilotUI.Core.Models.Acp;
using GCopilotUI.Core.Services;
using GCopilotUI.Core.Services.Abstractions;

namespace GCopilotUI.App.ViewModels;

// ViewModel utama untuk Chat, Antigravity Split Sidebar, Project Selector, Local Permissions, Composer & Usage Popover
public sealed partial class ChatViewModel : ObservableObject, IDisposable
{
    private readonly IAcpClientService _acpClient;
    private readonly SessionStoreService _sessionStore;
    private readonly McpConfigService _mcpConfigService;
    private readonly WorkspaceService _workspaceService;
    private readonly ICopilotQuotaService _quotaService;
    private readonly LogService _logger;
    private readonly Func<CancellationToken, Task<bool>> _ensureEngineReadyAsync;
    private readonly Func<string> _getActiveWorkspacePath;
    private readonly Action<string> _activateWorkspace;
    private readonly Action _clearActiveWorkspace;
    private readonly Action<string> _removeWorkspaceById;
    private readonly Func<AppSettings> _getSettings;
    private readonly Action<AppSettings> _saveSettings;
    private readonly Action<ToolApprovalPolicy> _syncSettingsApprovalPolicy;
    private readonly Action _openSettingsTab;
    private readonly Action<string, string, ToastKind> _showToast;
    private readonly Func<string, string, string, Task<bool>> _confirmAsync;
    private readonly Action<string, string, DesktopNotificationKind> _notifyDesktop;

    private readonly List<SlashCommandItemViewModel> _allSlashCommands = [];
    private ChatSessionRecord _currentSession = new();
    private ChatMessageViewModel? _activeAssistantMessage;
    private CancellationTokenSource? _activeTurnCts;
    private ToolApprovalPolicy _settingsBaselinePolicy = ToolApprovalPolicy.AskEveryTime;

    private bool _isCapturingSilentUsage;
    private readonly StringBuilder _silentUsageBuffer = new();

    // State penyaring peringatan sistem CLI di awal balasan (lihat CliWarningFilter)
    private string _initialChunkBuffer = string.Empty;
    private bool _initialChunkDecided;
    private bool _connectorWarningToastShown;
    private DateTimeOffset _lastRealtimeQuotaFetchUtc = DateTimeOffset.MinValue;
    // True bila UsageInfo saat ini berasal dari Live GitHub API (jangan ditimpa hasil /usage CLI yang hanya berisi token)
    private bool _hasLiveQuota;
    private DispatcherTimer? _turnElapsedTimer;
    private readonly Stopwatch _turnStopwatch = new();

    [ObservableProperty] private string _sessionTitle = "New Session";
    [ObservableProperty] private string _sessionSearchQuery = string.Empty;
    [ObservableProperty] private string _promptText = string.Empty;
    [ObservableProperty] private bool _isGenerating;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAnyComposerPopoverOpen))]
    private bool _isSlashPopupOpen;
    [ObservableProperty] private string _selectedModel = string.Empty;
    [ObservableProperty] private string _selectedEffort = "medium";
    [ObservableProperty] private string _activePlanSummary = string.Empty;
    [ObservableProperty] private bool _isRenamingTitle;
    [ObservableProperty] private string _editableTitle = string.Empty;

    // Sidebar & Project Selector (gaya Antigravity)
    [ObservableProperty] private bool _isSidebarVisible = true;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAnyComposerPopoverOpen))]
    private bool _isProjectMenuOpen;
    [ObservableProperty] private string _activeProjectLabel = "No Project";
    [ObservableProperty] private string _activeProjectPath = string.Empty;
    [ObservableProperty] private string _activeGitBranch = string.Empty;
    [ObservableProperty] private string _activeInstructionsFileName = string.Empty;
    [ObservableProperty] private string _activeInstructionsPreview = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAnyComposerPopoverOpen))]
    private bool _isInstructionsPopupOpen;

    // Local Permissions Dropdown (Request Review / Auto / Turbo)
    [ObservableProperty] private ToolApprovalPolicy _activeApprovalPolicy = ToolApprovalPolicy.AskEveryTime;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAnyComposerPopoverOpen))]
    private bool _isPermissionsMenuOpen;
    [ObservableProperty] private string _activePermissionLabel = "Request Review";
    [ObservableProperty] private string _activePermissionIcon = "shield-check";

    // Composer Attach Menu & Drag/Drop
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAnyComposerPopoverOpen))]
    private bool _isAttachMenuOpen;
    [ObservableProperty] private bool _isDragOver;

    // VS Code-style Credits / Usage Popover
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAnyComposerPopoverOpen))]
    private bool _isUsagePopoverOpen;
    [ObservableProperty] private bool _isRefreshingUsage;
    [ObservableProperty] private CopilotUsageInfo _usageInfo = new();
    [ObservableProperty] private string _usageBadgeText = "Usage";

    // Avatar profil GitHub user untuk gelembung pesan YOU
    [ObservableProperty] private Bitmap? _userAvatarBitmap;

    public ChatViewModel(
        IAcpClientService acpClient,
        SessionStoreService sessionStore,
        McpConfigService mcpConfigService,
        WorkspaceService workspaceService,
        ICopilotQuotaService quotaService,
        LogService logger,
        Func<CancellationToken, Task<bool>> ensureEngineReadyAsync,
        Func<string> getActiveWorkspacePath,
        Action<string> activateWorkspace,
        Action clearActiveWorkspace,
        Action<string> removeWorkspaceById,
        Func<AppSettings> getSettings,
        Action<AppSettings> saveSettings,
        Action<ToolApprovalPolicy> syncSettingsApprovalPolicy,
        Action openSettingsTab,
        Action<string, string, ToastKind> showToast,
        Func<string, string, string, Task<bool>> confirmAsync,
        Action<string, string, DesktopNotificationKind> notifyDesktop)
    {
        _acpClient = acpClient;
        _sessionStore = sessionStore;
        _mcpConfigService = mcpConfigService;
        _workspaceService = workspaceService;
        _quotaService = quotaService;
        _logger = logger;
        _ensureEngineReadyAsync = ensureEngineReadyAsync;
        _getActiveWorkspacePath = getActiveWorkspacePath;
        _activateWorkspace = activateWorkspace;
        _clearActiveWorkspace = clearActiveWorkspace;
        _removeWorkspaceById = removeWorkspaceById;
        _getSettings = getSettings;
        _saveSettings = saveSettings;
        _syncSettingsApprovalPolicy = syncSettingsApprovalPolicy;
        _openSettingsTab = openSettingsTab;
        _showToast = showToast;
        _confirmAsync = confirmAsync;
        _notifyDesktop = notifyDesktop;

        SeedDefaultSlashCommands();
        SeedPermissionOptions();
        _acpClient.SessionUpdated += OnAcpSessionUpdated;
        _acpClient.PermissionHandler = HandlePermissionRequestAsync;
    }

    public ObservableCollection<ProjectTreeGroupViewModel> ProjectGroups { get; } = [];
    public ObservableCollection<ChatSessionSummary> GeneralSessions { get; } = [];
    public ObservableCollection<WorkspaceItem> Projects { get; } = [];
    public ObservableCollection<ChatMessageViewModel> Messages { get; } = [];
    public ObservableCollection<AttachedItemViewModel> AttachedItems { get; } = [];
    public ObservableCollection<PendingPermissionViewModel> PendingPermissions { get; } = [];
    public ObservableCollection<SlashCommandItemViewModel> FilteredSlashCommands { get; } = [];
    public ObservableCollection<LocalPermissionOptionViewModel> PermissionOptions { get; } = [];

    public ObservableCollection<string> AvailableModels { get; } =
    [
        "",
        "claude-sonnet-4.5",
        "claude-opus-4.6",
        "gpt-5",
        "gpt-5-mini",
        "gemini-2.5-pro"
    ];

    public IReadOnlyList<string> EffortLevels { get; } = ["low", "medium", "high", "xhigh", "max"];

    public event Action? ScrollToBottomRequested;
    public Func<Task<IReadOnlyList<string>>>? PickContextFilesAsync { get; set; }
    public Func<Task<IReadOnlyList<string>>>? PickImageFilesAsync { get; set; }
    public Func<IReadOnlyList<string>>? PasteClipboardImages { get; set; }
    public Func<Task<string?>>? PickFolderAsync { get; set; }
    public Func<string, string, string, Task<string?>>? SaveMarkdownFileAsync { get; set; }
    public Action<string>? OpenPathInExplorer { get; set; }
    public Action<string>? OpenTerminalInPath { get; set; }
    public Action<string>? OpenUrlInBrowser { get; set; }

    public string CurrentSessionId => _currentSession.Id;
    public bool HasUserAvatar => UserAvatarBitmap is not null;
    public bool HasAttachedItems => AttachedItems.Count > 0;
    public bool HasPendingPermissions => PendingPermissions.Count > 0;
    public bool HasMessages => Messages.Count > 0;
    public bool HasActivePlan => !string.IsNullOrWhiteSpace(ActivePlanSummary);
    public bool HasProjectGroups => ProjectGroups.Count > 0;
    public bool HasGeneralSessions => GeneralSessions.Count > 0;
    public bool HasActiveProject => !string.IsNullOrWhiteSpace(ActiveProjectPath);
    public bool HasGitBranch => !string.IsNullOrWhiteSpace(ActiveGitBranch);
    public bool HasActiveInstructions => !string.IsNullOrWhiteSpace(ActiveInstructionsFileName);
    public bool HasAnyComposerPopoverOpen =>
        IsSlashPopupOpen || IsProjectMenuOpen || IsPermissionsMenuOpen || IsAttachMenuOpen || IsUsagePopoverOpen || IsInstructionsPopupOpen;

    partial void OnSessionSearchQueryChanged(string value) => RefreshSessionList();
    partial void OnActivePlanSummaryChanged(string value) => OnPropertyChanged(nameof(HasActivePlan));

    partial void OnActiveProjectPathChanged(string value)
    {
        OnPropertyChanged(nameof(HasActiveProject));
    }

    partial void OnActiveGitBranchChanged(string value) => OnPropertyChanged(nameof(HasGitBranch));
    partial void OnActiveInstructionsFileNameChanged(string value) => OnPropertyChanged(nameof(HasActiveInstructions));
    partial void OnUserAvatarBitmapChanged(Bitmap? value) => OnPropertyChanged(nameof(HasUserAvatar));

    public void SetUserAvatarPath(string? filePath)
    {
        var previous = UserAvatarBitmap;
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            UserAvatarBitmap = null;
            previous?.Dispose();
            return;
        }

        try
        {
            using var stream = File.OpenRead(filePath);
            UserAvatarBitmap = new Bitmap(stream);
        }
        catch
        {
            UserAvatarBitmap = null;
        }
        finally
        {
            previous?.Dispose();
        }
    }

    partial void OnPromptTextChanged(string value)
    {
        UpdateSlashCommandSuggestions(value);
    }

    public void InitializeFromSettings()
    {
        var settings = _getSettings();
        SelectedModel = settings.DefaultModel;
        SelectedEffort = string.IsNullOrWhiteSpace(settings.DefaultReasoningEffort) ? "medium" : settings.DefaultReasoningEffort;
        _settingsBaselinePolicy = settings.ApprovalPolicy;
        ApplyApprovalPolicyUi(settings.ApprovalPolicy);
        UsageInfo = CopilotUsageParser.Parse(null, settings.PreferredAuthMode);
        UsageBadgeText = UsageInfo.IsByok ? "BYOK" : "Usage";
        _hasLiveQuota = false;
        _lastRealtimeQuotaFetchUtc = DateTimeOffset.MinValue;

        RefreshActiveProjectMetadata();
        RefreshSessionList();

        var activePath = _getActiveWorkspacePath();
        var preferredSession = !string.IsNullOrWhiteSpace(activePath)
            ? ProjectGroups.FirstOrDefault(g => string.Equals(g.FolderPath, activePath, StringComparison.OrdinalIgnoreCase))?.Sessions.FirstOrDefault()
            : GeneralSessions.FirstOrDefault();

        if (preferredSession is not null)
        {
            LoadSessionById(preferredSession.Id);
        }
        else
        {
            CreateNewSession();
        }
    }

    public void SyncFromSettings()
    {
        var settings = _getSettings();
        _settingsBaselinePolicy = settings.ApprovalPolicy;
        ApplyApprovalPolicyUi(settings.ApprovalPolicy);

        if (!IsGenerating)
        {
            SelectedModel = settings.DefaultModel;
            SelectedEffort = string.IsNullOrWhiteSpace(settings.DefaultReasoningEffort) ? "medium" : settings.DefaultReasoningEffort;
        }
    }

    public void OnWorkspaceChanged()
    {
        RefreshActiveProjectMetadata();
        if (IsGenerating)
        {
            RefreshSessionList();
            return;
        }

        RefreshSessionList();
        var activePath = _getActiveWorkspacePath();
        var targetSession = !string.IsNullOrWhiteSpace(activePath)
            ? ProjectGroups.FirstOrDefault(g => string.Equals(g.FolderPath, activePath, StringComparison.OrdinalIgnoreCase))?.Sessions.FirstOrDefault()
            : GeneralSessions.FirstOrDefault();

        if (targetSession is not null)
        {
            LoadSessionById(targetSession.Id);
        }
        else
        {
            CreateNewSession();
        }
    }

    public void RefreshActiveProjectMetadata()
    {
        var activePath = _getActiveWorkspacePath();
        if (string.IsNullOrWhiteSpace(activePath) || !Directory.Exists(activePath))
        {
            ActiveProjectPath = string.Empty;
            ActiveProjectLabel = "No Project";
            ActiveGitBranch = string.Empty;
            ActiveInstructionsFileName = string.Empty;
            ActiveInstructionsPreview = string.Empty;
            return;
        }

        var full = Path.GetFullPath(activePath);
        ActiveProjectPath = full;
        var folderName = Path.GetFileName(full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        ActiveProjectLabel = string.IsNullOrWhiteSpace(folderName) ? full : folderName;

        var info = _workspaceService.Inspect(full);
        ActiveGitBranch = info.IsGitRepository ? info.GitBranch : string.Empty;
        ActiveInstructionsFileName = info.InstructionsFileName ?? string.Empty;
        ActiveInstructionsPreview = info.InstructionsPreview;
    }

    public void RefreshSessionList()
    {
        var settings = _getSettings();
        var orderedWorkspaces = _workspaceService.GetOrderedWorkspaces(settings);
        var activePath = _getActiveWorkspacePath();

        Projects.Clear();
        foreach (var ws in orderedWorkspaces)
        {
            Projects.Add(ws);
        }

        var expandedSnapshot = ProjectGroups.ToDictionary(
            static g => g.FolderPath,
            static g => g.IsExpanded,
            StringComparer.OrdinalIgnoreCase);

        var allSessions = _sessionStore.ListSessions();
        if (!string.IsNullOrWhiteSpace(SessionSearchQuery))
        {
            var q = SessionSearchQuery.Trim();
            allSessions = allSessions.Where(s => s.Title.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        ProjectGroups.Clear();
        var groupedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var isSearching = !string.IsNullOrWhiteSpace(SessionSearchQuery);
        foreach (var ws in orderedWorkspaces)
        {
            var isExpanded = isSearching || (expandedSnapshot.TryGetValue(ws.FolderPath, out var prevExpanded) && prevExpanded);
            var group = new ProjectTreeGroupViewModel
            {
                WorkspaceId = ws.Id,
                Name = ws.Name,
                FolderPath = ws.FolderPath,
                IsActive = string.Equals(ws.FolderPath, activePath, StringComparison.OrdinalIgnoreCase),
                IsExpanded = isExpanded
            };

            foreach (var s in allSessions.Where(s => string.Equals(s.WorkspacePath, ws.FolderPath, StringComparison.OrdinalIgnoreCase)))
            {
                group.Sessions.Add(s);
            }

            groupedPaths.Add(ws.FolderPath);
            ProjectGroups.Add(group);
        }

        GeneralSessions.Clear();
        foreach (var s in allSessions.Where(s => string.IsNullOrWhiteSpace(s.WorkspacePath) || !groupedPaths.Contains(s.WorkspacePath)))
        {
            GeneralSessions.Add(s);
        }

        OnPropertyChanged(nameof(HasProjectGroups));
        OnPropertyChanged(nameof(HasGeneralSessions));
    }

    public void CloseComposerPopovers()
    {
        IsSlashPopupOpen = false;
        IsProjectMenuOpen = false;
        IsPermissionsMenuOpen = false;
        IsAttachMenuOpen = false;
        IsUsagePopoverOpen = false;
        IsInstructionsPopupOpen = false;
    }

    public void AddAttachedPaths(IEnumerable<string> paths)
    {
        var added = 0;
        foreach (var raw in paths)
        {
            if (string.IsNullOrWhiteSpace(raw) || (!File.Exists(raw) && !Directory.Exists(raw)))
            {
                continue;
            }

            var item = AttachedItemViewModel.FromPath(raw);
            if (!AttachedItems.Any(a => string.Equals(a.Path, item.Path, StringComparison.OrdinalIgnoreCase)))
            {
                AttachedItems.Add(item);
                added++;
            }
        }

        if (added > 0)
        {
            OnPropertyChanged(nameof(HasAttachedItems));
        }
    }

    public bool TryPasteImagesFromClipboard()
    {
        if (PasteClipboardImages is null)
        {
            return false;
        }

        var pastedPaths = PasteClipboardImages();
        if (pastedPaths is not { Count: > 0 })
        {
            return false;
        }

        var beforeCount = AttachedItems.Count;
        AddAttachedPaths(pastedPaths);
        var addedCount = AttachedItems.Count - beforeCount;
        if (addedCount > 0)
        {
            var msg = addedCount == 1
                ? $"Attached {Path.GetFileName(pastedPaths[0])} from clipboard."
                : $"Attached {addedCount} images from clipboard.";
            _showToast("Image Pasted", msg, ToastKind.Info);
        }

        return true;
    }

    public void CancelActiveTurn()
    {
        CancelAllPendingPermissions();
        try
        {
            _activeTurnCts?.Cancel();
        }
        catch
        {
            // Abaikan error saat pembatalan shutdown
        }
    }

    public void Dispose()
    {
        _acpClient.SessionUpdated -= OnAcpSessionUpdated;
        if (ReferenceEquals(_acpClient.PermissionHandler, (Func<AcpPermissionRequest, CancellationToken, Task<AcpPermissionDecision>>)HandlePermissionRequestAsync))
        {
            _acpClient.PermissionHandler = null;
        }
        _turnElapsedTimer?.Stop();
        _turnElapsedTimer = null;
        CancelActiveTurn();
        UserAvatarBitmap?.Dispose();
        UserAvatarBitmap = null;
    }

    [RelayCommand]
    public void ToggleSidebar() => IsSidebarVisible = !IsSidebarVisible;

    [RelayCommand]
    private void ToggleProjectGroupExpanded(ProjectTreeGroupViewModel? group)
    {
        if (group is not null)
        {
            group.IsExpanded = !group.IsExpanded;
        }
    }

    [RelayCommand]
    private void CollapseAllProjects()
    {
        foreach (var group in ProjectGroups)
        {
            group.IsExpanded = false;
        }
    }

    [RelayCommand]
    public void CreateNewSession()
    {
        if (IsGenerating)
        {
            _showToast("Busy", "Stop or wait for the current response before creating a new session.", ToastKind.Warning);
            return;
        }

        CloseComposerPopovers();
        var workspace = _getActiveWorkspacePath();
        _acpClient.ResetSessionApprovals();
        _currentSession = new ChatSessionRecord
        {
            Title = "New Session",
            WorkspacePath = workspace,
            Model = SelectedModel,
            ReasoningEffort = SelectedEffort
        };

        SessionTitle = _currentSession.Title;
        ActivePlanSummary = string.Empty;
        Messages.Clear();
        AttachedItems.Clear();
        OnPropertyChanged(nameof(HasMessages));
        OnPropertyChanged(nameof(HasAttachedItems));
        OnPropertyChanged(nameof(CurrentSessionId));
    }

    [RelayCommand]
    private void CreateNewSessionInProject(string? folderPath)
    {
        if (IsGenerating)
        {
            _showToast("Busy", "Stop or wait for the current response first.", ToastKind.Warning);
            return;
        }

        if (!string.IsNullOrWhiteSpace(folderPath) &&
            !string.Equals(folderPath, _getActiveWorkspacePath(), StringComparison.OrdinalIgnoreCase))
        {
            _activateWorkspace(folderPath);
        }

        CreateNewSession();
    }

    [RelayCommand]
    private void CreateNewGeneralSession()
    {
        if (IsGenerating)
        {
            _showToast("Busy", "Stop or wait for the current response first.", ToastKind.Warning);
            return;
        }

        _clearActiveWorkspace();
        CreateNewSession();
    }

    [RelayCommand]
    public void LoadSessionById(string? sessionId)
    {
        if (string.IsNullOrWhiteSpace(sessionId) || IsGenerating)
        {
            return;
        }

        var loaded = _sessionStore.LoadSession(sessionId);
        if (loaded is null)
        {
            return;
        }

        CloseComposerPopovers();

        if (!string.IsNullOrWhiteSpace(loaded.WorkspacePath) && Directory.Exists(loaded.WorkspacePath))
        {
            if (!string.Equals(loaded.WorkspacePath, _getActiveWorkspacePath(), StringComparison.OrdinalIgnoreCase))
            {
                _activateWorkspace(loaded.WorkspacePath);
            }
        }
        else if (!string.IsNullOrWhiteSpace(_getActiveWorkspacePath()))
        {
            _clearActiveWorkspace();
        }

        loaded.AcpSessionId = string.Empty;
        _acpClient.ResetSessionApprovals();
        _currentSession = loaded;
        SessionTitle = loaded.Title;
        ActivePlanSummary = string.Empty;

        Messages.Clear();
        foreach (var msg in loaded.Messages)
        {
            Messages.Add(ChatMessageViewModel.FromModel(msg));
        }

        OnPropertyChanged(nameof(HasMessages));
        OnPropertyChanged(nameof(CurrentSessionId));
        ScrollToBottomRequested?.Invoke();
    }

    [RelayCommand]
    private void ToggleProjectMenu()
    {
        var next = !IsProjectMenuOpen;
        CloseComposerPopovers();
        if (next)
        {
            RefreshSessionList();
        }
        IsProjectMenuOpen = next;
    }

    [RelayCommand]
    private void SelectProject(WorkspaceItem? item)
    {
        IsProjectMenuOpen = false;
        if (item is null)
        {
            return;
        }

        if (IsGenerating)
        {
            _showToast("Busy", "Stop or wait for the current response before switching project.", ToastKind.Warning);
            return;
        }

        _activateWorkspace(item.FolderPath);
    }

    [RelayCommand]
    private void SelectNoProject()
    {
        IsProjectMenuOpen = false;
        if (IsGenerating)
        {
            _showToast("Busy", "Stop or wait for the current response before switching to No Project.", ToastKind.Warning);
            return;
        }

        _clearActiveWorkspace();
    }

    [RelayCommand]
    private async Task BrowseNewProjectAsync()
    {
        IsProjectMenuOpen = false;
        if (PickFolderAsync is null || IsGenerating)
        {
            return;
        }

        var path = await PickFolderAsync().ConfigureAwait(true);
        if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path))
        {
            _activateWorkspace(path);
        }
    }

    [RelayCommand]
    private void RemoveProject(string? workspaceId)
    {
        if (IsGenerating)
        {
            _showToast("Busy", "Stop or wait for the current response before removing a project.", ToastKind.Warning);
            return;
        }

        if (!string.IsNullOrWhiteSpace(workspaceId))
        {
            _removeWorkspaceById(workspaceId);
        }
    }

    [RelayCommand]
    private void OpenActiveProjectInExplorer()
    {
        if (!string.IsNullOrWhiteSpace(ActiveProjectPath) && Directory.Exists(ActiveProjectPath))
        {
            OpenPathInExplorer?.Invoke(ActiveProjectPath);
        }
    }

    [RelayCommand]
    private void OpenActiveProjectInTerminal()
    {
        if (!string.IsNullOrWhiteSpace(ActiveProjectPath) && Directory.Exists(ActiveProjectPath))
        {
            OpenTerminalInPath?.Invoke(ActiveProjectPath);
        }
    }

    [RelayCommand]
    private void ToggleInstructionsPopup()
    {
        var next = !IsInstructionsPopupOpen;
        CloseComposerPopovers();
        IsInstructionsPopupOpen = next;
    }

    [RelayCommand]
    private void TogglePermissionsMenu()
    {
        var next = !IsPermissionsMenuOpen;
        CloseComposerPopovers();
        IsPermissionsMenuOpen = next;
    }

    [RelayCommand]
    private void SelectPermissionPolicy(string? policyName)
    {
        IsPermissionsMenuOpen = false;
        if (string.IsNullOrWhiteSpace(policyName) || !Enum.TryParse<ToolApprovalPolicy>(policyName, out var policy))
        {
            return;
        }

        ApplyApprovalPolicyUi(policy);
        _acpClient.UpdateApprovalPolicy(policy);

        var settings = _getSettings();
        settings.ApprovalPolicy = policy;
        _saveSettings(settings);
        _syncSettingsApprovalPolicy(policy);

        _showToast("Local Permissions", $"Switched to {ActivePermissionLabel}.", ToastKind.Info);
    }

    [RelayCommand]
    private void ToggleAttachMenu()
    {
        var next = !IsAttachMenuOpen;
        CloseComposerPopovers();
        IsAttachMenuOpen = next;
    }

    [RelayCommand]
    private async Task AttachFilesAsync()
    {
        IsAttachMenuOpen = false;
        if (PickContextFilesAsync is null)
        {
            return;
        }

        var files = await PickContextFilesAsync().ConfigureAwait(true);
        AddAttachedPaths(files);
    }

    [RelayCommand]
    private async Task AttachImagesAsync()
    {
        IsAttachMenuOpen = false;
        if (PickImageFilesAsync is null)
        {
            return;
        }

        var images = await PickImageFilesAsync().ConfigureAwait(true);
        AddAttachedPaths(images);
    }

    [RelayCommand]
    private async Task AttachFolderAsync()
    {
        IsAttachMenuOpen = false;
        if (PickFolderAsync is null)
        {
            return;
        }

        var folder = await PickFolderAsync().ConfigureAwait(true);
        if (!string.IsNullOrWhiteSpace(folder))
        {
            AddAttachedPaths([folder]);
        }
    }

    [RelayCommand]
    private void OpenSlashFromAttachMenu()
    {
        IsAttachMenuOpen = false;
        FilterSlashCommands(string.Empty);
        IsSlashPopupOpen = FilteredSlashCommands.Count > 0;
    }

    [RelayCommand]
    private void RemoveAttachedItem(AttachedItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        AttachedItems.Remove(item);
        OnPropertyChanged(nameof(HasAttachedItems));
    }

    private void ApplyUsageInfo(CopilotUsageInfo info)
    {
        UsageInfo = info;
        UsageBadgeText = info.IsByok
            ? "BYOK"
            : info.IsUnlimitedCredits
                ? "∞"
                : info.CreditsPercentUsed.HasValue
                    ? $"{info.CreditsPercentUsed.Value:0}%"
                    : "Usage";
    }

    // Hasil /usage CLI hanya ditampilkan bila belum ada data kuota live, atau bila memuat persentase kredit
    private void ApplyCliUsageInfo(CopilotUsageInfo parsed)
    {
        if (_hasLiveQuota && !parsed.CreditsPercentUsed.HasValue && !parsed.IsUnlimitedCredits && !parsed.IsByok)
        {
            return;
        }

        _hasLiveQuota = false;
        ApplyUsageInfo(parsed);
    }

    public async Task<bool> TryRefreshRealtimeQuotaSilentAsync(bool force = false)
    {
        var settings = _getSettings();
        if (settings.PreferredAuthMode == AuthMode.ByokProvider && settings.Byok.Enabled)
        {
            _hasLiveQuota = false;
            ApplyUsageInfo(CopilotUsageParser.Parse(null, AuthMode.ByokProvider));
            return true;
        }

        // Throttle / refresh sedang berjalan bukan kegagalan: data live yang sudah tampil tetap valid
        if (!force && (DateTimeOffset.UtcNow - _lastRealtimeQuotaFetchUtc) < TimeSpan.FromSeconds(20))
        {
            return _hasLiveQuota;
        }

        if (IsRefreshingUsage)
        {
            return _hasLiveQuota;
        }

        IsRefreshingUsage = true;
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        try
        {
            var info = await _quotaService.TryFetchRealtimeQuotaAsync(settings, cts.Token).ConfigureAwait(true);
            if (info is null)
            {
                // Gagal sesaat: pertahankan tampilan live sebelumnya, jangan jatuh ke /usage
                return _hasLiveQuota;
            }

            _lastRealtimeQuotaFetchUtc = DateTimeOffset.UtcNow;
            _hasLiveQuota = true;
            ApplyUsageInfo(info);
            return true;
        }
        finally
        {
            IsRefreshingUsage = false;
        }
    }

    [RelayCommand]
    private void ToggleUsagePopover()
    {
        var next = !IsUsagePopoverOpen;
        CloseComposerPopovers();
        IsUsagePopoverOpen = next;
        if (next)
        {
            _ = RefreshUsageFromPopoverAsync();
        }
    }

    // Saat popover dibuka: coba API realtime dulu; bila token tidak cocok dengan akun aktif
    // (mis. akun gh berbeda), lanjutkan ke /usage agar angka yang tampil milik akun CLI aktif.
    private async Task RefreshUsageFromPopoverAsync()
    {
        var liveOk = await TryRefreshRealtimeQuotaSilentAsync(force: false).ConfigureAwait(true);
        if (!liveOk && !IsGenerating)
        {
            await RefreshUsageCoreAsync(skipRealtime: true, silentBusy: true).ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private Task RefreshUsageAsync() => RefreshUsageCoreAsync(skipRealtime: false);

    private async Task RefreshUsageCoreAsync(bool skipRealtime, bool silentBusy = false)
    {
        if (IsRefreshingUsage)
        {
            return;
        }

        var settings = _getSettings();
        if (settings.PreferredAuthMode == AuthMode.ByokProvider && settings.Byok.Enabled)
        {
            ApplyUsageInfo(CopilotUsageParser.Parse(null, AuthMode.ByokProvider));
            return;
        }

        // Prioritas 1: Live GitHub API memakai token akun aktif (PAT/OAuth/gh yang cocok)
        if (!skipRealtime)
        {
            var liveOk = await TryRefreshRealtimeQuotaSilentAsync(force: true).ConfigureAwait(true);
            if (liveOk)
            {
                return;
            }
        }

        // Prioritas 2: Fallback ke slash command /usage lewat ACP
        if (IsGenerating)
        {
            if (!silentBusy)
            {
                _showToast("Busy", "Wait for the current response before querying /usage via CLI.", ToastKind.Warning);
            }

            return;
        }

        IsRefreshingUsage = true;
        IsGenerating = true;
        using var usageCts = new CancellationTokenSource(TimeSpan.FromSeconds(25));

        try
        {
            var engineOk = await _ensureEngineReadyAsync(usageCts.Token).ConfigureAwait(true);
            if (!engineOk)
            {
                return;
            }

            var workspace = _getActiveWorkspacePath();
            if (string.IsNullOrWhiteSpace(_currentSession.AcpSessionId))
            {
                _currentSession.WorkspacePath = workspace;
                var mcpServers = _mcpConfigService.LoadServers();
                var acpSession = await _acpClient.NewSessionAsync(workspace, mcpServers, usageCts.Token).ConfigureAwait(true);
                _currentSession.AcpSessionId = acpSession.SessionId;
                _connectorWarningToastShown = false;
            }

            _silentUsageBuffer.Clear();
            _isCapturingSilentUsage = true;

            await _acpClient.SendPromptAsync(
                _currentSession.AcpSessionId,
                "/usage",
                null,
                usageCts.Token).ConfigureAwait(true);

            var parsed = CopilotUsageParser.Parse(_silentUsageBuffer.ToString(), settings.PreferredAuthMode);
            ApplyCliUsageInfo(parsed);
        }
        catch (Exception ex)
        {
            _logger.Warning("Usage", $"Could not refresh Copilot usage: {ex.Message}");
            if (!silentBusy)
            {
                _showToast("Usage Refresh", "Unable to query /usage right now. Check Live Logs.", ToastKind.Warning);
            }
        }
        finally
        {
            _isCapturingSilentUsage = false;
            IsGenerating = false;
            IsRefreshingUsage = false;
        }
    }

    [RelayCommand]
    private void OpenCopilotBilling()
    {
        OpenUrlInBrowser?.Invoke("https://github.com/settings/copilot");
    }

    [RelayCommand]
    private void OpenSettings() => _openSettingsTab();

    [RelayCommand]
    private void BeginRenameTitle()
    {
        EditableTitle = SessionTitle;
        IsRenamingTitle = true;
    }

    [RelayCommand]
    private void CommitRenameTitle()
    {
        if (!string.IsNullOrWhiteSpace(EditableTitle))
        {
            SessionTitle = EditableTitle.Trim();
            _currentSession.Title = SessionTitle;
            PersistCurrentSession();
            RefreshSessionList();
        }

        IsRenamingTitle = false;
    }

    [RelayCommand]
    private void CancelRenameTitle() => IsRenamingTitle = false;

    [RelayCommand]
    private async Task DeleteSessionAsync(string? sessionId)
    {
        if (IsGenerating)
        {
            _showToast("Busy", "Stop the active response before deleting a session.", ToastKind.Warning);
            return;
        }

        var targetId = string.IsNullOrWhiteSpace(sessionId) ? _currentSession.Id : sessionId;
        if (string.IsNullOrWhiteSpace(targetId))
        {
            return;
        }

        var confirmed = await _confirmAsync(
            "Delete Session",
            "Are you sure you want to permanently delete this conversation history?",
            "Delete").ConfigureAwait(true);

        if (!confirmed)
        {
            return;
        }

        _sessionStore.DeleteSession(targetId);
        RefreshSessionList();

        if (string.Equals(_currentSession.Id, targetId, StringComparison.Ordinal))
        {
            var activePath = _getActiveWorkspacePath();
            var next = !string.IsNullOrWhiteSpace(activePath)
                ? ProjectGroups.FirstOrDefault(g => string.Equals(g.FolderPath, activePath, StringComparison.OrdinalIgnoreCase))?.Sessions.FirstOrDefault()
                : GeneralSessions.FirstOrDefault();

            if (next is not null)
            {
                LoadSessionById(next.Id);
            }
            else
            {
                CreateNewSession();
            }
        }

        _showToast("Deleted", "Conversation session deleted.", ToastKind.Info);
    }

    [RelayCommand]
    private async Task ExportSessionMarkdownAsync()
    {
        try
        {
            PersistCurrentSession();
            var markdown = _sessionStore.ExportToMarkdown(_currentSession);

            if (SaveMarkdownFileAsync is not null)
            {
                var safeName = $"{SanitizeTitle(_currentSession.Title)}.md";
                var savedPath = await SaveMarkdownFileAsync(safeName, "Markdown (*.md)", markdown).ConfigureAwait(true);
                if (!string.IsNullOrWhiteSpace(savedPath))
                {
                    _showToast("Exported", $"Saved Markdown to {Path.GetFileName(savedPath)}.", ToastKind.Success);
                }
            }
            else
            {
                var exportedPath = _sessionStore.ExportToMarkdownFile(_currentSession);
                _showToast("Exported", $"Saved to {exportedPath}.", ToastKind.Success);
            }
        }
        catch (Exception ex)
        {
            _showToast("Export Failed", ex.Message, ToastKind.Error);
        }
    }

    [RelayCommand]
    private void ApplySlashCommand(SlashCommandItemViewModel? command)
    {
        if (command is null)
        {
            return;
        }

        PromptText = string.IsNullOrWhiteSpace(command.InputHint)
            ? command.SlashName
            : $"{command.SlashName} ";
        IsSlashPopupOpen = false;
    }

    [RelayCommand]
    private void ToggleSlashPopup()
    {
        var next = !IsSlashPopupOpen;
        CloseComposerPopovers();
        if (next)
        {
            FilterSlashCommands(string.Empty);
            IsSlashPopupOpen = FilteredSlashCommands.Count > 0;
        }
    }

    [RelayCommand]
    private async Task SendPromptAsync()
    {
        var text = (PromptText ?? string.Empty).Trim();
        if ((string.IsNullOrWhiteSpace(text) && AttachedItems.Count == 0) || IsGenerating)
        {
            return;
        }

        CloseComposerPopovers();
        IsGenerating = true;
        _activeTurnCts = new CancellationTokenSource();
        var turnToken = _activeTurnCts.Token;

        var settings = _getSettings();
        var needsRestart =
            !string.Equals(settings.DefaultModel, SelectedModel, StringComparison.Ordinal) ||
            !string.Equals(settings.DefaultReasoningEffort, SelectedEffort, StringComparison.OrdinalIgnoreCase);

        // Tambahkan folder lampiran baru ke --add-dir agar Copilot CLI dapat mengaksesnya
        var folderSnapshot = AttachedItems
            .Where(static a => a.Kind == AttachedItemKind.Folder)
            .Select(static a => a.Path)
            .ToList();

        foreach (var dir in folderSnapshot)
        {
            if (!settings.AdditionalDirectories.Contains(dir, StringComparer.OrdinalIgnoreCase))
            {
                settings.AdditionalDirectories.Add(dir);
                needsRestart = true;
            }
        }

        settings.DefaultModel = SelectedModel;
        settings.DefaultReasoningEffort = SelectedEffort;
        _saveSettings(settings);

        var hasOnlyImages = AttachedItems.Count > 0 && AttachedItems.All(static a => a.Kind == AttachedItemKind.Image);
        var filesSnapshot = AttachedItems.Select(static a => a.Path).ToList();
        var effectivePrompt = !string.IsNullOrWhiteSpace(text)
            ? text
            : hasOnlyImages
                ? "Please analyze the attached image(s)."
                : "Please analyze the attached file(s).";
        AttachedItems.Clear();
        OnPropertyChanged(nameof(HasAttachedItems));
        PromptText = string.Empty;

        var userMsg = new ChatMessageViewModel
        {
            Role = ChatRole.User,
            Content = text,
            Timestamp = DateTimeOffset.UtcNow
        };
        foreach (var f in filesSnapshot)
        {
            userMsg.AttachedFiles.Add(f);
        }
        Messages.Add(userMsg);

        if (_currentSession.Messages.Count == 0 && _currentSession.Title == "New Session")
        {
            var titleSeed = !string.IsNullOrWhiteSpace(text)
                ? text
                : filesSnapshot.Count == 1
                    ? Path.GetFileName(filesSnapshot[0])
                    : $"{filesSnapshot.Count} attachments";
            _currentSession.Title = BuildTitleFromPrompt(titleSeed);
            SessionTitle = _currentSession.Title;
        }

        var assistantMsg = new ChatMessageViewModel
        {
            Role = ChatRole.Assistant,
            Timestamp = DateTimeOffset.UtcNow,
            IsStreaming = true
        };
        _activeAssistantMessage = assistantMsg;
        _initialChunkBuffer = string.Empty;
        _initialChunkDecided = false;
        Messages.Add(assistantMsg);
        OnPropertyChanged(nameof(HasMessages));
        ScrollToBottomRequested?.Invoke();

        _turnElapsedTimer?.Stop();
        _turnStopwatch.Restart();
        _turnElapsedTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _turnElapsedTimer.Tick += (_, _) =>
        {
            if (_activeAssistantMessage is { } current)
            {
                current.WorkedDurationSeconds = _turnStopwatch.Elapsed.TotalSeconds;
            }
        };
        _turnElapsedTimer.Start();

        var shouldPersist = true;
        try
        {
            if (needsRestart && _acpClient.State == AcpEngineState.Running)
            {
                _showToast("Updating ACP Context", "Restarting ACP engine for updated model, effort, or folder permissions...", ToastKind.Info);
                await _acpClient.StopAsync(turnToken).ConfigureAwait(true);
                _currentSession.AcpSessionId = string.Empty;
            }

            var engineOk = await _ensureEngineReadyAsync(turnToken).ConfigureAwait(true);
            if (!engineOk)
            {
                assistantMsg.IsStreaming = false;
                assistantMsg.IsError = true;
                assistantMsg.AppendAssistantText("Copilot CLI ACP engine is not ready. Please install Copilot CLI and sign in first.");
                shouldPersist = _currentSession.Messages.Count > 0;
                return;
            }

            var workspace = _getActiveWorkspacePath();
            if (string.IsNullOrWhiteSpace(_currentSession.AcpSessionId) ||
                !string.Equals(_currentSession.WorkspacePath, workspace, StringComparison.OrdinalIgnoreCase))
            {
                _currentSession.WorkspacePath = workspace;
                var mcpServers = _mcpConfigService.LoadServers();
                var acpSession = await _acpClient.NewSessionAsync(workspace, mcpServers, turnToken).ConfigureAwait(true);
                _currentSession.AcpSessionId = acpSession.SessionId;
                _connectorWarningToastShown = false;

                foreach (var model in acpSession.AvailableModels)
                {
                    if (!AvailableModels.Contains(model, StringComparer.OrdinalIgnoreCase))
                    {
                        AvailableModels.Add(model);
                    }
                }
            }

            var result = await _acpClient.SendPromptAsync(
                _currentSession.AcpSessionId,
                effectivePrompt,
                filesSnapshot,
                turnToken).ConfigureAwait(true);

            if (result.WasCancelled && string.IsNullOrWhiteSpace(assistantMsg.Content))
            {
                assistantMsg.AppendAssistantText("_Generation cancelled._");
            }
            else if (string.IsNullOrWhiteSpace(assistantMsg.Content))
            {
                assistantMsg.AppendAssistantText("_Completed without text output._");
            }
            else if (text.StartsWith("/usage", StringComparison.OrdinalIgnoreCase))
            {
                var parsed = CopilotUsageParser.Parse(assistantMsg.Content, settings.PreferredAuthMode);
                ApplyCliUsageInfo(parsed);
            }

            if (!result.WasCancelled)
            {
                var elapsed = ActivityTreeBuilder.FormatDuration(_turnStopwatch.Elapsed.TotalSeconds);
                _notifyDesktop(
                    "Copilot Finished",
                    $"\"{SessionTitle}\" completed ({elapsed}).",
                    DesktopNotificationKind.Completed);
            }
        }
        catch (OperationCanceledException)
        {
            if (string.IsNullOrWhiteSpace(assistantMsg.Content))
            {
                assistantMsg.AppendAssistantText("_Generation stopped by user._");
            }
        }
        catch (Exception ex)
        {
            _logger.Error("Chat", $"Prompt execution failed: {ex.Message}");
            assistantMsg.IsError = true;
            if (string.IsNullOrWhiteSpace(assistantMsg.Content))
            {
                assistantMsg.AppendAssistantText($"Error: {ex.Message}");
            }
            else
            {
                assistantMsg.AppendAssistantText($"\n\nError: {ex.Message}");
            }

            _notifyDesktop("Copilot Error", ex.Message, DesktopNotificationKind.Error);
        }
        finally
        {
            _turnElapsedTimer?.Stop();
            _turnElapsedTimer = null;
            _turnStopwatch.Stop();
            assistantMsg.WorkedDurationSeconds = _turnStopwatch.Elapsed.TotalSeconds;
            assistantMsg.IsStreaming = false;
            _activeAssistantMessage = null;
            IsGenerating = false;
            _activeTurnCts?.Dispose();
            _activeTurnCts = null;

            if (shouldPersist)
            {
                PersistCurrentSession();
                RefreshSessionList();
                _ = TryRefreshRealtimeQuotaSilentAsync(force: true);
            }
            ScrollToBottomRequested?.Invoke();
        }
    }

    [RelayCommand]
    private async Task StopGenerationAsync()
    {
        if (!IsGenerating)
        {
            return;
        }

        try
        {
            CancelAllPendingPermissions();

            if (!string.IsNullOrWhiteSpace(_currentSession.AcpSessionId))
            {
                await _acpClient.CancelSessionAsync(_currentSession.AcpSessionId).ConfigureAwait(false);
            }

            if (_activeTurnCts is not null)
            {
                await _activeTurnCts.CancelAsync().ConfigureAwait(false);
            }
        }
        catch
        {
            // Abaikan error saat cancel
        }
    }

    private void CancelAllPendingPermissions()
    {
        Dispatcher.UIThread.Post(() =>
        {
            foreach (var card in PendingPermissions.ToList())
            {
                card.CancelCommand.Execute(null);
            }
        });
    }

    private void OnAcpSessionUpdated(AcpSessionUpdate update)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_isCapturingSilentUsage)
            {
                if (update.Kind == AcpSessionUpdateKind.AgentMessageChunk && !string.IsNullOrEmpty(update.TextDelta))
                {
                    _silentUsageBuffer.Append(update.TextDelta);
                }
                return;
            }

            if (update.Kind == AcpSessionUpdateKind.AvailableCommandsUpdate)
            {
                ReplaceSlashCommands(update.AvailableCommands);
                return;
            }

            if (update.Kind == AcpSessionUpdateKind.Plan)
            {
                ActivePlanSummary = update.PlanEntries.Count == 0
                    ? string.Empty
                    : string.Join(" | ", update.PlanEntries.Select(static p => $"[{p.Status}] {p.Content}"));
                return;
            }

            var target = _activeAssistantMessage;
            if (target is null)
            {
                return;
            }

            if (!string.IsNullOrWhiteSpace(update.SessionId) &&
                !string.IsNullOrWhiteSpace(_currentSession.AcpSessionId) &&
                !string.Equals(update.SessionId, _currentSession.AcpSessionId, StringComparison.Ordinal))
            {
                return;
            }

            switch (update.Kind)
            {
                case AcpSessionUpdateKind.AgentMessageChunk:
                {
                    // Peringatan sistem CLI (mis. connector MCP gagal dimuat saat login PAT)
                    // bukan isi balasan: saring dari teks, catat ke log, toast sekali per sesi
                    var filteredDelta = CliWarningFilter.FilterInitialChunk(
                        ref _initialChunkBuffer,
                        ref _initialChunkDecided,
                        update.TextDelta,
                        out var warningStripped);
                    if (warningStripped)
                    {
                        _logger.Warning("MCP", "Copilot CLI could not load GitHub-hosted MCP connectors; local and self-hosted MCP servers remain available.");
                        if (!_connectorWarningToastShown)
                        {
                            _connectorWarningToastShown = true;
                            _showToast(
                                "MCP Connectors",
                                "GitHub-hosted MCP connectors could not be loaded with this sign-in. Local MCP servers remain available.",
                                ToastKind.Warning);
                        }
                    }

                    if (!string.IsNullOrEmpty(filteredDelta))
                    {
                        target.AppendAssistantText(filteredDelta);
                    }

                    ScrollToBottomRequested?.Invoke();
                    break;
                }

                case AcpSessionUpdateKind.AgentThoughtChunk:
                    target.Thinking += update.TextDelta;
                    break;

                case AcpSessionUpdateKind.ToolCall:
                case AcpSessionUpdateKind.ToolCallUpdate:
                    if (update.ToolCall is not null)
                    {
                        target.UpsertToolEvent(update.ToolCall);
                        ScrollToBottomRequested?.Invoke();
                    }
                    break;
            }
        });
    }

    private async Task<AcpPermissionDecision> HandlePermissionRequestAsync(
        AcpPermissionRequest request,
        CancellationToken cancellationToken)
    {
        var card = new PendingPermissionViewModel(request);

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            PendingPermissions.Add(card);
            OnPropertyChanged(nameof(HasPendingPermissions));
            ScrollToBottomRequested?.Invoke();
        });

        _notifyDesktop(
            "Approval Required",
            $"Copilot wants to run: {card.Title}",
            DesktopNotificationKind.ApprovalRequired);

        try
        {
            using var reg = cancellationToken.Register(() => card.CancelCommand.Execute(null));
            return await card.DecisionTask.ConfigureAwait(false);
        }
        finally
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                PendingPermissions.Remove(card);
                OnPropertyChanged(nameof(HasPendingPermissions));
            });
        }
    }

    private void PersistCurrentSession()
    {
        _currentSession.Title = SessionTitle;
        _currentSession.Model = SelectedModel;
        _currentSession.ReasoningEffort = SelectedEffort;
        _currentSession.Messages = Messages.Select(static m => m.ToModel()).ToList();
        _sessionStore.SaveSession(_currentSession);
    }

    private void SeedPermissionOptions()
    {
        PermissionOptions.Clear();
        PermissionOptions.Add(new LocalPermissionOptionViewModel
        {
            Policy = ToolApprovalPolicy.AskEveryTime,
            Title = "Request Review",
            Description = "Ask before running commands, edits, or sensitive operations.",
            IconName = "shield-check"
        });
        PermissionOptions.Add(new LocalPermissionOptionViewModel
        {
            Policy = ToolApprovalPolicy.ReadOnlyAuto,
            Title = "Auto",
            Description = "Automatically approve read/search tools; confirm writes & shell.",
            IconName = "shield"
        });
        PermissionOptions.Add(new LocalPermissionOptionViewModel
        {
            Policy = ToolApprovalPolicy.AutoApprove,
            Title = "Turbo",
            Description = "Run all commands and file edits without confirmation prompts.",
            IconName = "shield-alert"
        });
    }

    private void ApplyApprovalPolicyUi(ToolApprovalPolicy policy)
    {
        ActiveApprovalPolicy = policy;
        (ActivePermissionLabel, ActivePermissionIcon) = policy switch
        {
            ToolApprovalPolicy.ReadOnlyAuto => ("Auto", "shield"),
            ToolApprovalPolicy.AutoApprove => ("Turbo", "shield-alert"),
            _ => ("Request Review", "shield-check")
        };

        foreach (var opt in PermissionOptions)
        {
            opt.IsSelected = opt.Policy == policy;
            opt.IsFromSettings = opt.Policy == _settingsBaselinePolicy;
        }
    }

    private void SeedDefaultSlashCommands()
    {
        _allSlashCommands.Clear();
        _allSlashCommands.AddRange(
        [
            new SlashCommandItemViewModel { SlashName = "/plan", Description = "Create an implementation plan before editing code", InputHint = "<task>" },
            new SlashCommandItemViewModel { SlashName = "/review", Description = "Review changes or specific files in the workspace", InputHint = "[target]" },
            new SlashCommandItemViewModel { SlashName = "/research", Description = "Deep-dive investigation across codebase and docs", InputHint = "<topic>" },
            new SlashCommandItemViewModel { SlashName = "/compact", Description = "Summarize conversation history to free context window" },
            new SlashCommandItemViewModel { SlashName = "/context", Description = "Inspect current context window and token usage" },
            new SlashCommandItemViewModel { SlashName = "/usage", Description = "Show Copilot session and premium request usage" },
            new SlashCommandItemViewModel { SlashName = "/model", Description = "Inspect or switch active Copilot model", InputHint = "[model]" },
            new SlashCommandItemViewModel { SlashName = "/mcp", Description = "Inspect configured MCP servers", InputHint = "list" },
            new SlashCommandItemViewModel { SlashName = "/session", Description = "Inspect current ACP session metadata", InputHint = "info" }
        ]);
    }

    private void ReplaceSlashCommands(IReadOnlyList<AcpCommandInfo> commands)
    {
        if (commands.Count == 0)
        {
            return;
        }

        _allSlashCommands.Clear();
        foreach (var cmd in commands)
        {
            _allSlashCommands.Add(new SlashCommandItemViewModel
            {
                SlashName = cmd.SlashName,
                Description = cmd.Description,
                InputHint = cmd.InputHint
            });
        }

        if (IsSlashPopupOpen)
        {
            UpdateSlashCommandSuggestions(PromptText);
        }
    }

    private void UpdateSlashCommandSuggestions(string? rawPrompt)
    {
        var text = rawPrompt ?? string.Empty;
        if (!text.StartsWith('/') || text.Contains('\n') || text.Contains(' '))
        {
            IsSlashPopupOpen = false;
            return;
        }

        FilterSlashCommands(text);
        IsSlashPopupOpen = FilteredSlashCommands.Count > 0;
    }

    private void FilterSlashCommands(string prefix)
    {
        FilteredSlashCommands.Clear();
        var query = prefix.Trim();

        foreach (var cmd in _allSlashCommands)
        {
            if (string.IsNullOrEmpty(query) ||
                cmd.SlashName.StartsWith(query, StringComparison.OrdinalIgnoreCase) ||
                cmd.Description.Contains(query.TrimStart('/'), StringComparison.OrdinalIgnoreCase))
            {
                FilteredSlashCommands.Add(cmd);
            }
        }
    }

    private static string BuildTitleFromPrompt(string prompt)
    {
        var singleLine = prompt.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return singleLine.Length <= 42 ? singleLine : singleLine[..42] + "...";
    }

    private static string SanitizeTitle(string title)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(title.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(cleaned) ? "session" : cleaned;
    }
}
