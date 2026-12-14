namespace GCopilotUI.Core.Models;

// Sumber lokasi biner GitHub Copilot CLI yang terdeteksi
public enum BinarySourceKind
{
    None = 0,
    Portable = 1,
    CustomPath = 2,
    SystemPath = 3
}

// Status deteksi biner Copilot CLI dan PowerShell 7 di sistem lokal
public sealed class BinaryStatusInfo
{
    public bool IsInstalled { get; set; }
    public BinarySourceKind SourceKind { get; set; } = BinarySourceKind.None;
    public string ExecutablePath { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public string PortableBinaryPath { get; set; } = string.Empty;
    public bool HasPortableBinary { get; set; }
    public bool HasPowerShell7 { get; set; }
    public string PowerShellPath { get; set; } = string.Empty;
    public string PowerShellVersion { get; set; } = string.Empty;
    public string? DiagnosticMessage { get; set; }
}

// Informasi rilis terbaru GitHub Copilot CLI dari GitHub Releases
public sealed class CopilotReleaseInfo
{
    public string TagName { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public string AssetName { get; set; } = string.Empty;
    public string DownloadUrl { get; set; } = string.Empty;
    public string ChecksumsUrl { get; set; } = string.Empty;
    public DateTimeOffset? PublishedAt { get; set; }
}

// Laporan progres unduhan dan instalasi biner portable Copilot CLI
public sealed record BinaryDownloadProgress(
    string Stage,
    double Percentage,
    long BytesReceived,
    long? TotalBytes);

// Hasil operasi instalasi atau pembaruan biner portable
public sealed class BinaryInstallResult
{
    public bool Success { get; set; }
    public string InstalledPath { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public string Sha256Hash { get; set; } = string.Empty;
    public bool ChecksumVerified { get; set; }
    public string Message { get; set; } = string.Empty;
}
