using GCopilotUI.Core.Services;
using Xunit;

namespace GCopilotUI.Core.Tests;

public sealed class SecretMaskerAndDpapiTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"gcopilot-sec-{Guid.NewGuid():N}");

    [Fact]
    public void Mask_RedactsGitHubTokensApiKeysBearerAndEnvSecrets()
    {
        var raw = string.Join(Environment.NewLine,
            "PAT: github_pat_11ABCDEF1234567890_secretTokenValue99",
            "Classic: ghp_1234567890abcdef123456",
            "OpenAI: sk-proj-abcdefghijklmnopqrstuvwxyz123456",
            "Header: Authorization: Bearer eyJhbGciOiJIUzI1NiJ9.payload.sig",
            "Env: GH_TOKEN=my_env_token_value",
            """Json: {"apiKey":"super-secret-json-value"}""");

        var masked = SecretMasker.Mask(raw);

        Assert.DoesNotContain("github_pat_", masked);
        Assert.DoesNotContain("ghp_123456", masked);
        Assert.DoesNotContain("sk-proj-", masked);
        Assert.DoesNotContain("eyJhbGci", masked);
        Assert.DoesNotContain("my_env_token_value", masked);
        Assert.DoesNotContain("super-secret-json-value", masked);
        Assert.Contains("[REDACTED]", masked);
    }

    [Fact]
    public void DpapiSecretStore_EncryptsOnDisk_RoundTripsAndRegistersMasking()
    {
        var storage = new PortableStorageService(_tempRoot);
        var store = new DpapiSecretStore(storage);
        const string sampleSecret = "custom-unprefixed-secret-value-987654";

        store.SetSecret(DpapiSecretStore.GitHubPatKey, sampleSecret);

        Assert.True(store.HasSecret(DpapiSecretStore.GitHubPatKey));
        Assert.Equal(sampleSecret, store.GetSecret(DpapiSecretStore.GitHubPatKey));

        // Pastikan teks asli tidak pernah tersimpan plaintext di secrets.dat
        var rawDiskText = File.ReadAllText(storage.SecretsFilePath);
        Assert.DoesNotContain(sampleSecret, rawDiskText, StringComparison.Ordinal);

        // Secret yang disimpan otomatis terdaftar di SecretMasker
        var masked = SecretMasker.Mask($"Leaked value: {sampleSecret}");
        Assert.DoesNotContain(sampleSecret, masked);
        Assert.Contains("[REDACTED]", masked);

        store.RemoveSecret(DpapiSecretStore.GitHubPatKey);
        Assert.False(store.HasSecret(DpapiSecretStore.GitHubPatKey));
        Assert.Null(store.GetSecret(DpapiSecretStore.GitHubPatKey));
    }

    [Fact]
    public void Mask_RedactsQuotedEnvAssignments_AndIgnoresShortTrimmedSecrets()
    {
        SecretMasker.RegisterSecret("  abc  ");
        Assert.Equal("abc stays visible", SecretMasker.Mask("abc stays visible"));

        var envLine = """GH_TOKEN="quoted-pat-998877" COPILOT_PROVIDER_API_KEY='single-quoted-key-55'""";
        var masked = SecretMasker.Mask(envLine);

        Assert.DoesNotContain("quoted-pat-998877", masked);
        Assert.DoesNotContain("single-quoted-key-55", masked);
        Assert.Contains("[REDACTED]", masked);
    }

    public void Dispose()
    {
        SecretMasker.ClearRuntimeSecrets();
        if (Directory.Exists(_tempRoot))
        {
            try { Directory.Delete(_tempRoot, recursive: true); } catch { }
        }
    }
}
