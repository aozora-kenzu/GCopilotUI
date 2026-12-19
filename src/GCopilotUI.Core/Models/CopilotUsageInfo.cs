namespace GCopilotUI.Core.Models;

// Ringkasan status kuota / pemakaian Credits & Inline Suggestions (Live GitHub API atau /usage CLI)
public sealed class CopilotUsageInfo
{
    public string PlanLabel { get; set; } = "GitHub Copilot";
    public double? CreditsPercentUsed { get; set; }
    public string CreditsSummary { get; set; } = "Run refresh to inspect usage";
    public string ResetLabel { get; set; } = string.Empty;
    public double? InlinePercentUsed { get; set; }
    public string InlineSummary { get; set; } = string.Empty;
    public string SessionTokensSummary { get; set; } = string.Empty;
    public string RawSummary { get; set; } = string.Empty;
    public string SourceLabel { get; set; } = string.Empty;
    public DateTimeOffset? LastUpdated { get; set; }
    public bool IsByok { get; set; }
    public bool IsUnlimitedCredits { get; set; }

    public bool HasQuotaBar => CreditsPercentUsed.HasValue && !IsByok;
    public double CreditsProgressValue => Math.Clamp(CreditsPercentUsed ?? 0.0, 0.0, 100.0);
    public string CreditsPercentText => CreditsPercentUsed.HasValue ? $"{CreditsPercentUsed.Value:0}%" : "-";
    public bool HasInlineQuota => InlinePercentUsed.HasValue && !IsByok;
    public double InlineProgressValue => Math.Clamp(InlinePercentUsed ?? 0.0, 0.0, 100.0);
    public string FooterText => string.IsNullOrWhiteSpace(SourceLabel)
        ? "Auto-refreshes via GitHub API for the active account, or Copilot CLI /usage."
        : $"Source: {SourceLabel}";
}
