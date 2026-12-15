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
    public string ActionVerb => ActivityTreeBuilder.ClassifyToolAction(Title, Kind).Verb;
    public string ActionTarget => ActivityTreeBuilder.ClassifyToolAction(Title, Kind).Target;
    public string ActionCategory => ActivityTreeBuilder.ClassifyToolAction(Title, Kind).Category;
    public bool IsRunning => string.Equals(Status, "in_progress", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(Status, "pending", StringComparison.OrdinalIgnoreCase);
    public string ExpandChevron => IsExpanded ? "▾" : "›";

    partial void OnTitleChanged(string value)
    {
        OnPropertyChanged(nameof(ActionVerb));
        OnPropertyChanged(nameof(ActionTarget));
        OnPropertyChanged(nameof(ActionCategory));
    }

    partial void OnKindChanged(string value)
    {
        OnPropertyChanged(nameof(ActionVerb));
        OnPropertyChanged(nameof(ActionTarget));
        OnPropertyChanged(nameof(ActionCategory));
    }

    partial void OnStatusChanged(string value) => OnPropertyChanged(nameof(IsRunning));
    partial void OnIsExpandedChanged(bool value) => OnPropertyChanged(nameof(ExpandChevron));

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

// Level 2 pada Antigravity Activity Tree: kelompok aksi tool berurutan ("Explored files, ran command ▸")
public sealed partial class ActivityGroupViewModel : ObservableObject
{
    [ObservableProperty] private string _summaryText = "Working...";
    [ObservableProperty] private bool _isExpanded;

    public ObservableCollection<ChatToolEventViewModel> Items { get; } = [];
    public bool HasItems => Items.Count > 0;
    public bool HasRunningItem => Items.Any(static i => i.IsRunning);
    public string StepCountText => Items.Count == 1 ? "1 step" : $"{Items.Count} steps";
    public string ChevronText => IsExpanded ? "▾" : "▸";

    partial void OnIsExpandedChanged(bool value) => OnPropertyChanged(nameof(ChevronText));

    [RelayCommand]
    private void ToggleExpanded() => IsExpanded = !IsExpanded;

    public void RefreshSummary()
    {
        SummaryText = ActivityTreeBuilder.BuildGroupSummary(Items.Select(static i => i.ActionCategory), Items.Count);
        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(HasRunningItem));
        OnPropertyChanged(nameof(StepCountText));
    }
}

// Segmen kronologis ter-render pada giliran COPILOT: narasi Markdown di luar tree <-> grup tool yang bisa di-collapse
public sealed partial class ChatDisplaySegmentViewModel : ObservableObject
{
    public bool IsText => ActivityGroup is null;
    public bool IsActivityGroup => ActivityGroup is not null;

    [ObservableProperty] private string _text = string.Empty;
    [ObservableProperty] private bool _isStreaming;

    public ActivityGroupViewModel? ActivityGroup { get; init; }
}

