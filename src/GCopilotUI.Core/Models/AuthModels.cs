namespace GCopilotUI.Core.Models;

// Metode autentikasi yang didukung GCopilotUI tanpa terminal
public enum AuthMode
{
    None = 0,
    OAuthDeviceFlow = 1,
    FineGrainedPat = 2,
    ByokProvider = 3
}

// Pengaturan non-rahasia untuk Bring-Your-Own-Key (BYOK) provider
public sealed class ByokProviderSettings
{
    public bool Enabled { get; set; }
    public string ProviderType { get; set; } = "openai";
    public string BaseUrl { get; set; } = string.Empty;
    public string ModelName { get; set; } = string.Empty;
    public string WireApi { get; set; } = "completions";
}

// Status autentikasi aktif hasil pemeriksaan non-interaktif
public sealed class AuthStatusInfo
{
    public bool IsAuthenticated { get; set; }
    public AuthMode ActiveMode { get; set; } = AuthMode.None;
    public string AccountLabel { get; set; } = string.Empty;
    public string Detail { get; set; } = string.Empty;
    public bool HasStoredPat { get; set; }
    public bool HasStoredByokKey { get; set; }
    public bool HasOAuthSession { get; set; }
}

// Informasi kode perangkat dari proses `copilot login --device-code`
public sealed class DeviceCodeInfo
{
    public string VerificationUri { get; set; } = string.Empty;
    public string UserCode { get; set; } = string.Empty;
    public string RawOutput { get; set; } = string.Empty;
}

// Hasil akhir alur login Device Code
public sealed class DeviceLoginResult
{
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
    public string? AccountLabel { get; set; }
}
