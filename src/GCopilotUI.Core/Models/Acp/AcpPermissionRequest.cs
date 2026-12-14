using System.Text.Json;

namespace GCopilotUI.Core.Models.Acp;

// Satu opsi persetujuan yang ditawarkan server ACP pada session/request_permission
public sealed class AcpPermissionOption
{
    public string OptionId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty; // allow_once, allow_always, reject_once, reject_always
}

// Jenis keputusan akhir pengguna terhadap permintaan izin tool
public enum AcpPermissionDecisionKind
{
    AllowOnce = 0,
    AllowSession = 1,
    Deny = 2,
    Cancel = 3
}

// Permintaan izin eksekusi tool yang dikirim dari Copilot CLI ke UI
public sealed class AcpPermissionRequest
{
    public string RequestIdKey { get; set; } = string.Empty;
    public JsonElement? RawRequestId { get; set; }
    public string SessionId { get; set; } = string.Empty;
    public AcpToolCallInfo ToolCall { get; set; } = new();
    public List<AcpPermissionOption> Options { get; set; } = [];
    public DateTimeOffset RequestedAt { get; set; } = DateTimeOffset.UtcNow;

    // Apakah tool ini tergolong operasi baca saja (aman untuk policy ReadOnlyAuto)
    public bool IsReadOnlyOperation
    {
        get
        {
            var kind = (ToolCall.Kind ?? string.Empty).Trim().ToLowerInvariant();
            if (kind is "read" or "search" or "think")
            {
                return true;
            }

            if (kind is "execute" or "shell" or "bash" or "powershell" or "edit" or "write" or "delete" or "fetch" or "network")
            {
                return false;
            }

            if (!string.IsNullOrEmpty(kind))
            {
                return false;
            }

            var title = (ToolCall.Title ?? string.Empty).Trim().ToLowerInvariant();
            return title.StartsWith("read ", StringComparison.Ordinal) ||
                   title.StartsWith("view ", StringComparison.Ordinal) ||
                   title.StartsWith("list ", StringComparison.Ordinal) ||
                   title.StartsWith("search ", StringComparison.Ordinal) ||
                   title.StartsWith("glob", StringComparison.Ordinal) ||
                   title.StartsWith("grep", StringComparison.Ordinal);
        }
    }
}

// Jawaban keputusan pengguna atau policy otomatis untuk session/request_permission
public sealed class AcpPermissionDecision
{
    public AcpPermissionDecisionKind Kind { get; init; }
    public string? SelectedOptionId { get; init; }

    public static AcpPermissionDecision Cancelled() => new() { Kind = AcpPermissionDecisionKind.Cancel };

    public static AcpPermissionDecision SelectOption(AcpPermissionDecisionKind kind, string? optionId) =>
        new() { Kind = kind, SelectedOptionId = optionId };
}