// Wrapper observable untuk satu gelembung pesan di ChatView (mendukung streaming real-time + Antigravity Activity Tree)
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
    [ObservableProperty] private double _workedDurationSeconds;
    [ObservableProperty] private string _liveActivityLabel = "Thinking...";

    public ObservableCollection<string> AttachedFiles { get; } = [];
    public ObservableCollection<ChatToolEventViewModel> ToolEvents { get; } = [];
    public ObservableCollection<ChatTimelineBlockViewModel> TimelineBlocks { get; } = [];
    public ObservableCollection<ActivityGroupViewModel> ActivityGroups { get; } = [];
    public ObservableCollection<ChatDisplaySegmentViewModel> DisplaySegments { get; } = [];

    public string FormattedTime => Timestamp.ToLocalTime().ToString("HH:mm:ss");
    public bool IsUser => Role == ChatRole.User;
    public bool IsAssistant => Role == ChatRole.Assistant;
    public bool HasThinking => !string.IsNullOrWhiteSpace(Thinking);
    public bool HasAttachedFiles => AttachedFiles.Count > 0;
    public bool HasToolEvents => ToolEvents.Count > 0;
    public bool HasTimelineBlocks => TimelineBlocks.Count > 0;
    public bool HasActivityTree => IsAssistant && (ToolEvents.Count > 0 || IsStreaming);
    public string ActivityHeaderText => IsStreaming
        ? $"Working ({ActivityTreeBuilder.FormatDuration(WorkedDurationSeconds)}) · {LiveActivityLabel}"
        : $"Worked for {ActivityTreeBuilder.FormatDuration(WorkedDurationSeconds)} · {ToolEvents.Count} {(ToolEvents.Count == 1 ? "step" : "steps")}";

    partial void OnThinkingChanged(string value) => OnPropertyChanged(nameof(HasThinking));
    partial void OnWorkedDurationSecondsChanged(double value) => OnPropertyChanged(nameof(ActivityHeaderText));
    partial void OnLiveActivityLabelChanged(string value) => OnPropertyChanged(nameof(ActivityHeaderText));

    partial void OnIsStreamingChanged(bool value)
    {
        OnPropertyChanged(nameof(HasActivityTree));
        OnPropertyChanged(nameof(ActivityHeaderText));
        if (!value)
        {
            foreach (var block in TimelineBlocks)
            {
                block.IsStreaming = false;
            }
            foreach (var seg in DisplaySegments)
            {
                seg.IsStreaming = false;
            }
        }
    }

    [RelayCommand]
    private void ToggleThinking() => IsThinkingExpanded = !IsThinkingExpanded;

    public void AddToolEvent(ChatToolEventViewModel toolEvent)
    {
        ToolEvents.Add(toolEvent);
        OnPropertyChanged(nameof(HasToolEvents));
        OnPropertyChanged(nameof(HasActivityTree));
        OnPropertyChanged(nameof(ActivityHeaderText));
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

        if (DisplaySegments.Count > 0 && DisplaySegments[^1].IsText)
        {
            DisplaySegments[^1].Text += delta;
        }
        else
        {
            var normalizedStart = delta.TrimStart('\r', '\n');
            if (!string.IsNullOrEmpty(normalizedStart))
            {
                DisplaySegments.Add(new ChatDisplaySegmentViewModel
                {
                    Text = normalizedStart,
                    IsStreaming = IsStreaming
                });
            }
        }

        if (IsStreaming)
        {
            LiveActivityLabel = "Writing response...";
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
            foreach (var seg in DisplaySegments)
            {
                if (seg.IsText && seg.IsStreaming)
                {
                    seg.IsStreaming = false;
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
            LiveActivityLabel = $"{created.ActionVerb} {created.ActionTarget}";
            OnPropertyChanged(nameof(HasTimelineBlocks));
            RebuildActivityTree();
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(info.Title)) existing.Title = info.Title;
            if (!string.IsNullOrWhiteSpace(info.Kind)) existing.Kind = info.Kind;
            if (!string.IsNullOrWhiteSpace(info.Status)) existing.Status = info.Status;
            if (!string.IsNullOrWhiteSpace(info.InputSummary)) existing.InputSummary = info.InputSummary;
            if (!string.IsNullOrWhiteSpace(info.OutputSummary)) existing.OutputSummary = info.OutputSummary;
            LiveActivityLabel = $"{existing.ActionVerb} {existing.ActionTarget}";
            foreach (var group in ActivityGroups)
            {
                group.RefreshSummary();
            }
        }
    }

    public void RebuildActivityTree()
    {
        var prevExpanded = DisplaySegments
            .Where(static s => s.IsActivityGroup)
            .Select(static s => s.ActivityGroup!.IsExpanded)
            .ToList();

        DisplaySegments.Clear();
        ActivityGroups.Clear();

        ActivityGroupViewModel? currentGroup = null;

        foreach (var block in TimelineBlocks)
        {
            if (block.IsText)
            {
                var txt = block.Text?.TrimStart('\r', '\n');
                if (string.IsNullOrWhiteSpace(txt))
                {
                    continue;
                }

                if (currentGroup is not null)
                {
                    currentGroup.RefreshSummary();
                    ActivityGroups.Add(currentGroup);
                    DisplaySegments.Add(new ChatDisplaySegmentViewModel { ActivityGroup = currentGroup });
                    currentGroup = null;
                }

                if (DisplaySegments.Count > 0 && DisplaySegments[^1].IsText)
                {
                    DisplaySegments[^1].Text += "\n\n" + txt;
                }
                else
                {
                    DisplaySegments.Add(new ChatDisplaySegmentViewModel
                    {
                        Text = txt,
                        IsStreaming = block.IsStreaming
                    });
                }
            }
            else if (block.IsToolCall && block.ToolEvent is not null)
            {
                if (currentGroup is null)
                {
                    var groupIdx = ActivityGroups.Count;
                    currentGroup = new ActivityGroupViewModel
                    {
                        IsExpanded = groupIdx < prevExpanded.Count && prevExpanded[groupIdx]
                    };
                }

                currentGroup.Items.Add(block.ToolEvent);
            }
        }

        if (currentGroup is not null)
        {
            currentGroup.RefreshSummary();
            ActivityGroups.Add(currentGroup);
            DisplaySegments.Add(new ChatDisplaySegmentViewModel { ActivityGroup = currentGroup });
        }

        OnPropertyChanged(nameof(HasActivityTree));
        OnPropertyChanged(nameof(ActivityHeaderText));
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
        WorkedDurationSeconds = WorkedDurationSeconds,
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
            WorkedDurationSeconds = model.WorkedDurationSeconds,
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

        vm.RebuildActivityTree();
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
