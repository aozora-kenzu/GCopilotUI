using GCopilotUI.Core.Models;
using GCopilotUI.Core.Services;
using Xunit;

namespace GCopilotUI.Core.Tests;

public sealed class CopilotUsageParserTests
{
    [Fact]
    public void Parse_ExtractsPlanPercentageAndResetLabel()
    {
        const string sample = """
            Copilot Free
            Credits: 14% used
            Resets Jan 1 at 8:00 AM
            Session tokens: 2,450 input / 620 output
            """;

        var info = CopilotUsageParser.Parse(sample, AuthMode.OAuthDeviceFlow);

        Assert.False(info.IsByok);
        Assert.Equal("Copilot Free", info.PlanLabel);
        Assert.True(info.HasQuotaBar);
        Assert.Equal(14.0, info.CreditsPercentUsed);
        Assert.Equal("14% used", info.CreditsSummary);
        Assert.Contains("Resets Jan 1", info.ResetLabel);
        Assert.Contains("Session tokens", info.SessionTokensSummary);
    }

    [Fact]
    public void Parse_ExtractsRatioWhenPercentageAbsent()
    {
        const string sample = "Copilot Pro\nPremium requests: 12 / 50 used\nResets Feb 1";

        var info = CopilotUsageParser.Parse(sample, AuthMode.FineGrainedPat);

        Assert.Equal("Copilot Pro", info.PlanLabel);
        Assert.Equal(24.0, info.CreditsPercentUsed);
        Assert.Contains("12 / 50", info.CreditsSummary);
    }

    [Fact]
    public void Parse_HandlesByokAndSessionOnlyFallback()
    {
        var byok = CopilotUsageParser.Parse("tokens: 100", AuthMode.ByokProvider);
        Assert.True(byok.IsByok);
        Assert.False(byok.HasQuotaBar);
        Assert.Equal("BYOK Provider", byok.PlanLabel);

        var sessionOnly = CopilotUsageParser.Parse("Total usage est: 3 premium requests", AuthMode.OAuthDeviceFlow);
        Assert.False(sessionOnly.HasQuotaBar);
        Assert.Contains("3 premium request(s)", sessionOnly.CreditsSummary);
    }
}
