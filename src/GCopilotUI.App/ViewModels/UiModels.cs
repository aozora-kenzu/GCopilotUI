using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GCopilotUI.Core.Models;
using GCopilotUI.Core.Models.Acp;
using GCopilotUI.Core.Services;

namespace GCopilotUI.App.ViewModels;

// Seksi di dalam SettingsModal (General, MCP & Tools, Runtime & Auth)
public enum SettingsSection
{
    General = 0,
    McpTools = 1,
    RuntimeAuth = 2
}

// Jenis lampiran pada composer chat (File teks, Gambar ACP, atau Folder --add-dir)
public enum AttachedItemKind
{
    File = 0,
    Image = 1,
    Folder = 2
}

// Item lampiran pada composer chat
public sealed class AttachedItemViewModel
{
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".webp", ".gif", ".bmp"
    };

    public string Path { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public AttachedItemKind Kind { get; init; } = AttachedItemKind.File;

    public string IconName => Kind switch
    {
        AttachedItemKind.Image => "sparkles",
        AttachedItemKind.Folder => "folder",
        _ => "file"
    };

    public string BadgeText => Kind switch
    {
        AttachedItemKind.Image => "IMG",
        AttachedItemKind.Folder => "DIR",
        _ => "FILE"
    };

    public static AttachedItemViewModel FromPath(string rawPath)
    {
        var full = System.IO.Path.GetFullPath(rawPath.Trim());
        if (Directory.Exists(full))
        {
            var dirName = System.IO.Path.GetFileName(full.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar));
            return new AttachedItemViewModel
            {
                Path = full,
                DisplayName = string.IsNullOrWhiteSpace(dirName) ? full : dirName,
                Kind = AttachedItemKind.Folder
            };
        }

        var ext = System.IO.Path.GetExtension(full);
        var kind = ImageExtensions.Contains(ext) ? AttachedItemKind.Image : AttachedItemKind.File;
        return new AttachedItemViewModel
        {
            Path = full,
            DisplayName = System.IO.Path.GetFileName(full),
            Kind = kind
        };
    }
}

// Grup tree project pada sidebar kiri bergaya Antigravity
public sealed partial class ProjectTreeGroupViewModel : ObservableObject
{
    public string WorkspaceId { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string FolderPath { get; init; } = string.Empty;

    [ObservableProperty] private bool _isActive;
    [ObservableProperty] private bool _isExpanded = true;

    public ObservableCollection<ChatSessionSummary> Sessions { get; } = [];
    public bool HasSessions => Sessions.Count > 0;
}

// Opsi Local Permissions pada popover composer (Request Review / Auto / Turbo)
public sealed partial class LocalPermissionOptionViewModel : ObservableObject
{
    public ToolApprovalPolicy Policy { get; init; }
    public string PolicyName => Policy.ToString();
    public string Title { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string IconName { get; init; } = "shield";

    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private bool _isFromSettings;
}

// Tingkat notifikasi toast in-app
public enum ToastKind
{
    Info = 0,
    Success = 1,
    Warning = 2,
    Error = 3
}

// Item toast notifikasi in-app (pengganti OS MessageBox)
public sealed partial class ToastNotificationItem : ObservableObject
{
    public string Id { get; } = Guid.NewGuid().ToString("N");
    public string Title { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
    public ToastKind Kind { get; init; } = ToastKind.Info;

    public string AccentHex => Kind switch
    {
        ToastKind.Success => "#3fb950",
        ToastKind.Warning => "#d29922",
        ToastKind.Error => "#f85149",
        _ => "#58a6ff"
    };

    public string IconName => Kind switch
    {
        ToastKind.Success => "check-circle",
        ToastKind.Warning => "alert",
        ToastKind.Error => "x",
        _ => "info"
    };
}

// Wrapper observable untuk satu kartu aktivitas tool di dalam pesan asisten
public sealed partial class ChatToolEventViewModel : ObservableObject
{
    [ObservableProperty] private string _toolCallId = string.Empty;
    [ObservableProperty] private string _title = string.Empty;
    [ObservableProperty] private string _kind = string.Empty;
    [ObservableProperty] private string _status = "pending";
    [ObservableProperty] private string _inputSummary = string.Empty;
    [ObservableProperty] private string _outputSummary = string.Empty;
    [ObservableProperty] private bool _isExpanded;

    public bool HasInputSummary => !string.IsNullOrWhiteSpace(InputSummary);
    public bool HasOutputSummary => !string.IsNullOrWhiteSpace(OutputSummary);
    public bool HasDetails => HasInputSummary || HasOutputSummary;

    partial void OnInputSummaryChanged(string value)
    {
        OnPropertyChanged(nameof(HasInputSummary));
        OnPropertyChanged(nameof(HasDetails));
    }

