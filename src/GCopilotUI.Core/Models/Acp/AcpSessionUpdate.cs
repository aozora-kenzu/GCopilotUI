namespace GCopilotUI.Core.Models.Acp;

// Jenis notifikasi streaming dari server ACP pada method session/update
public enum AcpSessionUpdateKind
{
    Unknown = 0,
    AgentMessageChunk = 1,
    AgentThoughtChunk = 2,
    ToolCall = 3,
    ToolCallUpdate = 4,
    Plan = 5,
    AvailableCommandsUpdate = 6,
    ModeUpdate = 7
}

// Event hasil parsing notifikasi session/update dari ACP server
public sealed class AcpSessionUpdate
{
    public string SessionId { get; set; } = string.Empty;
    public AcpSessionUpdateKind Kind { get; set; } = AcpSessionUpdateKind.Unknown;
    public string RawUpdateType { get; set; } = string.Empty;
    public string TextDelta { get; set; } = string.Empty;
    public AcpToolCallInfo? ToolCall { get; set; }
    public List<AcpPlanEntry> PlanEntries { get; set; } = [];
    public List<AcpCommandInfo> AvailableCommands { get; set; } = [];
    public string? CurrentModeId { get; set; }
}
