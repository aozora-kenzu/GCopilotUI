using GCopilotUI.Core.Models;

namespace GCopilotUI.Core.Services.Abstractions;

// Abstraksi pemeriksaan status login, GitHub OAuth Device Flow, PAT, dan BYOK
public interface ICopilotAuthService
{
    Task<AuthStatusInfo> CheckAuthStatusAsync(
        BinaryStatusInfo binaryStatus,
        AppSettings settings,
        CancellationToken cancellationToken = default);

    Task<DeviceLoginResult> RunDeviceCodeLoginAsync(
        string copilotExecutablePath,
        Action<DeviceCodeInfo> onDeviceCodeReceived,
        CancellationToken cancellationToken = default);

    void SavePat(string token);
    void ClearPat();
    string? GetPat();

    // Login akun OAuth portable aktif dari data/copilot-home (null bila belum login)
    string? GetPortableOAuthAccount();

    // Token OAuth sesi portable dari file sesi CLI di data/copilot-home bila tersimpan sebagai file
    // (hosts.json/auth.json/oauth.json). Null bila CLI menyimpan token di keychain OS.
    // Nilai token tidak pernah ditulis ke log.
    string? TryReadPortableOAuthToken();

    void SaveByokApiKey(string apiKey);
    void ClearByokApiKey();
    string? GetByokApiKey();

    Task<bool> SignOutOAuthAsync(string? copilotExecutablePath, CancellationToken cancellationToken = default);

    Dictionary<string, string> BuildChildEnvironmentVariables(AppSettings settings);
}