    partial void OnOutputSummaryChanged(string value)
    {
        OnPropertyChanged(nameof(HasOutputSummary));
        OnPropertyChanged(nameof(HasDetails));
    }

    [RelayCommand]
    private void ToggleExpanded() => IsExpanded = !IsExpanded;

    public ChatToolEvent ToModel() => new()
    {
        ToolCallId = ToolCallId,
        Title = Title,
        Kind = Kind,
        Status = Status,
        InputSummary = InputSummary,
        OutputSummary = OutputSummary
    };

    public static ChatToolEventViewModel FromModel(ChatToolEvent model) => new()
    {
        ToolCallId = model.ToolCallId,
        Title = model.Title,
        Kind = model.Kind,
        Status = model.Status,
        InputSummary = ToolDetailsFormatter.FormatRawFallback(model.InputSummary, isOutput: false, 1600),
        OutputSummary = ToolDetailsFormatter.FormatRawFallback(model.OutputSummary, isOutput: true, 2800)
    };
}

// Item segmen kronologis (narasi teks atau kartu tool) pada tampilan pesan COPILOT
public sealed partial class ChatTimelineBlockViewModel : ObservableObject
{
    public ChatTimelineBlockKind Kind { get; init; }
    public bool IsText => Kind == ChatTimelineBlockKind.Text;
    public bool IsToolCall => Kind == ChatTimelineBlockKind.ToolCall;

    [ObservableProperty] private string _text = string.Empty;
    [ObservableProperty] private bool _isStreaming;

    public ChatToolEventViewModel? ToolEvent { get; init; }
}

// Wrapper observable untuk satu gelembung pesan di ChatView (mendukung streaming real-time)
public sealed partial class ChatMessageViewModel : ObservableObject
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public ChatRole Role { get; init; } = ChatRole.User;
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.UtcNow;

    [ObservableProperty] private string _content = string.Empty;
    [ObservableProperty] private string _thinking = string.Empty;
    [ObservableProperty] private bool _isThinkingExpanded;
    [ObservableProperty] private bool _isStreaming;
    [ObservableProperty] private bool _isError;

    public ObservableCollection<string> AttachedFiles { get; } = [];
    public ObservableCollection<ChatToolEventViewModel> ToolEvents { get; } = [];
    public ObservableCollection<ChatTimelineBlockViewModel> TimelineBlocks { get; } = [];

    public string FormattedTime => Timestamp.ToLocalTime().ToString("HH:mm:ss");
    public bool IsUser => Role == ChatRole.User;
    public bool IsAssistant => Role == ChatRole.Assistant;
    public bool HasThinking => !string.IsNullOrWhiteSpace(Thinking);
    public bool HasAttachedFiles => AttachedFiles.Count > 0;
    public bool HasToolEvents => ToolEvents.Count > 0;
    public bool HasTimelineBlocks => TimelineBlocks.Count > 0;

    partial void OnThinkingChanged(string value) => OnPropertyChanged(nameof(HasThinking));

    partial void OnIsStreamingChanged(bool value)
    {
        if (!value)
        {
            foreach (var block in TimelineBlocks)
            {
                block.IsStreaming = false;
            }
        }
    }

    [RelayCommand]
    private void ToggleThinking() => IsThinkingExpanded = !IsThinkingExpanded;

    public void AddToolEvent(ChatToolEventViewModel toolEvent)
    {
        ToolEvents.Add(toolEvent);
        OnPropertyChanged(nameof(HasToolEvents));
    }

    public void AppendAssistantText(string? delta)
    {
        if (string.IsNullOrEmpty(delta))
        {
            return;
        }

        if (TimelineBlocks.Count > 0 &&
            TimelineBlocks[^1].IsToolCall &&
            Content.Length > 0 &&
            !Content.EndsWith("\n\n", StringComparison.Ordinal))
        {
            Content += "\n\n" + delta;
        }
        else
        {
            Content += delta;
        }

        if (TimelineBlocks.Count > 0 && TimelineBlocks[^1].IsText)
        {
            TimelineBlocks[^1].Text += delta;
        }
        else
        {
            var normalizedStart = delta.TrimStart('\r', '\n');
            if (!string.IsNullOrEmpty(normalizedStart))
            {
                TimelineBlocks.Add(new ChatTimelineBlockViewModel
                {
                    Kind = ChatTimelineBlockKind.Text,
                    Text = normalizedStart,
                    IsStreaming = IsStreaming
                });
                OnPropertyChanged(nameof(HasTimelineBlocks));
            }
        }
    }

