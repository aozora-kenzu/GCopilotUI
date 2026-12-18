using GCopilotUI.Core.Models;
using GCopilotUI.Core.Services;
using Xunit;

namespace GCopilotUI.Core.Tests;

public sealed class SingleInstanceAndAnimationTests
{
    [Fact]
    public void SingleInstanceGuard_BuildNames_IsCaseInsensitiveAndUniquePerFolder()
    {
        var (mutexA1, eventA1) = SingleInstanceGuard.BuildNames(@"C:\Portable\GCopilotUI\");
        var (mutexA2, eventA2) = SingleInstanceGuard.BuildNames(@"c:\portable\gcopilotui");
        var (mutexB, eventB) = SingleInstanceGuard.BuildNames(@"D:\Other\GCopilotUI");

        Assert.Equal(mutexA1, mutexA2);
        Assert.Equal(eventA1, eventA2);
        Assert.NotEqual(mutexA1, mutexB);
        Assert.NotEqual(eventA1, eventB);
        Assert.StartsWith(@"Local\GCopilotUI_Mutex_", mutexA1);
        Assert.StartsWith(@"Local\GCopilotUI_Activate_", eventA1);
    }

    [Fact]
    public void SingleInstanceGuard_BlocksSecondInstance_SignalsPrimary_AndAllowsRestartAfterRelease()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"gcopilot-mutex-{Guid.NewGuid():N}");

        using var primary = SingleInstanceGuard.TryAcquire(folder);
        Assert.True(primary.IsPrimaryInstance);

        using var activatedSignal = new ManualResetEventSlim(false);
        primary.StartActivationListener(() => activatedSignal.Set());

        // Uji dari thread terpisah agar perilaku mutex lintas-thread/proses terverifikasi secara akurat
        var secondAcquired = true;
        var signaled = false;
        var probeThread = new Thread(() =>
        {
            using var second = SingleInstanceGuard.TryAcquire(folder, TimeSpan.Zero);
            secondAcquired = second.IsPrimaryInstance;
            if (!second.IsPrimaryInstance)
            {
                signaled = second.SignalExistingInstance();
            }
        });
        probeThread.Start();
        Assert.True(probeThread.Join(TimeSpan.FromSeconds(5)));

        Assert.False(secondAcquired);
        Assert.True(signaled);
        Assert.True(activatedSignal.Wait(TimeSpan.FromSeconds(2)));

        // Setelah ReleaseForRestart(), instance baru pasca-update harus bisa langsung memperoleh mutex
        primary.ReleaseForRestart();

        using var restarted = SingleInstanceGuard.TryAcquire(folder, TimeSpan.FromSeconds(1));
        Assert.True(restarted.IsPrimaryInstance);
    }

    [Fact]
    public void AnimationPolicyHelper_EnforcesMutualExclusivityAndOverridesOsOffFlag()
    {
        var defaults = new AppSettings();
        Assert.True(defaults.ForceSmoothAnimations);
        Assert.False(defaults.ReducedMotion);

        // ForceSmoothAnimations = true mengabaikan OS Animation effects = Off
        Assert.True(AnimationPolicyHelper.ShouldEnableAnimations(forceSmoothAnimations: true, reducedMotion: false, osAnimationsEnabled: false));
        // ReducedMotion = true selalu mematikan animasi
        Assert.False(AnimationPolicyHelper.ShouldEnableAnimations(forceSmoothAnimations: false, reducedMotion: true, osAnimationsEnabled: true));
        // Saat keduanya mati, ikuti pengaturan OS Windows
        Assert.False(AnimationPolicyHelper.ShouldEnableAnimations(forceSmoothAnimations: false, reducedMotion: false, osAnimationsEnabled: false));
        Assert.True(AnimationPolicyHelper.ShouldEnableAnimations(forceSmoothAnimations: false, reducedMotion: false, osAnimationsEnabled: true));

        // Mutual exclusivity saat toggle diubah
        var (f1, r1) = AnimationPolicyHelper.ApplyReducedMotionToggle(reducedMotion: true, currentForceSmooth: true);
        Assert.False(f1);
        Assert.True(r1);

        var (f2, r2) = AnimationPolicyHelper.ApplyForceSmoothToggle(forceSmooth: true, currentReducedMotion: true);
        Assert.True(f2);
        Assert.False(r2);

        // Normalisasi settings JSON jika keduanya sempat bernilai true
        var conflict = new AppSettings { ForceSmoothAnimations = true, ReducedMotion = true };
        AnimationPolicyHelper.Normalize(conflict);
        Assert.False(conflict.ForceSmoothAnimations);
        Assert.True(conflict.ReducedMotion);
    }
}
