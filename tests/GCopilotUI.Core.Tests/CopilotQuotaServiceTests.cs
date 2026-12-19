using System.Net;
using System.Text;
using GCopilotUI.Core.Models;
using GCopilotUI.Core.Services;
using GCopilotUI.Core.Services.Abstractions;
using Xunit;

namespace GCopilotUI.Core.Tests;

public sealed class CopilotQuotaServiceTests
{
    [Fact]
    public void ParseInternalUserJson_FreePlanWithSnapshots_ParsesCreditsAndInlineUsage()
    {
        const string json = """
        {
          "copilot_plan": "free",
          "quota_reset_date_utc": "2027-01-01T00:00:00Z",
          "quota_snapshots": {
            "premium_interactions": {
              "entitlement": 50,
              "remaining": 43,
              "percent_remaining": 86.0,
              "unlimited": false
            },
            "completions": {
              "entitlement": 2000,
              "remaining": 2000,
              "percent_remaining": 100.0,
              "unlimited": false
            }
          }
        }
        """;

        var info = CopilotUsageParser.ParseInternalUserJson(json);

        Assert.NotNull(info);
        Assert.Equal("Copilot Free", info!.PlanLabel);
        Assert.Equal(14.0, info.CreditsPercentUsed);
        Assert.Equal("14% used", info.CreditsSummary);
        Assert.True(info.HasQuotaBar);
        Assert.True(info.HasInlineQuota);
        Assert.Equal(0.0, info.InlinePercentUsed);
        Assert.Equal("0% used", info.InlineSummary);
        Assert.Equal("7 / 50 credits used (43 remaining)", info.SessionTokensSummary);
        Assert.StartsWith("Resets ", info.ResetLabel);
        Assert.Equal("Source: Live GitHub API", info.FooterText);
    }

    [Fact]
    public void ParseInternalUserJson_FreeLimitedSkuWithInactivePremiumInteractions_UsesChatSnapshotAndCopilotFree()
    {
        const string json = """
        {
          "copilot_plan": "individual",
          "access_type_sku": "free_limited_copilot",
          "quota_reset_date_utc": "2027-01-01T00:00:00.000Z",
          "quota_snapshots": {
            "chat": {
              "percent_remaining": 77.0,
              "unlimited": false,
              "has_quota": true,
              "credits_used": 45,
              "remaining": 154,
              "entitlement": 200
            },
            "completions": {
              "percent_remaining": 100.0,
              "unlimited": false,
              "has_quota": true,
              "remaining": 2000,
              "entitlement": 2000
            },
            "premium_interactions": {
              "percent_remaining": 0.0,
              "unlimited": false,
              "has_quota": false,
              "remaining": 0,
              "entitlement": 0
            }
          }
        }
        """;

        var info = CopilotUsageParser.ParseInternalUserJson(json);

        Assert.NotNull(info);
        Assert.Equal("Copilot Free", info!.PlanLabel);
        Assert.Equal(23.0, info.CreditsPercentUsed);
        Assert.Equal("23% used", info.CreditsSummary);
        // Jumlah terpakai diturunkan dari entitlement - remaining (200 - 154 = 46),
        // bukan credits_used API (45) yang terpotong sehingga tidak menjumlah ke entitlement
        Assert.Equal("46 / 200 credits used (154 remaining)", info.SessionTokensSummary);
        Assert.Equal(0.0, info.InlinePercentUsed);
    }

    [Fact]
    public void ParseInternalUserJson_UnlimitedCredits_SetsUnlimitedState()
    {
        const string json = """
        {
          "copilot_plan": "enterprise",
          "quota_snapshots": {
            "premium_interactions": {
              "unlimited": true
            }
          }
        }
        """;

        var info = CopilotUsageParser.ParseInternalUserJson(json);

        Assert.NotNull(info);
        Assert.Equal("Copilot Enterprise", info!.PlanLabel);
        Assert.True(info.IsUnlimitedCredits);
        Assert.Equal(0, info.CreditsPercentUsed);
        Assert.Equal("Unlimited", info.CreditsSummary);
    }

    [Fact]
    public void ParseInternalUserJson_FractionalCredits_DerivesConsistentUsedCountAndPercent()
    {
        const string json = """
        {
          "copilot_plan": "free",
          "quota_reset_date_utc": "2027-01-01T00:00:00Z",
          "quota_snapshots": {
            "chat": {
              "percent_remaining": 1.2,
              "unlimited": false,
              "has_quota": true,
              "credits_used": 197,
              "remaining": 2.4,
              "entitlement": 200
            },
            "completions": {
              "percent_remaining": 100.0,
              "unlimited": false,
              "has_quota": true,
              "remaining": 2000,
              "entitlement": 2000
            }
          }
        }
        """;

        var info = CopilotUsageParser.ParseInternalUserJson(json);

        Assert.NotNull(info);
        Assert.Equal(98.8, info!.CreditsPercentUsed!.Value, precision: 5);
        Assert.Equal("197.6 / 200 credits used (2.4 remaining)", info.SessionTokensSummary);
    }