    public void UpsertToolEvent(AcpToolCallInfo info)
    {
        var existing = !string.IsNullOrWhiteSpace(info.ToolCallId)
            ? ToolEvents.FirstOrDefault(t => string.Equals(t.ToolCallId, info.ToolCallId, StringComparison.Ordinal))
            : null;

        if (existing is null)
        {
            foreach (var block in TimelineBlocks)
            {
                if (block.IsText && block.IsStreaming)
                {
                    block.IsStreaming = false;
                }
            }

            var created = new ChatToolEventViewModel
            {
                ToolCallId = info.ToolCallId,
                Title = string.IsNullOrWhiteSpace(info.Title) ? "Tool Call" : info.Title,
                Kind = info.Kind,
                Status = info.Status,
                InputSummary = info.InputSummary,
                OutputSummary = info.OutputSummary
            };
            AddToolEvent(created);
            TimelineBlocks.Add(new ChatTimelineBlockViewModel
            {
                Kind = ChatTimelineBlockKind.ToolCall,
                ToolEvent = created
            });
            OnPropertyChanged(nameof(HasTimelineBlocks));
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(info.Title)) existing.Title = info.Title;
            if (!string.IsNullOrWhiteSpace(info.Kind)) existing.Kind = info.Kind;
            if (!string.IsNullOrWhiteSpace(info.Status)) existing.Status = info.Status;
            if (!string.IsNullOrWhiteSpace(info.InputSummary)) existing.InputSummary = info.InputSummary;
            if (!string.IsNullOrWhiteSpace(info.OutputSummary)) existing.OutputSummary = info.OutputSummary;
        }
    }

    public ChatMessageItem ToModel() => new()
    {
        Id = Id,
        Role = Role,
        Content = Content,
        Thinking = Thinking,
        Timestamp = Timestamp,
        AttachedFiles = AttachedFiles.ToList(),
        ToolEvents = ToolEvents.Select(static t => t.ToModel()).ToList(),
        TimelineBlocks = TimelineBlocks.Select(static b => new ChatTimelineBlock
        {
            Kind = b.Kind,
            Text = b.Text,
            ToolEvent = b.ToolEvent?.ToModel()
        }).ToList(),
        IsError = IsError
    };

    public static ChatMessageViewModel FromModel(ChatMessageItem model)
    {
        var vm = new ChatMessageViewModel
        {
            Id = model.Id,
            Role = model.Role,
            Content = model.Content,
            Thinking = model.Thinking,
            Timestamp = model.Timestamp,
            IsError = model.IsError
        };

        foreach (var file in model.AttachedFiles)
        {
            vm.AttachedFiles.Add(file);
        }

        if (model.TimelineBlocks.Count > 0)
        {
            foreach (var block in model.TimelineBlocks)
            {
                if (block.Kind == ChatTimelineBlockKind.ToolCall && block.ToolEvent is not null)
                {
                    var toolVm = ChatToolEventViewModel.FromModel(block.ToolEvent);
                    vm.ToolEvents.Add(toolVm);
                    vm.TimelineBlocks.Add(new ChatTimelineBlockViewModel
                    {
                        Kind = ChatTimelineBlockKind.ToolCall,
                        ToolEvent = toolVm
                    });
                }
                else if (!string.IsNullOrWhiteSpace(block.Text))
                {
                    vm.TimelineBlocks.Add(new ChatTimelineBlockViewModel
                    {
                        Kind = ChatTimelineBlockKind.Text,
                        Text = block.Text
                    });
                }
            }
        }
        else
        {
            foreach (var tool in model.ToolEvents)
            {
                var toolVm = ChatToolEventViewModel.FromModel(tool);
                vm.ToolEvents.Add(toolVm);
                vm.TimelineBlocks.Add(new ChatTimelineBlockViewModel
                {
                    Kind = ChatTimelineBlockKind.ToolCall,
                    ToolEvent = toolVm
                });
            }

            if (!string.IsNullOrWhiteSpace(model.Content))
            {
                vm.TimelineBlocks.Add(new ChatTimelineBlockViewModel
                {
                    Kind = ChatTimelineBlockKind.Text,
                    Text = model.Content
                });
            }
        }

        return vm;
    }
}

// Kartu persetujuan interaktif ketika agent Copilot meminta izin menjalankan tool
public sealed partial class PendingPermissionViewModel : ObservableObject
{
    private readonly TaskCompletionSource<AcpPermissionDecision> _tcs =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public PendingPermissionViewModel(AcpPermissionRequest request)
    {
        Request = request;
        Title = string.IsNullOrWhiteSpace(request.ToolCall.Title) ? "Tool Execution Request" : request.ToolCall.Title;
        Kind = string.IsNullOrWhiteSpace(request.ToolCall.Kind) ? "tool" : request.ToolCall.Kind;
        InputSummary = request.ToolCall.InputSummary;
        LocationsSummary = request.ToolCall.Locations.Count > 0
            ? string.Join(", ", request.ToolCall.Locations)
            : string.Empty;
    }

