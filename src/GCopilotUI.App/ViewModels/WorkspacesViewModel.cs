using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GCopilotUI.Core.Models;
using GCopilotUI.Core.Services;

namespace GCopilotUI.App.ViewModels;

// ViewModel untuk tab Workspaces (manajemen folder proyek, status Git, dan file instruksi proyek)
public sealed partial class WorkspacesViewModel : ObservableObject
{
    private readonly WorkspaceService _workspaceService;
    private readonly Func<AppSettings> _getSettings;
    private readonly Action<AppSettings> _saveSettings;
    private readonly Action<string> _activateWorkspaceAndOpenChat;
    private readonly Action<string?> _onActiveWorkspaceRemoved;
    private readonly Action<string, string, ToastKind> _showToast;

    [ObservableProperty] private string _newFolderPath = string.Empty;
    [ObservableProperty] private WorkspaceItem? _selectedWorkspace;
    [ObservableProperty] private WorkspaceInspectionInfo _inspection = new();

    public WorkspacesViewModel(
        WorkspaceService workspaceService,
        Func<AppSettings> getSettings,
        Action<AppSettings> saveSettings,
        Action<string> activateWorkspaceAndOpenChat,
        Action<string?> onActiveWorkspaceRemoved,
        Action<string, string, ToastKind> showToast)
    {
        _workspaceService = workspaceService;
        _getSettings = getSettings;
        _saveSettings = saveSettings;
        _activateWorkspaceAndOpenChat = activateWorkspaceAndOpenChat;
        _onActiveWorkspaceRemoved = onActiveWorkspaceRemoved;
        _showToast = showToast;
    }

    public ObservableCollection<WorkspaceItem> Workspaces { get; } = [];

    public Func<Task<string?>>? PickFolderAsync { get; set; }
    public Action<string>? OpenFolderInExplorer { get; set; }

    public string GitBranchDisplay =>
        string.IsNullOrWhiteSpace(Inspection.GitBranch) ? "Not a Git repo" : Inspection.GitBranch;

    public string InstructionsFileDisplay =>
        string.IsNullOrWhiteSpace(Inspection.InstructionsFileName) ? "None found" : Inspection.InstructionsFileName;

    public string InstructionsPreviewDisplay =>
        string.IsNullOrWhiteSpace(Inspection.InstructionsPreview)
            ? "No .github/copilot-instructions.md or AGENTS.md found in this workspace."
            : Inspection.InstructionsPreview;

    partial void OnSelectedWorkspaceChanged(WorkspaceItem? value)
    {
        Inspection = value is null
            ? new WorkspaceInspectionInfo()
            : _workspaceService.Inspect(value.FolderPath);
    }

    partial void OnInspectionChanged(WorkspaceInspectionInfo value)
    {
        OnPropertyChanged(nameof(GitBranchDisplay));
        OnPropertyChanged(nameof(InstructionsFileDisplay));
        OnPropertyChanged(nameof(InstructionsPreviewDisplay));
    }

    public void Refresh()
    {
        var settings = _getSettings();
        var ordered = _workspaceService.GetOrderedWorkspaces(settings);
        var currentSelectedId = SelectedWorkspace?.Id ?? settings.ActiveWorkspaceId;

        Workspaces.Clear();
        foreach (var item in ordered)
        {
            Workspaces.Add(item);
        }

        SelectedWorkspace = Workspaces.FirstOrDefault(w => string.Equals(w.Id, currentSelectedId, StringComparison.Ordinal))
                            ?? Workspaces.FirstOrDefault();
    }

    [RelayCommand]
    private async Task BrowseFolderAsync()
    {
        if (PickFolderAsync is null)
        {
            return;
        }

        var path = await PickFolderAsync().ConfigureAwait(true);
        if (!string.IsNullOrWhiteSpace(path))
        {
            NewFolderPath = path;
            AddWorkspace();
        }
    }

    [RelayCommand]
    private void AddWorkspace()
    {
        var path = (NewFolderPath ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(path))
        {
            _showToast("Path Required", "Enter or browse a valid project directory path.", ToastKind.Warning);
            return;
        }

        if (!Directory.Exists(path))
        {
            _showToast("Folder Not Found", $"Directory does not exist: {path}", ToastKind.Error);
            return;
        }

        var settings = _getSettings();
        var added = _workspaceService.AddOrUpdateWorkspace(settings, path);
        _saveSettings(settings);

        NewFolderPath = string.Empty;
        Refresh();
        SelectedWorkspace = Workspaces.FirstOrDefault(w => w.Id == added.Id);
        _showToast("Workspace Added", $"Added {added.Name}.", ToastKind.Success);
    }

    [RelayCommand]
    private void TogglePin(WorkspaceItem? item)
    {
        if (item is null)
        {
            return;
        }

        var settings = _getSettings();
        var target = settings.Workspaces.FirstOrDefault(w => w.Id == item.Id);
        if (target is null)
        {
            return;
        }

        target.IsPinned = !target.IsPinned;
        _saveSettings(settings);
        Refresh();
    }

    [RelayCommand]
    private void RemoveWorkspace(WorkspaceItem? item)
    {
        if (item is null)
        {
            return;
        }

        var settings = _getSettings();
        var removedActive = string.Equals(settings.ActiveWorkspaceId, item.Id, StringComparison.Ordinal);
        settings.Workspaces.RemoveAll(w => w.Id == item.Id);
        string? nextFolderPath = null;
        if (removedActive)
        {
            var next = settings.Workspaces.FirstOrDefault();
            settings.ActiveWorkspaceId = next?.Id ?? string.Empty;
            nextFolderPath = next?.FolderPath;
        }

        _saveSettings(settings);
        Refresh();
        if (removedActive)
        {
            _onActiveWorkspaceRemoved(nextFolderPath);
        }
        _showToast("Removed", $"Removed {item.Name} from workspace list.", ToastKind.Info);
    }

    [RelayCommand]
    private void OpenInChat(WorkspaceItem? item)
    {
        var target = item ?? SelectedWorkspace;
        if (target is null)
        {
            return;
        }

        _activateWorkspaceAndOpenChat(target.FolderPath);
    }

    [RelayCommand]
    private void OpenInExplorer(WorkspaceItem? item)
    {
        var target = item ?? SelectedWorkspace;
        if (target is not null && Directory.Exists(target.FolderPath))
        {
            OpenFolderInExplorer?.Invoke(target.FolderPath);
        }
    }
}
