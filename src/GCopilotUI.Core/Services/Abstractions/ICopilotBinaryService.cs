using GCopilotUI.Core.Models;

namespace GCopilotUI.Core.Services.Abstractions;

// Abstraksi deteksi, verifikasi SHA-256, dan instalasi portable biner GitHub Copilot CLI
public interface ICopilotBinaryService
{
    Task<BinaryStatusInfo> DetectAsync(string? customPath = null, CancellationToken cancellationToken = default);
    Task<CopilotReleaseInfo?> GetLatestReleaseAsync(CancellationToken cancellationToken = default);
    Task<BinaryInstallResult> InstallOrUpdatePortableAsync(
        IProgress<BinaryDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default);
}
