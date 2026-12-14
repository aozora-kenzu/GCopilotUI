using System.Net;
using System.Text;
using GCopilotUI.Core.Services;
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
        Assert.Equal("Source: Live GitHub API (gh)", info.FooterText);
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
        Assert.Equal("45 / 200 credits used (154 remaining)", info.SessionTokensSummary);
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
    public async Task TryFetchRealtimeQuotaAsync_ValidOAuthToken_SendsBearerAndParsesQuota()
    {
        string? capturedAuthHeader = null;
        string? capturedUrl = null;
        var handler = new StubHttpMessageHandler(req =>
        {
            capturedAuthHeader = req.Headers.Authorization?.ToString();
            capturedUrl = req.RequestUri?.ToString();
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

        var result = await service.TryFetchRealtimeQuotaAsync();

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
    [InlineData("ghp_classic_pat_not_supported")]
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

        var result = await service.TryFetchRealtimeQuotaAsync();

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

        var result = await service.TryFetchRealtimeQuotaAsync();

        Assert.Null(result);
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
