using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using GCopilotUI.Core.Models;

namespace GCopilotUI.Core.Services;

// Mengambil dan meng-cache avatar profil GitHub ke folder portable data/avatars/
public sealed partial class GitHubAvatarService
{
    private static readonly TimeSpan CacheDuration = TimeSpan.FromDays(7);

    private readonly PortableStorageService _storage;
    private readonly HttpClient _httpClient;

    public GitHubAvatarService(PortableStorageService storage, HttpClient? httpClient = null)
    {
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _httpClient = httpClient ?? CreateDefaultHttpClient();
    }

    public async Task<string?> GetAvatarFilePathAsync(string? githubUsername, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(githubUsername))
        {
            return null;
        }

        var cleanUser = githubUsername.Trim().TrimStart('@');
        if (!ValidGitHubUserRegex().IsMatch(cleanUser))
        {
            return null;
        }

        try
        {
            var avatarsDir = Path.Combine(_storage.DataDirectory, "avatars");
            Directory.CreateDirectory(avatarsDir);

            var localPath = Path.Combine(avatarsDir, $"{cleanUser.ToLowerInvariant()}.png");
            if (File.Exists(localPath))
            {
                var info = new FileInfo(localPath);
                if (info.Length > 0 && (DateTimeOffset.UtcNow - info.LastWriteTimeUtc) < CacheDuration)
                {
                    return localPath;
                }
            }

            var avatarUrl = $"https://github.com/{Uri.EscapeDataString(cleanUser)}.png?size=64";
            using var response = await _httpClient.GetAsync(avatarUrl, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return File.Exists(localPath) ? localPath : null;
            }

            var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            if (bytes.Length < 16)
            {
                return File.Exists(localPath) ? localPath : null;
            }

            var tempPath = $"{localPath}.{Guid.NewGuid():N}.tmp";
            try
            {
                await File.WriteAllBytesAsync(tempPath, bytes, cancellationToken).ConfigureAwait(false);
                File.Move(tempPath, localPath, overwrite: true);
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    try { File.Delete(tempPath); } catch { }
                }
            }

            return localPath;
        }
        catch
        {
            return null;
        }
    }

    private static HttpClient CreateDefaultHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("GCopilotUI", AppVersionInfo.CurrentVersion));
        return client;
    }

    [GeneratedRegex(@"^[A-Za-z0-9](?:[A-Za-z0-9-]{0,37}[A-Za-z0-9])?$", RegexOptions.Compiled)]
    private static partial Regex ValidGitHubUserRegex();
}
