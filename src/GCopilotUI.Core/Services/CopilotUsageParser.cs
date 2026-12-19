using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using GCopilotUI.Core.Models;

namespace GCopilotUI.Core.Services;

// Parser toleran untuk output slash command `/usage` dari GitHub Copilot CLI ACP
public static partial class CopilotUsageParser
{
    public static CopilotUsageInfo Parse(string? rawText, AuthMode authMode)
    {
        var text = (rawText ?? string.Empty).Trim();
        var info = new CopilotUsageInfo
        {
            LastUpdated = DateTimeOffset.Now,
            IsByok = authMode == AuthMode.ByokProvider,
            RawSummary = text,
            SourceLabel = authMode == AuthMode.ByokProvider ? "BYOK" : "Copilot CLI (/usage)"
        };

        if (authMode == AuthMode.ByokProvider)
        {
            info.PlanLabel = "BYOK Provider";
            info.CreditsPercentUsed = null;
            info.CreditsSummary = "External BYOK endpoint active (GitHub Copilot quota not applicable).";
            info.SessionTokensSummary = ExtractTokensSummary(text);
            return info;
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            info.PlanLabel = "GitHub Copilot";
            info.CreditsSummary = "No usage data returned yet.";
            return info;
        }

        // Deteksi nama paket/plan bila disebutkan
        var planMatch = PlanRegex().Match(text);
        if (planMatch.Success)
        {
            info.PlanLabel = $"Copilot {CultureInfo.InvariantCulture.TextInfo.ToTitleCase(planMatch.Groups[1].Value.Trim().ToLowerInvariant())}";
        }

        // Deteksi tanggal reset (mis. "Resets Jan 1 at 8:00 AM" atau "Resets on 2026-01-01")
        var resetMatch = ResetRegex().Match(text);
        if (resetMatch.Success)
        {
            info.ResetLabel = resetMatch.Value.Trim();
        }

        // Prioritas 1: Persentase eksplisit (mis. "14% used" atau "14.5% of quota")
        var pctMatch = PercentUsedRegex().Match(text);
        if (pctMatch.Success &&
            double.TryParse(pctMatch.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var pct))
        {
            info.CreditsPercentUsed = Math.Clamp(pct, 0, 100);
            info.CreditsSummary = $"{info.CreditsPercentUsed.Value:0.#}% used";
        }
        else
        {
            // Prioritas 2: Rasio used/total (mis. "12 / 50 premium requests" atau "12 of 50")
            var ratioMatch = RatioRegex().Match(text);
            if (ratioMatch.Success &&
                double.TryParse(ratioMatch.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var used) &&
                double.TryParse(ratioMatch.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var total) &&
                total > 0)
            {
                info.CreditsPercentUsed = Math.Clamp((used / total) * 100.0, 0, 100);
                info.CreditsSummary = $"{used:0.#} / {total:0.#} premium requests ({info.CreditsPercentUsed.Value:0.#}%)";
            }
            else
            {
                // Fallback: hitung jumlah premium requests sesi saja
                var premMatch = PremiumCountRegex().Match(text);
                if (premMatch.Success)
                {
                    info.CreditsSummary = $"{premMatch.Groups[1].Value} premium request(s) used this session";
                }
                else
                {
                    var firstLine = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? text;
                    info.CreditsSummary = firstLine.Length > 96 ? firstLine[..96] + "..." : firstLine;
                }
            }
        }

        info.SessionTokensSummary = ExtractTokensSummary(text);
        return info;
    }

    private static string ExtractTokensSummary(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var tokenLines = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Where(static l => l.Contains("token", StringComparison.OrdinalIgnoreCase) ||
                               l.Contains("premium", StringComparison.OrdinalIgnoreCase) ||
                               l.Contains("session", StringComparison.OrdinalIgnoreCase))
            .Take(3)
            .Select(static l => l.Trim());

        return string.Join(" · ", tokenLines);
    }

    public static CopilotUsageInfo? ParseInternalUserJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var info = new CopilotUsageInfo
            {
                LastUpdated = DateTimeOffset.Now,
                IsByok = false,
                // Label sumber final (beserta akun) ditetapkan CopilotQuotaService sesuai token yang dipakai
                SourceLabel = "Live GitHub API",
                RawSummary = json
            };

            var hasRawPlan = TryGetString(root, "copilot_plan", out var rawPlan);
            var hasAccessSku = TryGetString(root, "access_type_sku", out var accessSku);
            var hasPlan = hasRawPlan || hasAccessSku;
            if (hasPlan)
            {
                info.PlanLabel = FormatPlanName(rawPlan, accessSku);
            }

