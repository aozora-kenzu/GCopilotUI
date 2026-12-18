namespace GCopilotUI.Core.Models;

// Mode transport protokol Agent Client Protocol (ACP)
public enum AcpTransportMode
{
    Stdio = 0,
    Tcp = 1
}

// Kebijakan persetujuan eksekusi tool oleh agent Copilot CLI
public enum ToolApprovalPolicy
{
    AskEveryTime = 0,
    ReadOnlyAuto = 1,
    AutoApprove = 2
}

// Pengaturan utama aplikasi yang disimpan di data/settings.json
public sealed class AppSettings
{
    // Jalur biner kustom (kosong = deteksi otomatis portable data/bin/copilot.exe -> PATH)
    public string CustomCopilotPath { get; set; } = string.Empty;

    // Mode transport ACP (default stdio sesuai rekomendasi resmi)
    public AcpTransportMode TransportMode { get; set; } = AcpTransportMode.Stdio;

    // Port lokal ketika mode TCP dipilih
    public int TcpPort { get; set; } = 3099;

    // Model default yang dikirim ke --model saat startup ACP (kosong = default CLI)
    public string DefaultModel { get; set; } = string.Empty;

    // Tingkat reasoning effort (--effort): empty, low, medium, high, xhigh, max
    public string DefaultReasoningEffort { get; set; } = "medium";

    // Kebijakan persetujuan eksekusi tool default (aman: AskEveryTime)
    public ToolApprovalPolicy ApprovalPolicy { get; set; } = ToolApprovalPolicy.AskEveryTime;

    // Filter tool tingkat server ACP (dipisahkan koma, kosong = semua tool)
    public string AvailableTools { get; set; } = string.Empty;

    // Daftar tool yang dikecualikan tingkat server ACP (dipisahkan koma)
    public string ExcludedTools { get; set; } = string.Empty;

    // Gunakan mode sandbox Copilot CLI (--sandbox) jika diaktifkan
    public bool EnableSandbox { get; set; } = false;

    // Tampilkan modal setup terpandu otomatis saat startup jika CLI belum terpasang / belum login
    public bool ShowSetupModalOnStartup { get; set; } = true;

    // Jalankan ACP engine otomatis setelah startup preflight dinyatakan Ready
    public bool AutoStartEngineWhenReady { get; set; } = false;

    // Simpan state panel Live Logs bawah terbuka atau tertutup
    public bool ShowLiveLogsDrawer { get; set; } = false;

    // Mode autentikasi pilihan pengguna (OAuthDeviceFlow, FineGrainedPat, ByokProvider)
    public AuthMode PreferredAuthMode { get; set; } = AuthMode.OAuthDeviceFlow;

    // Konfigurasi non-rahasia untuk BYOK provider (API key disimpan terpisah di DpapiSecretStore)
    public ByokProviderSettings Byok { get; set; } = new();

    // Daftar workspace tersimpan milik pengguna
    public List<WorkspaceItem> Workspaces { get; set; } = [];

    // ID workspace terakhir yang aktif
    public string ActiveWorkspaceId { get; set; } = string.Empty;

    // Direktori tambahan yang diizinkan lewat --add-dir untuk Copilot CLI
    public List<string> AdditionalDirectories { get; set; } = [];

    // Notifikasi desktop & suara gaya Antigravity (default: hanya aktif saat jendela di background / minimized)
    public bool EnableDesktopNotifications { get; set; } = true;
    public bool EnableNotificationSound { get; set; } = true;
    public bool NotifyOnlyWhenUnfocused { get; set; } = true;

    // Otomatis memeriksa pembaruan aplikasi GCopilotUI saat startup
    public bool AutoCheckUpdatesOnStartup { get; set; } = true;

    // Paksa animasi & transisi UI tetap mulus meski Windows Animation effects dimatikan (default aktif, mutually exclusive dengan ReducedMotion)
    public bool ForceSmoothAnimations { get; set; } = true;

    // Nonaktifkan animasi UI secara eksplisit (mutually exclusive dengan ForceSmoothAnimations)
    public bool ReducedMotion { get; set; } = false;
}