    public AcpPermissionRequest Request { get; }
    public string Title { get; }
    public string Kind { get; }
    public string InputSummary { get; }
    public string LocationsSummary { get; }
    public bool HasInputSummary => !string.IsNullOrWhiteSpace(InputSummary);
    public bool HasLocations => !string.IsNullOrWhiteSpace(LocationsSummary);

    public Task<AcpPermissionDecision> DecisionTask => _tcs.Task;

    [RelayCommand]
    private void AllowOnce() => _tcs.TrySetResult(AcpPermissionDecision.SelectOption(AcpPermissionDecisionKind.AllowOnce, null));

    [RelayCommand]
    private void AllowSession() => _tcs.TrySetResult(AcpPermissionDecision.SelectOption(AcpPermissionDecisionKind.AllowSession, null));

    [RelayCommand]
    private void Deny() => _tcs.TrySetResult(AcpPermissionDecision.SelectOption(AcpPermissionDecisionKind.Deny, null));

    [RelayCommand]
    private void Cancel() => _tcs.TrySetResult(AcpPermissionDecision.Cancelled());
}

// Item command palette '/' di kotak prompt
public sealed class SlashCommandItemViewModel
{
    public string SlashName { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string InputHint { get; init; } = string.Empty;
}

// Item baris MCP Server untuk tab MCP & Tools
public sealed partial class McpServerRowViewModel : ObservableObject
{
    [ObservableProperty] private string _name = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EndpointSummary), nameof(TypeBadge))]
    private McpServerType _type = McpServerType.LocalStdio;

    [ObservableProperty] private bool _enabled = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EndpointSummary))]
    private string _command = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EndpointSummary))]
    private string _argsText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EndpointSummary))]
    private string _url = string.Empty;

    [ObservableProperty] private string _toolsText = "*";

    // Pertahankan env & headers dari mcp-config.json saat edit/toggle melalui UI
    public Dictionary<string, string> Env { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> Headers { get; init; } = new(StringComparer.Ordinal);

    public string EndpointSummary => Type == McpServerType.LocalStdio
        ? $"{Command} {ArgsText}".Trim()
        : Url;

    public string TypeBadge => Type switch
    {
        McpServerType.Http => "HTTP",
        McpServerType.Sse => "SSE",
        _ => "STDIO"
    };

    public McpServerConfig ToConfig() => new()
    {
        Name = Name.Trim(),
        Type = Type,
        Enabled = Enabled,
        Command = Command.Trim(),
        Args = ParseCommandArguments(ArgsText),
        Url = Url.Trim(),
        Env = new Dictionary<string, string>(Env, StringComparer.Ordinal),
        Headers = new Dictionary<string, string>(Headers, StringComparer.Ordinal),
        Tools = ToolsText.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList()
    };

    public static McpServerRowViewModel FromConfig(McpServerConfig cfg) => new()
    {
        Name = cfg.Name,
        Type = cfg.Type,
        Enabled = cfg.Enabled,
        Command = cfg.Command,
        ArgsText = FormatCommandArguments(cfg.Args),
        Url = cfg.Url,
        Env = new Dictionary<string, string>(cfg.Env, StringComparer.Ordinal),
        Headers = new Dictionary<string, string>(cfg.Headers, StringComparer.Ordinal),
        ToolsText = cfg.Tools.Count > 0 ? string.Join(", ", cfg.Tools) : "*"
    };

    internal static List<string> ParseCommandArguments(string? rawArgs)
    {
        var args = new List<string>();
        if (string.IsNullOrWhiteSpace(rawArgs))
        {
            return args;
        }

        var current = new System.Text.StringBuilder();
        var inQuotes = false;
        char quoteChar = '"';

        foreach (var ch in rawArgs.Trim())
        {
            if (inQuotes)
            {
                if (ch == quoteChar)
                {
                    inQuotes = false;
                }
                else
                {
                    current.Append(ch);
                }
            }
            else if (ch is '"' or '\'')
            {
                inQuotes = true;
                quoteChar = ch;
            }
            else if (char.IsWhiteSpace(ch))
            {
                if (current.Length > 0)
                {
                    args.Add(current.ToString());
                    current.Clear();
                }
            }
            else
            {
                current.Append(ch);
            }
        }

        if (current.Length > 0)
        {
            args.Add(current.ToString());
        }

        return args;
    }

    internal static string FormatCommandArguments(IEnumerable<string> args) =>
        string.Join(' ', args.Select(static a => a.Contains(' ') && !(a.StartsWith('"') && a.EndsWith('"')) ? $"\"{a}\"" : a));
}
