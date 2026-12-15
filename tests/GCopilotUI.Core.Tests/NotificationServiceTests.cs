using System.Text;
using GCopilotUI.Core.Models;
using Xunit;

namespace GCopilotUI.Core.Tests;

public sealed class NotificationServiceTests
{
    [Fact]
    public void NotificationPolicyEvaluator_DefaultSettings_OnlyNotifiesWhenWindowUnfocused()
    {
        var settings = new AppSettings();

        Assert.True(settings.EnableDesktopNotifications);
        Assert.True(settings.EnableNotificationSound);
        Assert.True(settings.NotifyOnlyWhenUnfocused);

        Assert.False(NotificationPolicyEvaluator.ShouldDispatch(settings, isWindowForeground: true));
        Assert.False(NotificationPolicyEvaluator.ShouldPlaySound(settings, isWindowForeground: true));

        Assert.True(NotificationPolicyEvaluator.ShouldDispatch(settings, isWindowForeground: false));
        Assert.True(NotificationPolicyEvaluator.ShouldPlaySound(settings, isWindowForeground: false));
    }

    [Fact]
    public void NotificationPolicyEvaluator_ForegroundAllowedAndSoundDisabledAndForceTest_RespectFlags()
    {
        var alwaysNotifyQuiet = new AppSettings
        {
            EnableDesktopNotifications = true,
            EnableNotificationSound = false,
            NotifyOnlyWhenUnfocused = false
        };

        Assert.True(NotificationPolicyEvaluator.ShouldDispatch(alwaysNotifyQuiet, isWindowForeground: true));
        Assert.False(NotificationPolicyEvaluator.ShouldPlaySound(alwaysNotifyQuiet, isWindowForeground: true));

        var allDisabled = new AppSettings
        {
            EnableDesktopNotifications = false,
            EnableNotificationSound = false,
            NotifyOnlyWhenUnfocused = true
        };

        Assert.False(NotificationPolicyEvaluator.ShouldDispatch(allDisabled, isWindowForeground: false));
        Assert.True(NotificationPolicyEvaluator.ShouldDispatch(allDisabled, isWindowForeground: true, forceTest: true));
        Assert.True(NotificationPolicyEvaluator.ShouldPlaySound(allDisabled, isWindowForeground: true, forceTest: true));
    }

    [Theory]
    [InlineData(DesktopNotificationKind.Completed)]
    [InlineData(DesktopNotificationKind.ApprovalRequired)]
    [InlineData(DesktopNotificationKind.Error)]
    [InlineData(DesktopNotificationKind.Info)]
    public void NotificationSoundSynthesizer_GeneratesValidRiffWaveHeaders(DesktopNotificationKind kind)
    {
        var wav = NotificationSoundSynthesizer.GenerateWav(kind);

        Assert.True(wav.Length > 1000);
        Assert.Equal("RIFF", Encoding.ASCII.GetString(wav, 0, 4));
        Assert.Equal("WAVE", Encoding.ASCII.GetString(wav, 8, 4));
        Assert.Equal("fmt ", Encoding.ASCII.GetString(wav, 12, 4));
        Assert.Equal("data", Encoding.ASCII.GetString(wav, 36, 4));
    }
}
