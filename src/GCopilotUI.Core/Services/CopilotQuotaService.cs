using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text.Json;
using GCopilotUI.Core.Models;
using GCopilotUI.Core.Services.Abstractions;

namespace GCopilotUI.Core.Services;

// Mengambil kuota Copilot realtime dari https://api.github.com/copilot_internal/user
// (endpoint yang sama dengan tampilan kuota VS Code) memakai token milik akun yang
// benar-benar aktif di GCopilotUI:
//   - Mode PAT        -> Fine-Grained PAT dari DPAPI (atau token environment)
//   - Mode OAuth      -> token sesi portable data/copilot-home bila tersimpan sebagai file,
//                        selain itu token `gh` hanya bila login gh sama dengan akun OAuth aktif
// Token hanya disimpan di memori selama HTTP request dan tidak pernah ditulis ke disk atau log.
// Bila tidak ada token yang cocok dengan akun aktif, kembalikan null agar pemanggil
// jatuh kembali ke /usage CLI (yang selalu milik akun CLI aktif).
public sealed class CopilotQuotaService : ICopilotQuotaService
{
    private const string QuotaEndpoint = "https://api.github.com/copilot_internal/user";
    private const string UserEndpoint = "https://api.github.com/user";

    private static readonly HttpClient DefaultHttpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(10)
    };

    private readonly LogService? _logger;
    private readonly ICopilotAuthService? _authService;
    private readonly HttpClient _httpClient;
    private readonly Func<CancellationToken, Task<string?>>? _tokenProviderOverride;
    private readonly Func<CancellationToken, Task<(string? Token, string? Login)>> _ghIdentityProvider;

    public CopilotQuotaService(
        LogService? logger = null,
        ICopilotAuthService? authService = null,
        HttpClient? httpClient = null,
        Func<CancellationToken, Task<string?>>? tokenProvider = null,
        Func<CancellationToken, Task<(string? Token, string? Login)>>? ghIdentityProvider = null)
    {
        _logger = logger;
        _authService = authService;
        _httpClient = httpClient ?? DefaultHttpClient;
        _tokenProviderOverride = tokenProvider;
        _ghIdentityProvider = ghIdentityProvider ?? GetGhIdentityAsync;
    }

    public async Task<CopilotUsageInfo?> TryFetchRealtimeQuotaAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        try
        {
            var candidate = await ResolveTokenCandidateAsync(settings, cancellationToken).ConfigureAwait(false);
            if (candidate is null)
            {
                return null;
            }

            var (token, sourceLabel, knownLogin) = candidate.Value;
            if (string.IsNullOrWhiteSpace(token) ||
                token.StartsWith("ghp_", StringComparison.OrdinalIgnoreCase))
            {
                // Classic PAT (ghp_...) tidak diterima oleh endpoint internal Copilot
                return null;
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, QuotaEndpoint);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            request.Headers.UserAgent.ParseAdd("GCopilotUI/1.0");
            request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");

            using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                _logger?.Debug("Quota", $"Realtime Copilot quota endpoint returned HTTP {(int)response.StatusCode} (source: {sourceLabel}).");
                return null;
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var info = CopilotUsageParser.ParseInternalUserJson(body);
            if (info is null)
            {
                return null;
            }

            var login = knownLogin ?? await TryFetchLoginAsync(token, cancellationToken).ConfigureAwait(false);
            info.SourceLabel = string.IsNullOrWhiteSpace(login)
                ? $"Live GitHub API ({sourceLabel})"
                : $"Live GitHub API ({sourceLabel}: {login})";
            return info;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex)
        {
            _logger?.Debug("Quota", $"Realtime Copilot quota unavailable: {ex.Message}");
            return null;
        }
    }

    // Memilih token kuota mengikuti mode autentikasi efektif, sama seperti injeksi env ACP.
    // Mengembalikan (token, label sumber, login yang sudah diketahui) atau null bila tidak
    // ada token yang terbukti milik akun aktif.
    private async Task<(string Token, string SourceLabel, string? KnownLogin)?> ResolveTokenCandidateAsync(
        AppSettings settings,
        CancellationToken cancellationToken)
    {
        // Jalur override eksplisit (dipakai pengujian deterministik tanpa proses gh)
        if (_tokenProviderOverride is not null)
        {
            var overrideToken = (await _tokenProviderOverride(cancellationToken).ConfigureAwait(false))?.Trim();
            return string.IsNullOrWhiteSpace(overrideToken) ? null : (overrideToken, "gh", null);
        }

        if (_authService is null)
        {
            // Tanpa layanan auth, pertahankan perilaku lama: token gh apa adanya
            var (legacyToken, legacyLogin) = await _ghIdentityProvider(cancellationToken).ConfigureAwait(false);
            return string.IsNullOrWhiteSpace(legacyToken) ? null : (legacyToken, "gh", legacyLogin);
        }

        var oauthAccount = _authService.GetPortableOAuthAccount();
        var pat = _authService.GetPat();
        var byokReady = settings.Byok.Enabled &&
                        !string.IsNullOrWhiteSpace(_authService.GetByokApiKey()) &&
                        !string.IsNullOrWhiteSpace(settings.Byok.BaseUrl);
        var envToken = FirstNonEmpty(
            Environment.GetEnvironmentVariable("COPILOT_GITHUB_TOKEN"),
            Environment.GetEnvironmentVariable("GH_TOKEN"),
            Environment.GetEnvironmentVariable("GITHUB_TOKEN"));

        var mode = CopilotAuthService.ResolveEffectiveAuthMode(
            settings,
            hasOAuth: !string.IsNullOrWhiteSpace(oauthAccount),
            hasPat: !string.IsNullOrWhiteSpace(pat),
            byokReady: byokReady,
            hasEnvToken: !string.IsNullOrWhiteSpace(envToken));

        switch (mode)
        {
            case AuthMode.ByokProvider:
                // Kuota GitHub tidak berlaku untuk BYOK
                return null;

            case AuthMode.FineGrainedPat:
                if (!string.IsNullOrWhiteSpace(pat))
                {
                    return (pat, "PAT", null);
                }

                return string.IsNullOrWhiteSpace(envToken) ? null : (envToken, "PAT", null);

            case AuthMode.OAuthDeviceFlow:
            {
                var portableToken = _authService.TryReadPortableOAuthToken();
                if (!string.IsNullOrWhiteSpace(portableToken))
                {
                    return (portableToken, "OAuth", oauthAccount);
                }

                // Token gh hanya dipakai bila akunnya sama dengan akun OAuth aktif;
                // bila berbeda, kuota gh akan menyesatkan — serahkan ke fallback /usage.
                var (ghToken, ghLogin) = await _ghIdentityProvider(cancellationToken).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(ghToken) &&
                    !string.IsNullOrWhiteSpace(oauthAccount) &&
                    string.Equals(ghLogin, oauthAccount, StringComparison.OrdinalIgnoreCase))
                {
                    return (ghToken, "gh", ghLogin);
                }

                _logger?.Debug("Quota", "Skipping gh quota token because the gh account does not match the active GCopilotUI OAuth account.");
                return null;
            }

            default:
                return null;
        }
    }

    private async Task<string?> TryFetchLoginAsync(string token, CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, UserEndpoint);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            request.Headers.UserAgent.ParseAdd("GCopilotUI/1.0");
            request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");

            using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.ValueKind == JsonValueKind.Object &&
                   doc.RootElement.TryGetProperty("login", out var loginEl) &&
                   loginEl.ValueKind == JsonValueKind.String
                ? loginEl.GetString()
                : null;
        }
        catch
        {
            // Label akun bersifat pelengkap; kegagalan lookup tidak menggagalkan kuota
            return null;
        }
    }

    private async Task<(string? Token, string? Login)> GetGhIdentityAsync(CancellationToken cancellationToken)
    {
        var token = await GetGhCliOAuthTokenAsync(cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(token))
        {
            return (null, null);
        }

        var login = await TryFetchLoginAsync(token, cancellationToken).ConfigureAwait(false);
        return (token, login);
    }

    private static string? FirstNonEmpty(params string?[] values)
    {
        foreach (var value in values)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value.Trim();
            }
        }

        return null;
    }

    private static async Task<string?> GetGhCliOAuthTokenAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            linkedCts.CancelAfter(TimeSpan.FromSeconds(4));

            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "gh",
                    Arguments = "auth token",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                }
            };

            if (!process.Start())
            {
                return null;
            }

            var stdoutTask = process.StandardOutput.ReadToEndAsync(linkedCts.Token);
            var stderrTask = process.StandardError.ReadToEndAsync(linkedCts.Token);

            await process.WaitForExitAsync(linkedCts.Token).ConfigureAwait(false);
            var token = (await stdoutTask.ConfigureAwait(false)).Trim();
            _ = await stderrTask.ConfigureAwait(false);

            if (process.ExitCode != 0 ||
                string.IsNullOrWhiteSpace(token) ||
                token.StartsWith("ghp_", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return token;
        }
        catch
        {
            // gh tidak terpasang atau sesi gh tidak aktif: jatuh kembali ke /usage CLI secara senyap
            return null;
        }
    }
}
