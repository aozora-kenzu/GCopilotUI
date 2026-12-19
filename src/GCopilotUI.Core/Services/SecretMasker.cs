using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace GCopilotUI.Core.Services;

// Melakukan redaksi otomatis terhadap token, PAT, API key, dan kredensial pada log UI maupun file log
public static partial class SecretMasker
{
    private const string RedactedPlaceholder = "[REDACTED]";
    private static readonly ConcurrentDictionary<string, byte> RuntimeSecrets = new(StringComparer.Ordinal);

    // Daftarkan nilai secret runtime agar selalu ter-redaksi meski tidak memakai prefix standar
    public static void RegisterSecret(string? secretValue)
    {
        if (string.IsNullOrWhiteSpace(secretValue))
        {
            return;
        }

        var trimmed = secretValue.Trim();
        if (trimmed.Length < 6)
        {
            return;
        }

        RuntimeSecrets.TryAdd(trimmed, 0);
    }

    public static void UnregisterSecret(string? secretValue)
    {
        if (string.IsNullOrWhiteSpace(secretValue))
        {
            return;
        }

        RuntimeSecrets.TryRemove(secretValue.Trim(), out _);
    }

    public static void ClearRuntimeSecrets()
    {
        RuntimeSecrets.Clear();
    }

    public static string Mask(string? input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return string.Empty;
        }

        var output = input;

        // Redaksi nilai secret runtime yang sudah terdaftar (terpanjang dulu agar tidak parsial)
        if (!RuntimeSecrets.IsEmpty)
        {
            foreach (var secret in RuntimeSecrets.Keys.OrderByDescending(static k => k.Length))
            {
                if (output.Contains(secret, StringComparison.Ordinal))
                {
                    output = output.Replace(secret, RedactedPlaceholder, StringComparison.Ordinal);
                }
            }
        }

        output = GitHubTokenRegex().Replace(output, RedactedPlaceholder);
        output = ApiKeyPrefixRegex().Replace(output, RedactedPlaceholder);
        output = BearerTokenRegex().Replace(output, "$1" + RedactedPlaceholder);
        output = EnvSecretAssignmentRegex().Replace(output, "$1" + RedactedPlaceholder);
        output = JsonSecretFieldRegex().Replace(output, "$1" + RedactedPlaceholder + "$3");

        return output;
    }

    // Token GitHub klasik, OAuth, Fine-Grained PAT
    [GeneratedRegex(@"\b(?:github_pat_[A-Za-z0-9_]{16,}|gh[pousr]_[A-Za-z0-9_]{12,})\b", RegexOptions.Compiled)]
    private static partial Regex GitHubTokenRegex();

    // Kunci API umum (OpenAI sk-, Anthropic sk-ant-, Azure/BYOK)
    [GeneratedRegex(@"\bsk-(?:ant-|proj-)?[A-Za-z0-9_\-]{16,}\b", RegexOptions.Compiled)]
    private static partial Regex ApiKeyPrefixRegex();

    // Header Authorization Bearer / Basic; token minimal 20 karakter agar kata biasa ("basic usage") tidak ikut ter-redaksi
    [GeneratedRegex(@"(?i)\b(Bearer\s+|Basic\s+)([A-Za-z0-9\-._~+/]{20,}=*)", RegexOptions.Compiled)]
    private static partial Regex BearerTokenRegex();

    // Penetapan env variable sensitif seperti GH_TOKEN=..., GH_TOKEN="...", COPILOT_PROVIDER_API_KEY='...'
    [GeneratedRegex(@"(?i)(\b(?:GH_TOKEN|GITHUB_TOKEN|COPILOT_GITHUB_TOKEN|COPILOT_PROVIDER_API_KEY|COPILOT_PROVIDER_BEARER_TOKEN|OPENAI_API_KEY|ANTHROPIC_API_KEY|API_KEY|ACCESS_TOKEN)\s*[=:]\s*)(?:""([^""\r\n]+)""|'([^'\r\n]+)'|([^\s""';,]+))", RegexOptions.Compiled)]
    private static partial Regex EnvSecretAssignmentRegex();

    // Field JSON sensitif ("token": "...", "api_key": "...", "password": "...")
    [GeneratedRegex(@"(?i)(""(?:token|access_token|refresh_token|api_key|apiKey|bearer_token|password|secret|authorization)""\s*:\s*"")([^""]{4,})("")", RegexOptions.Compiled)]
    private static partial Regex JsonSecretFieldRegex();
}
