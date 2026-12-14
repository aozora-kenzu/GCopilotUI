using GCopilotUI.Core.Models;
using GCopilotUI.Core.Services;
using GCopilotUI.Core.Services.Abstractions;
using Xunit;

namespace GCopilotUI.Core.Tests;

public sealed class CopilotAuthServiceTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"gcopilot-auth-{Guid.NewGuid():N}");

    [Fact]
    public void TryParseDeviceCode_StripsAnsiAndExtractsCodeAndUrl()
    {
        var rawOutput = "\x1B[36m!\x1B[0m First copy your one-time code: \x1B[1mABCD-1234\x1B[0m\nOpen https://github.com/login/device in your browser.";

        var parsed = CopilotAuthService.TryParseDeviceCode(rawOutput, out var uri, out var code);

        Assert.True(parsed);
        Assert.Equal("ABCD-1234", code);
        Assert.Equal("https://github.com/login/device", uri);
    }

    [Fact]
    public void DetectPortableOAuthSession_ReadsConfigJsonAndHostsJson()
    {
        var storage = new PortableStorageService(_tempRoot);
        storage.EnsureDirectories();
        var logger = new LogService(storage);
        var auth = new CopilotAuthService(storage, new InMemorySecretStore(), logger);

        File.WriteAllText(
            Path.Combine(storage.CopilotHomeDirectory, "config.json"),
            """{"last_logged_in_user":{"login":"aozora-kenzu"},"theme":"dark"}""");

        Assert.Equal("aozora-kenzu", auth.DetectPortableOAuthSession());
    }

    [Fact]
    public void DetectPortableOAuthSession_ReadsJsoncCommentsAndCamelCaseKeysFromCopilotCli10()
    {
        var storage = new PortableStorageService(_tempRoot);
        storage.EnsureDirectories();
        var logger = new LogService(storage);
        var auth = new CopilotAuthService(storage, new InMemorySecretStore(), logger);

        File.WriteAllText(
            Path.Combine(storage.CopilotHomeDirectory, "config.json"),
            """
            // User settings belong in settings.json.
            // This file is managed automatically.
            {
              "loggedInUsers": [
                {
                  "host": "https://github.com",
                  "login": "aozora-kenzu",
                  "kind": "githubDotCom"
                }
              ],
              "lastLoggedInUser": {
                "host": "https://github.com",
                "login": "aozora-kenzu"
              }
            }
            """);

        Assert.Equal("aozora-kenzu", auth.DetectPortableOAuthSession());
    }

    [Fact]
    public async Task SignOutOAuthAsync_ClearsCamelCaseJsoncConfigAndAuthFiles()
    {
        var storage = new PortableStorageService(_tempRoot);
        storage.EnsureDirectories();
        var logger = new LogService(storage);
        var auth = new CopilotAuthService(storage, new InMemorySecretStore(), logger);

        var configPath = Path.Combine(storage.CopilotHomeDirectory, "config.json");
        File.WriteAllText(
            configPath,
            """
            // Managed by Copilot CLI
            {
              "loggedInUsers": [{"login": "octocat"}],
              "lastLoggedInUser": {"login": "octocat"},
              "theme": "dark"
            }
            """);

        var ok = await auth.SignOutOAuthAsync(null);

        Assert.True(ok);
        Assert.Null(auth.DetectPortableOAuthSession());
        var updatedConfig = File.ReadAllText(configPath);
        Assert.DoesNotContain("octocat", updatedConfig);
        Assert.Contains("dark", updatedConfig);
    }

    [Fact]
    public async Task SignOutOAuthAsync_ClearsConfigJsonUsersAndAuthFiles()
    {
        var storage = new PortableStorageService(_tempRoot);
        storage.EnsureDirectories();
        var logger = new LogService(storage);
        var auth = new CopilotAuthService(storage, new InMemorySecretStore(), logger);

        var configPath = Path.Combine(storage.CopilotHomeDirectory, "config.json");
        var hostsPath = Path.Combine(storage.CopilotHomeDirectory, "hosts.json");
        File.WriteAllText(configPath, """{"last_logged_in_user":{"login":"octocat"},"logged_in_users":["octocat"],"theme":"dark"}""");
        File.WriteAllText(hostsPath, """{"github.com":{"oauth_token":"gho_1234567890abcdef"}}""");

        var ok = await auth.SignOutOAuthAsync(null);

        Assert.True(ok);
        Assert.False(File.Exists(hostsPath));
        Assert.Null(auth.DetectPortableOAuthSession());
        var updatedConfig = File.ReadAllText(configPath);
        Assert.DoesNotContain("octocat", updatedConfig);
        Assert.Contains("dark", updatedConfig);
    }

    [Fact]
    public void BuildChildEnvironmentVariables_RespectsEffectiveAuthModeWithoutLeakingByokOverPat()
    {
        var storage = new PortableStorageService(_tempRoot);
        storage.EnsureDirectories();
        var logger = new LogService(storage);
        var secrets = new InMemorySecretStore();
        secrets.SetSecret(DpapiSecretStore.GitHubPatKey, "github_pat_test_secret_123456");
        secrets.SetSecret(DpapiSecretStore.ByokApiKey, "sk-test-byok-secret-123456");

        var auth = new CopilotAuthService(storage, secrets, logger);

        // Saat user memilih FineGrainedPat meski BYOK masih Enabled, PAT yang harus disuntikkan
        var patSettings = new AppSettings
        {
            PreferredAuthMode = AuthMode.FineGrainedPat,
            Byok = new ByokProviderSettings { Enabled = true, BaseUrl = "https://api.example.com/v1" }
        };

        var patEnv = auth.BuildChildEnvironmentVariables(patSettings);
        Assert.Equal("github_pat_test_secret_123456", patEnv["GH_TOKEN"]);
        Assert.False(patEnv.ContainsKey("COPILOT_PROVIDER_API_KEY"));

        // Saat user memilih OAuthDeviceFlow dan sesi OAuth ada, PAT tidak boleh menimpa OAuth
        File.WriteAllText(Path.Combine(storage.CopilotHomeDirectory, "config.json"), """{"last_logged_in_user":"octocat"}""");
        var oauthSettings = new AppSettings { PreferredAuthMode = AuthMode.OAuthDeviceFlow };
        var oauthEnv = auth.BuildChildEnvironmentVariables(oauthSettings);
        Assert.False(oauthEnv.ContainsKey("GH_TOKEN"));
        Assert.False(oauthEnv.ContainsKey("COPILOT_PROVIDER_API_KEY"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            try { Directory.Delete(_tempRoot, recursive: true); } catch { }
        }
    }

    private sealed class InMemorySecretStore : ISecretStore
    {
        private readonly Dictionary<string, string> _map = new(StringComparer.Ordinal);
        public string? GetSecret(string key) => _map.TryGetValue(key, out var val) ? val : null;
        public void SetSecret(string key, string value) => _map[key] = value;
        public void RemoveSecret(string key) => _map.Remove(key);
        public bool HasSecret(string key) => _map.ContainsKey(key);
    }
}
