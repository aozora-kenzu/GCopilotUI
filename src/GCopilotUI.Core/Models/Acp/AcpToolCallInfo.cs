namespace GCopilotUI.Core.Models.Acp;

// Representasi informasi eksekusi tool dari event tool_call atau tool_call_update
public sealed class AcpToolCallInfo
{
    public string ToolCallId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public string Status { get; set; } = "pending";
    public string InputSummary { get; set; } = string.Empty;
    public string OutputSummary { get; set; } = string.Empty;
    public List<string> Locations { get; set; } = [];
}

// Satu item langkah pada rencana kerja agent (sessionUpdate: "plan")
public sealed class AcpPlanEntry
{
    public string Content { get; set; } = string.Empty;
    public string Priority { get; set; } = string.Empty;
    public string Status { get; set; } = "pending";
}