            if (TryGetString(root, "quota_reset_date_utc", out var resetUtc) &&
                DateTimeOffset.TryParse(resetUtc, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dto))
            {
                info.ResetLabel = $"Resets {dto.ToLocalTime().ToString("MMM d 'at' h:mm tt", CultureInfo.InvariantCulture)}";
            }
            else if (TryGetString(root, "quota_reset_date", out var resetRaw))
            {
                info.ResetLabel = $"Resets {resetRaw}";
            }

            if (root.TryGetProperty("quota_snapshots", out var snapshots) && snapshots.ValueKind == JsonValueKind.Object)
            {
                JsonElement creditsSnap = default;
                var hasCreditsSnap =
                    (TryGetObject(snapshots, "premium_interactions", out creditsSnap) && IsActiveQuotaSnapshot(creditsSnap)) ||
                    (TryGetObject(snapshots, "chat", out creditsSnap) && IsActiveQuotaSnapshot(creditsSnap));

                if (hasCreditsSnap &&
                    TryParseSnapshotUsage(creditsSnap, out var isUnlimited, out var usedPct, out var entitlement, out var remaining, out var creditsUsed))
                {
                    if (isUnlimited)
                    {
                        info.IsUnlimitedCredits = true;
                        info.CreditsPercentUsed = 0;
                        info.CreditsSummary = "Unlimited";
                    }
                    else if (usedPct.HasValue)
                    {
                        info.CreditsPercentUsed = usedPct.Value;
                        info.CreditsSummary = $"{usedPct.Value:0.#}% used";
                        if (entitlement is > 0 && remaining is >= 0)
                        {
                            // Turunkan jumlah terpakai dari entitlement - remaining (satu sumber kebenaran);
                            // credits_used API adalah bilangan bulat terpotong sehingga bisa tidak menjumlah
                            var usedCount = Math.Max(0, entitlement.Value - remaining.Value);
                            info.SessionTokensSummary =
                                $"{usedCount:0.#} / {entitlement.Value:0.#} credits used ({remaining.Value:0.#} remaining)";
                        }
                        else if (entitlement is > 0 && creditsUsed is >= 0)
                        {
                            var remainingCount = Math.Max(0, entitlement.Value - creditsUsed.Value);
                            info.SessionTokensSummary =
                                $"{creditsUsed.Value:0.#} / {entitlement.Value:0.#} credits used ({remainingCount:0.#} remaining)";
                        }
                    }
                }

                if (TryGetObject(snapshots, "completions", out var inlineSnap) &&
                    IsActiveQuotaSnapshot(inlineSnap) &&
                    TryParseSnapshotUsage(inlineSnap, out var inlineUnlimited, out var inlinePct, out _, out _, out _))
                {
                    if (inlineUnlimited)
                    {
                        info.InlinePercentUsed = 0;
                        info.InlineSummary = "Unlimited";
                    }
                    else if (inlinePct.HasValue)
                    {
                        info.InlinePercentUsed = inlinePct.Value;
                        info.InlineSummary = $"{inlinePct.Value:0.#}% used";
                    }
                }
            }
            else if (TryGetObject(root, "limited_user_quotas", out var remainingQuotas) &&
                     TryGetObject(root, "monthly_quotas", out var monthlyQuotas))
            {
                if (TryComputeLegacyUsed(remainingQuotas, monthlyQuotas, "chat", out var chatPct, out var chatTotal, out var chatRem))
                {
                    info.CreditsPercentUsed = chatPct;
                    info.CreditsSummary = $"{chatPct:0.#}% used";
                    info.SessionTokensSummary = $"{Math.Max(0, chatTotal - chatRem):0.#} / {chatTotal:0.#} chat requests used ({chatRem:0.#} remaining)";
                }

                if (TryComputeLegacyUsed(remainingQuotas, monthlyQuotas, "completions", out var compPct, out _, out _))
                {
                    info.InlinePercentUsed = compPct;
                    info.InlineSummary = $"{compPct:0.#}% used";
                }
            }

            if (!hasPlan && !info.CreditsPercentUsed.HasValue && !info.IsUnlimitedCredits && !info.InlinePercentUsed.HasValue)
            {
                return null;
            }

            return info;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string FormatPlanName(string? rawPlan, string? accessTypeSku = null)
    {
        if (!string.IsNullOrWhiteSpace(accessTypeSku))
        {
            if (accessTypeSku.Contains("free", StringComparison.OrdinalIgnoreCase))
            {
                return "Copilot Free";
            }

            if (accessTypeSku.Contains("pro_plus", StringComparison.OrdinalIgnoreCase))
            {
                return "Copilot Pro+";
            }
        }

        if (string.IsNullOrWhiteSpace(rawPlan))
        {
            return "GitHub Copilot";
        }

        return rawPlan.Trim().ToLowerInvariant() switch
        {
            "free" => "Copilot Free",
            "individual" or "pro" => "Copilot Pro",
            "pro_plus" or "pro+" => "Copilot Pro+",
            "business" => "Copilot Business",
            "enterprise" => "Copilot Enterprise",
            var other => $"Copilot {CultureInfo.InvariantCulture.TextInfo.ToTitleCase(other.Replace('_', ' '))}"
        };
    }

