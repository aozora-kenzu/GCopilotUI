using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GCopilotUI.Core.Models;
using GCopilotUI.Core.Services;

namespace GCopilotUI.App.ViewModels;

// ViewModel untuk tab MCP & Tools (CRUD mcp-config.json, filter --available-tools / --excluded-tools, dan sandbox)
public sealed partial class McpToolsViewModel : ObservableObject
{
    private readonly McpConfigService _mcpConfigService;
    private readonly PortableStorageService _storage;
    private readonly Func<AppSettings> _getSettings;
    private readonly Action<AppSettings> _saveSettings;
    private readonly Action<string, string, ToastKind> _showToast;

    [ObservableProperty] private string _serverName = string.Empty;
    [ObservableProperty] private McpServerType _serverType = McpServerType.LocalStdio;
    [ObservableProperty] private string _command = string.Empty;
    [ObservableProperty] private string _argsText = string.Empty;
    [ObservableProperty] private string _url = string.Empty;
    [ObservableProperty] private string _toolsText = "*";

    [ObservableProperty] private string _availableTools = string.Empty;
    [ObservableProperty] private string _excludedTools = string.Empty;
    [ObservableProperty] private bool _enableSandbox;

    public McpToolsViewModel(
        McpConfigService mcpConfigService,
        PortableStorageService storage,
        Func<AppSettings> getSettings,
        Action<AppSettings> saveSettings,
        Action<string, string, ToastKind> showToast)
    {
        _mcpConfigService = mcpConfigService;
        _storage = storage;
        _getSettings = getSettings;
        _saveSettings = saveSettings;
        _showToast = showToast;
    }

    public ObservableCollection<McpServerRowViewModel> Servers { get; } = [];
    public IReadOnlyList<McpServerType> ServerTypes { get; } = [McpServerType.LocalStdio, McpServerType.Http, McpServerType.Sse];

    public string McpConfigFilePath => _storage.McpConfigFilePath;
    public bool IsStdioType => ServerType == McpServerType.LocalStdio;
    public bool IsRemoteType => ServerType != McpServerType.LocalStdio;
    public bool HasServers => Servers.Count > 0;

    partial void OnServerTypeChanged(McpServerType value)
    {
        OnPropertyChanged(nameof(IsStdioType));
        OnPropertyChanged(nameof(IsRemoteType));
    }

    public void LoadFromDisk()
    {
        Servers.Clear();
        foreach (var cfg in _mcpConfigService.LoadServers())
        {
            Servers.Add(McpServerRowViewModel.FromConfig(cfg));
        }

        var settings = _getSettings();
        AvailableTools = settings.AvailableTools;
        ExcludedTools = settings.ExcludedTools;
        EnableSandbox = settings.EnableSandbox;
        OnPropertyChanged(nameof(HasServers));
    }

    [RelayCommand]
    private void AddOrUpdateServer()
    {
        var cleanName = (ServerName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(cleanName))
        {
            _showToast("Name Required", "Enter a unique MCP server name.", ToastKind.Warning);
            return;
        }

        if (ServerType == McpServerType.LocalStdio && string.IsNullOrWhiteSpace(Command))
        {
            _showToast("Command Required", "Enter the executable command for stdio MCP server (e.g. npx, node, uvx).", ToastKind.Warning);
            return;
        }

        if (ServerType != McpServerType.LocalStdio && string.IsNullOrWhiteSpace(Url))
        {
            _showToast("URL Required", "Enter the endpoint URL for HTTP/SSE MCP server.", ToastKind.Warning);
            return;
        }

        var existing = Servers.FirstOrDefault(s => string.Equals(s.Name, cleanName, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            existing.Type = ServerType;
            existing.Command = (Command ?? string.Empty).Trim();
            existing.ArgsText = (ArgsText ?? string.Empty).Trim();
            existing.Url = (Url ?? string.Empty).Trim();
            existing.ToolsText = string.IsNullOrWhiteSpace(ToolsText) ? "*" : ToolsText.Trim();
            existing.Enabled = true;
        }
        else
        {
            Servers.Add(new McpServerRowViewModel
            {
                Name = cleanName,
                Type = ServerType,
                Command = (Command ?? string.Empty).Trim(),
                ArgsText = (ArgsText ?? string.Empty).Trim(),
                Url = (Url ?? string.Empty).Trim(),
                ToolsText = string.IsNullOrWhiteSpace(ToolsText) ? "*" : ToolsText.Trim(),
                Enabled = true
            });
        }

        PersistServers();
        ClearForm();
        _showToast("MCP Saved", $"Saved MCP server '{cleanName}'. Restart ACP engine to apply.", ToastKind.Success);
    }

    [RelayCommand]
    private void EditServer(McpServerRowViewModel? row)
    {
        if (row is null)
        {
            return;
        }

        ServerName = row.Name;
        ServerType = row.Type;
        Command = row.Command;
        ArgsText = row.ArgsText;
        Url = row.Url;
        ToolsText = row.ToolsText;
    }

    [RelayCommand]
    private void PersistServerToggle()
    {
        PersistServers();
    }

    [RelayCommand]
    private void RemoveServer(McpServerRowViewModel? row)
    {
        if (row is null)
        {
            return;
        }

        Servers.Remove(row);
        PersistServers();
        _showToast("MCP Removed", $"Removed '{row.Name}'.", ToastKind.Info);
    }

    [RelayCommand]
    private void SaveToolFilters()
    {
        var settings = _getSettings();
        settings.AvailableTools = (AvailableTools ?? string.Empty).Trim();
        settings.ExcludedTools = (ExcludedTools ?? string.Empty).Trim();
        settings.EnableSandbox = EnableSandbox;
        _saveSettings(settings);
        _showToast("Tool Policy Saved", "Server tool filters & sandbox setting saved. Restart ACP engine to apply.", ToastKind.Success);
    }

    [RelayCommand]
    private void ClearForm()
    {
        ServerName = string.Empty;
        ServerType = McpServerType.LocalStdio;
        Command = string.Empty;
        ArgsText = string.Empty;
        Url = string.Empty;
        ToolsText = "*";
    }

    private void PersistServers()
    {
        _mcpConfigService.SaveServers(Servers.Select(static s => s.ToConfig()));
        OnPropertyChanged(nameof(HasServers));
    }
}
