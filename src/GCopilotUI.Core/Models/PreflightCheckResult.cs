namespace GCopilotUI.Core.Models;

// Status kesiapan lingkungan keseluruhan hasil pemeriksaan saat startup
public enum PreflightReadinessState
{
    Checking = 0,
    Ready = 1,
    AuthRequired = 2,
    CliMissing = 3,
    Error = 4
}

// Status item pemeriksaan individual pada Startup Preflight Check
public enum PreflightItemState
{
    Pending = 0,
    Ok = 1,
    Warning = 2,
    ActionRequired = 3,
    Error = 4
}

// Satu baris item pemeriksaan yang ditampilkan di SetupChecklistModal dan tab Runtime & Auth
public sealed class PreflightCheckItem
{
    public string Key { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    public PreflightItemState State { get; set; } = PreflightItemState.Pending;
    public string? RecommendedAction { get; set; }
}

// Ringkasan lengkap hasil pemeriksaan kesiapan saat aplikasi pertama kali dibuka
public sealed class PreflightCheckResult
{
    public PreflightReadinessState Readiness { get; set; } = PreflightReadinessState.Checking;
    public DateTimeOffset CheckedAt { get; set; } = DateTimeOffset.UtcNow;
    public BinaryStatusInfo BinaryStatus { get; set; } = new();
    public AuthStatusInfo AuthStatus { get; set; } = new();
    public List<PreflightCheckItem> Items { get; set; } = [];
    public string Headline { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;

    public bool RequiresUserAction =>
        Readiness is PreflightReadinessState.CliMissing or PreflightReadinessState.AuthRequired;
}
