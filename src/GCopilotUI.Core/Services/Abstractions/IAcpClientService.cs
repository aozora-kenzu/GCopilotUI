using GCopilotUI.Core.Models;
using GCopilotUI.Core.Models.Acp;

namespace GCopilotUI.Core.Services.Abstractions;

// Status koneksi engine ACP Copilot CLI
public enum AcpEngineState
{
    Stopped = 0,
    Starting = 1,
    Running = 2,
    Error = 3
}

// Informasi hasil handshake initialize dari server ACP
public sealed class AcpInitializeResult
{
    public int ProtocolVersion { get; set; } = 1;
    public string AgentName { get; set; } = "GitHub Copilot CLI";
    public string AgentVersion { get; set; } = string.Empty;
}

// Informasi hasil pembuatan sesi baru via session/new
public sealed class AcpNewSessionResult
{
    public string SessionId { get; set; } = string.Empty;
    public string CurrentModel { get; set; } = string.Empty;
    public List<string> AvailableModels { get; set; } = [];
}

// Hasil akhir penyelesaian satu giliran prompt ACP
public sealed class AcpPromptResult
{
    public string StopReason { get; set; } = "end_turn";
    public bool WasCancelled => string.Equals(StopReason, "cancelled", StringComparison.OrdinalIgnoreCase);
}

// Abstraksi client protokol Agent Client Protocol (ACP) untuk Copilot CLI
public interface IAcpClientService : IAsyncDisposable
{
    AcpEngineState State { get; }
    string? ActiveExecutablePath { get; }
    int? ActiveProcessId { get; }
    AcpInitializeResult? ServerInfo { get; }

    event Action<AcpEngineState, string?>? StateChanged;
    event Action<AcpSessionUpdate>? SessionUpdated;
    event Action<string>? RawErrorReceived;

    // Handler interaktif dari UI untuk menanggapi permintaan izin tool (session/request_permission)
    Func<AcpPermissionRequest, CancellationToken, Task<AcpPermissionDecision>>? PermissionHandler { get; set; }

    Task<AcpInitializeResult> StartAsync(
        string copilotExecutablePath,
        AppSettings settings,
        CancellationToken cancellationToken = default);

    Task StopAsync(CancellationToken cancellationToken = default);

    Task<AcpNewSessionResult> NewSessionAsync(
        string workingDirectory,
        IEnumerable<McpServerConfig> mcpServers,
        CancellationToken cancellationToken = default);

    Task<AcpPromptResult> SendPromptAsync(
        string sessionId,
        string promptText,
        IEnumerable<string>? attachedFiles = null,
        CancellationToken cancellationToken = default);

    Task CancelSessionAsync(string sessionId, CancellationToken cancellationToken = default);

    void UpdateApprovalPolicy(ToolApprovalPolicy policy);
    void ResetSessionApprovals();
    void KillProcessImmediate();
}
