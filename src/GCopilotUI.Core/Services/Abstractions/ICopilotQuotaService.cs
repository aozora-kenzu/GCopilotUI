using GCopilotUI.Core.Models;

namespace GCopilotUI.Core.Services.Abstractions;

// Abstraksi pengambilan kuota GitHub Copilot realtime dari copilot_internal/user.
// Token mengikuti mode autentikasi aktif (PAT DPAPI, sesi OAuth portable, atau token gh
// yang akunnya terbukti sama dengan akun aktif) agar kuota yang tampil milik akun yang benar.
public interface ICopilotQuotaService
{
    Task<CopilotUsageInfo?> TryFetchRealtimeQuotaAsync(AppSettings settings, CancellationToken cancellationToken = default);
}