    private static bool IsActiveQuotaSnapshot(JsonElement snapshot)
    {
        if (snapshot.TryGetProperty("unlimited", out var unlimProp) &&
            unlimProp.ValueKind == JsonValueKind.True)
        {
            return true;
        }

        if (snapshot.TryGetProperty("has_quota", out var hasQuotaProp) &&
            hasQuotaProp.ValueKind == JsonValueKind.False)
        {
            return false;
        }

        if (TryGetDouble(snapshot, "entitlement", out var entitlement) && entitlement <= 0)
        {
            return false;
        }

        return true;
    }

    private static bool TryParseSnapshotUsage(
        JsonElement snapshot,
        out bool isUnlimited,
        out double? usedPercent,
        out double? entitlement,
        out double? remaining,
        out double? creditsUsed)
    {
        isUnlimited = snapshot.TryGetProperty("unlimited", out var unlimProp) &&
                      unlimProp.ValueKind == JsonValueKind.True;
        entitlement = TryGetDouble(snapshot, "entitlement", out var ent) ? ent : null;
        remaining = TryGetDouble(snapshot, "remaining", out var rem) ? rem : null;
        creditsUsed = TryGetDouble(snapshot, "credits_used", out var cu) ? cu : null;

        if (isUnlimited)
        {
            usedPercent = 0;
            return true;
        }

        // Utamakan entitlement + remaining agar persen konsisten dengan ringkasan jumlah
        // (percent_remaining dan credits_used dari API bisa berbeda pembulatan, mis. 197 + 2 != 200).
        // Bulatkan ke 4 desimal agar sisa floating point (mis. 14.000000000000002) tidak bocor ke tampilan/test.
        if (entitlement is > 0 && remaining is >= 0)
        {
            usedPercent = Math.Round(Math.Clamp(((entitlement.Value - remaining.Value) / entitlement.Value) * 100.0, 0, 100), 4);
            return true;
        }

        if (TryGetDouble(snapshot, "percent_remaining", out var pctRemaining))
        {
            usedPercent = Math.Round(Math.Clamp(100.0 - pctRemaining, 0, 100), 4);
            return true;
        }

        usedPercent = null;
        return false;
    }

    private static bool TryComputeLegacyUsed(
        JsonElement remainingObj,
        JsonElement monthlyObj,
        string key,
        out double usedPercent,
        out double total,
        out double remaining)
    {
        usedPercent = 0;
        total = 0;
        remaining = 0;

        if (!TryGetDouble(remainingObj, key, out remaining) ||
            !TryGetDouble(monthlyObj, key, out total) ||
            total <= 0)
        {
            return false;
        }

        usedPercent = Math.Clamp(((total - remaining) / total) * 100.0, 0, 100);
        return true;
    }

    private static bool TryGetObject(JsonElement obj, string name, out JsonElement child)
    {
        if (obj.TryGetProperty(name, out child) && child.ValueKind == JsonValueKind.Object)
        {
            return true;
        }

        child = default;
        return false;
    }

    private static bool TryGetString(JsonElement obj, string name, out string value)
    {
        if (obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String)
        {
            var str = prop.GetString();
            if (!string.IsNullOrWhiteSpace(str))
            {
                value = str.Trim();
                return true;
            }
        }

        value = string.Empty;
        return false;
    }

    private static bool TryGetDouble(JsonElement obj, string name, out double value)
    {
        if (obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Number && prop.TryGetDouble(out value))
        {
            return true;
        }

        value = 0;
        return false;
    }

    [GeneratedRegex(@"(?i)\bCopilot[ \t]+(Free|Pro[ \t]*\+?|Business|Enterprise|Individual)\b", RegexOptions.Compiled)]
    private static partial Regex PlanRegex();

    [GeneratedRegex(@"(?i)Resets?\s+(?:on\s+)?[A-Za-z0-9,: ]{3,36}", RegexOptions.Compiled)]
    private static partial Regex ResetRegex();

    [GeneratedRegex(@"(?i)(\d+(?:\.\d+)?)\s*%\s*(?:used|of|consumed|credits)?", RegexOptions.Compiled)]
    private static partial Regex PercentUsedRegex();

    [GeneratedRegex(@"(?i)(\d+(?:\.\d+)?)\s*(?:/|of)\s*(\d+(?:\.\d+)?)\s*(?:premium|credits|requests)?", RegexOptions.Compiled)]
    private static partial Regex RatioRegex();

    [GeneratedRegex(@"(?i)(\d+(?:\.\d+)?)\s+premium\s+requests?", RegexOptions.Compiled)]
    private static partial Regex PremiumCountRegex();
}
