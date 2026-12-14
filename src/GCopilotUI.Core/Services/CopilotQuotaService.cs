using System.Diagnostics;
using System.Net.Http.Headers;
using GCopilotUI.Core.Models;
using GCopilotUI.Core.Services.Abstractions;

namespace GCopilotUI.Core.Services;

// Mengambil kuota Copilot realtime via token OAuth GitHub CLI (`gh auth token` -> https://api.github.com/copilot_internal/user).
// Token hanya disimpan di memori selama HTTP request dan tidak pernah ditulis ke disk atau log.
public sealed class CopilotQuotaService : ICopilotQuotaService
{
    private const string QuotaEndpoint = "https://api.github.com/copilot_internal/user";

    private static readonly HttpClient DefaultHttpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(10)
    };

    private readonly LogService? _logger;
    private readonly HttpClient _httpClient;
    private readonly Func<CancellationToken, Task<string?>> _tokenProvider;

    public CopilotQuotaService(
        LogService? logger = null,
        HttpClient? httpClient = null,
        Func<CancellationToken, Task<string?>>? tokenProvider = null)
    {
        _logger = logger;
        _httpClient = httpClient ?? DefaultHttpClient;
        _tokenProvider = tokenProvider ?? GetGhCliOAuthTokenAsync;
    }

    public async Task<CopilotUsageInfo?> TryFetchRealtimeQuotaAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var token = (await _tokenProvider(cancellationToken).ConfigureAwait(false))?.Trim();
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
                _logger?.Debug("Quota", $"Realtime Copilot quota endpoint returned HTTP {(int)response.StatusCode}.");
                return null;
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return CopilotUsageParser.ParseInternalUserJson(body);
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
