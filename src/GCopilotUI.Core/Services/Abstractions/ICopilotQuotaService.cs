using GCopilotUI.Core.Models;

namespace GCopilotUI.Core.Services.Abstractions;

// Abstraksi pengambilan kuota GitHub Copilot realtime (misalnya melalui gh CLI OAuth token -> copilot_internal/user)
public interface ICopilotQuotaService
{
    Task<CopilotUsageInfo?> TryFetchRealtimeQuotaAsync(CancellationToken cancellationToken = default);
}