    [Fact]
    public async Task TryFetchRealtimeQuotaAsync_ValidOAuthToken_SendsBearerAndParsesQuota()
    {
        string? capturedAuthHeader = null;
        string? capturedUrl = null;
        var handler = new StubHttpMessageHandler(req =>
        {
            if (req.RequestUri?.ToString() == "https://api.github.com/copilot_internal/user")
            {
                capturedAuthHeader = req.Headers.Authorization?.ToString();
                capturedUrl = req.RequestUri?.ToString();
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                {
                  "copilot_plan": "pro",
                  "quota_reset_date": "2027-01-01",
                  "quota_snapshots": {
                    "premium_interactions": {
                      "entitlement": 300,
                      "remaining": 225,
                      "percent_remaining": 75.0,
                      "unlimited": false
                    }
                  }
                }
                """, Encoding.UTF8, "application/json")
            };
        });

        using var httpClient = new HttpClient(handler);
        var service = new CopilotQuotaService(
            logger: null,
            httpClient: httpClient,
            tokenProvider: _ => Task.FromResult<string?>("gho_test_token"));

        var result = await service.TryFetchRealtimeQuotaAsync(new AppSettings());

        Assert.Equal("https://api.github.com/copilot_internal/user", capturedUrl);
        Assert.Equal("Bearer gho_test_token", capturedAuthHeader);
        Assert.NotNull(result);
        Assert.Equal("Copilot Pro", result!.PlanLabel);
        Assert.Equal(25.0, result.CreditsPercentUsed);
        Assert.Equal("25% used", result.CreditsSummary);
        Assert.Equal("Resets 2027-01-01", result.ResetLabel);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ghp_classic_token")]
    public async Task TryFetchRealtimeQuotaAsync_MissingOrClassicPatToken_SkipsHttpAndReturnsNull(string? token)
    {
        var calledHttp = false;
        var handler = new StubHttpMessageHandler(_ =>
        {
            calledHttp = true;
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        using var httpClient = new HttpClient(handler);
        var service = new CopilotQuotaService(
            logger: null,
            httpClient: httpClient,
            tokenProvider: _ => Task.FromResult(token));

        var result = await service.TryFetchRealtimeQuotaAsync(new AppSettings());

        Assert.Null(result);
        Assert.False(calledHttp);
    }

    [Fact]
    public async Task TryFetchRealtimeQuotaAsync_HttpForbidden_ReturnsNullGracefully()
    {
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.Forbidden));
        using var httpClient = new HttpClient(handler);
        var service = new CopilotQuotaService(
            logger: null,
            httpClient: httpClient,
            tokenProvider: _ => Task.FromResult<string?>("gho_test_token"));

        var result = await service.TryFetchRealtimeQuotaAsync(new AppSettings());

        Assert.Null(result);
    }

    [Fact]
    public async Task TryFetchRealtimeQuotaAsync_PatMode_UsesPatTokenAndLabelsAccount()
    {
        string? quotaAuthHeader = null;
        var handler = new StubHttpMessageHandler(req =>
        {
            if (req.RequestUri?.ToString() == "https://api.github.com/user")
            {
                return JsonOk("""{ "login": "other-account" }""");
            }

            quotaAuthHeader = req.Headers.Authorization?.ToString();
            return JsonOk(ProQuotaJson);
        });

        using var httpClient = new HttpClient(handler);
        var auth = new FakeAuthService
        {
            Pat = "github_pat_test_token",
            OAuthAccount = "aozora-kenzu"
        };
        var service = new CopilotQuotaService(logger: null, authService: auth, httpClient: httpClient);
        var settings = new AppSettings { PreferredAuthMode = AuthMode.FineGrainedPat };

        var result = await service.TryFetchRealtimeQuotaAsync(settings);

        Assert.Equal("Bearer github_pat_test_token", quotaAuthHeader);
        Assert.NotNull(result);
        Assert.Equal("Live GitHub API (PAT: other-account)", result!.SourceLabel);
    }

    [Fact]
    public async Task TryFetchRealtimeQuotaAsync_OAuthMode_PortableTokenPreferredOverGh()
    {
        string? quotaAuthHeader = null;
        var handler = new StubHttpMessageHandler(req =>
        {
            quotaAuthHeader = req.Headers.Authorization?.ToString();
            return JsonOk(ProQuotaJson);
        });

        using var httpClient = new HttpClient(handler);
        var auth = new FakeAuthService
        {
            OAuthAccount = "aozora-kenzu",
            PortableToken = "gho_portable_token"
        };
        var service = new CopilotQuotaService(
            logger: null,
            authService: auth,
            httpClient: httpClient,
            ghIdentityProvider: _ => Task.FromResult<(string?, string?)>(("gho_gh_token", "someone-else")));
        var settings = new AppSettings { PreferredAuthMode = AuthMode.OAuthDeviceFlow };

        var result = await service.TryFetchRealtimeQuotaAsync(settings);

        Assert.Equal("Bearer gho_portable_token", quotaAuthHeader);
        Assert.NotNull(result);
        Assert.Equal("Live GitHub API (OAuth: aozora-kenzu)", result!.SourceLabel);
    }

    [Fact]
    public async Task TryFetchRealtimeQuotaAsync_OAuthMode_GhAccountMismatch_ReturnsNullWithoutQuotaCall()
    {
        var quotaCalled = false;
        var handler = new StubHttpMessageHandler(_ =>
        {
            quotaCalled = true;
            return JsonOk(ProQuotaJson);
        });

        using var httpClient = new HttpClient(handler);
        var auth = new FakeAuthService { OAuthAccount = "aozora-kenzu" };
        var service = new CopilotQuotaService(
            logger: null,
            authService: auth,
            httpClient: httpClient,
            ghIdentityProvider: _ => Task.FromResult<(string?, string?)>(("gho_gh_token", "someone-else")));
        var settings = new AppSettings { PreferredAuthMode = AuthMode.OAuthDeviceFlow };

        var result = await service.TryFetchRealtimeQuotaAsync(settings);

        Assert.Null(result);
        Assert.False(quotaCalled);
    }

    [Fact]
    public async Task TryFetchRealtimeQuotaAsync_OAuthMode_GhAccountMatches_UsesGhToken()
    {
        string? quotaAuthHeader = null;
        var handler = new StubHttpMessageHandler(req =>
        {
            quotaAuthHeader = req.Headers.Authorization?.ToString();
            return JsonOk(ProQuotaJson);
        });

        using var httpClient = new HttpClient(handler);
        var auth = new FakeAuthService { OAuthAccount = "aozora-kenzu" };
        var service = new CopilotQuotaService(
            logger: null,
            authService: auth,
            httpClient: httpClient,
            ghIdentityProvider: _ => Task.FromResult<(string?, string?)>(("gho_gh_token", "aozora-kenzu")));
        var settings = new AppSettings { PreferredAuthMode = AuthMode.OAuthDeviceFlow };

        var result = await service.TryFetchRealtimeQuotaAsync(settings);

        Assert.Equal("Bearer gho_gh_token", quotaAuthHeader);
        Assert.NotNull(result);
        Assert.Equal("Live GitHub API (gh: aozora-kenzu)", result!.SourceLabel);
    }

    private const string ProQuotaJson = """
    {
      "copilot_plan": "pro",
      "quota_reset_date": "2027-01-01",
      "quota_snapshots": {
        "premium_interactions": {
          "entitlement": 300,
          "remaining": 225,
          "percent_remaining": 75.0,
          "unlimited": false
        }
      }
    }
    """;

    private static HttpResponseMessage JsonOk(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json")
    };

    private sealed class FakeAuthService : ICopilotAuthService
    {
        public string? Pat { get; set; }
        public string? OAuthAccount { get; set; }
        public string? PortableToken { get; set; }

        public Task<AuthStatusInfo> CheckAuthStatusAsync(
            BinaryStatusInfo binaryStatus,
            AppSettings settings,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new AuthStatusInfo());

        public Task<DeviceLoginResult> RunDeviceCodeLoginAsync(
            string copilotExecutablePath,
            Action<DeviceCodeInfo> onDeviceCodeReceived,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new DeviceLoginResult());

        public void SavePat(string token) => Pat = token;
        public void ClearPat() => Pat = null;
        public string? GetPat() => Pat;
        public string? GetPortableOAuthAccount() => OAuthAccount;
        public string? TryReadPortableOAuthToken() => PortableToken;
        public void SaveByokApiKey(string apiKey) { }
        public void ClearByokApiKey() { }
        public string? GetByokApiKey() => null;
        public Task<bool> SignOutOAuthAsync(string? copilotExecutablePath, CancellationToken cancellationToken = default) =>
            Task.FromResult(true);
        public Dictionary<string, string> BuildChildEnvironmentVariables(AppSettings settings) => new();
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

        public StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        {
            _responder = responder;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(_responder(request));
        }
    }
}
