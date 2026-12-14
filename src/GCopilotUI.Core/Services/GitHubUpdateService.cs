using System.Net.Http.Headers;
using System.Text.Json;
using GCopilotUI.Core.Models;

namespace GCopilotUI.Core.Services;

// Hasil pengecekan pembaruan aplikasi GCopilotUI dari GitHub Releases
public sealed class AppUpdateCheckResult
{
    public bool Success { get; set; }
    public bool UpdateAvailable { get; set; }
    public string CurrentVersion { get; set; } = string.Empty;
    public string LatestVersion { get; set; } = string.Empty;
    public string ReleaseUrl { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
}

// Memeriksa versi rilis terbaru aplikasi GCopilotUI di GitHub Releases
public sealed class GitHubUpdateService
{
    private const string RepoOwner = "aozora-kenzu";
    private const string RepoName = "GCopilotUI";

    private readonly HttpClient _httpClient;

    public GitHubUpdateService(HttpClient? httpClient = null)
    {
        _httpClient = httpClient ?? CreateDefaultHttpClient();
    }

    public async Task<AppUpdateCheckResult> CheckForUpdatesAsync(
        string currentVersion,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var apiUrl = $"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases/latest";
            using var response = await _httpClient.GetAsync(apiUrl, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return new AppUpdateCheckResult
                {
                    Success = false,
                    CurrentVersion = currentVersion,
                    Message = $"Release check returned HTTP {(int)response.StatusCode}."
                };
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            var root = doc.RootElement;

            var tag = root.TryGetProperty("tag_name", out var tagEl) ? tagEl.GetString() ?? string.Empty : string.Empty;
            var htmlUrl = root.TryGetProperty("html_url", out var urlEl) ? urlEl.GetString() ?? string.Empty : string.Empty;
            var latestClean = tag.TrimStart('v', 'V');

            var isNewer = IsNewerVersion(currentVersion, latestClean);

            return new AppUpdateCheckResult
            {
                Success = true,
                UpdateAvailable = isNewer,
                CurrentVersion = currentVersion,
                LatestVersion = latestClean,
                ReleaseUrl = htmlUrl,
                Message = isNewer
                    ? $"New version v{latestClean} is available."
                    : $"GCopilotUI v{currentVersion} is up to date."
            };
        }
        catch (Exception ex)
        {
            return new AppUpdateCheckResult
            {
                Success = false,
                CurrentVersion = currentVersion,
                Message = $"Update check failed: {ex.Message}"
            };
        }
    }

    internal static bool IsNewerVersion(string currentRaw, string latestRaw)
    {
        var currentClean = currentRaw.TrimStart('v', 'V').Split('-')[0];
        var latestClean = latestRaw.TrimStart('v', 'V').Split('-')[0];

        if (Version.TryParse(currentClean, out var currentVer) &&
            Version.TryParse(latestClean, out var latestVer))
        {
            return latestVer > currentVer;
        }

        return false;
    }

    private static HttpClient CreateDefaultHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("GCopilotUI", AppVersionInfo.CurrentVersion));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }
}
