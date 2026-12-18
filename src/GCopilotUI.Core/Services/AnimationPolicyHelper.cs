using GCopilotUI.Core.Models;

namespace GCopilotUI.Core.Services;

// Menjaga mutual exclusivity antara ForceSmoothAnimations & ReducedMotion serta menentukan status efektif animasi UI
public static class AnimationPolicyHelper
{
    // Memastikan ForceSmoothAnimations dan ReducedMotion tidak pernah aktif bersamaan saat dimuat dari disk
    public static void Normalize(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.ReducedMotion && settings.ForceSmoothAnimations)
        {
            settings.ForceSmoothAnimations = false;
        }
    }

    // Menerapkan perubahan ForceSmoothAnimations secara mutually exclusive dengan ReducedMotion
    public static (bool ForceSmoothAnimations, bool ReducedMotion) ApplyForceSmoothToggle(bool forceSmooth, bool currentReducedMotion)
    {
        return forceSmooth ? (true, false) : (false, currentReducedMotion);
    }

    // Menerapkan perubahan ReducedMotion secara mutually exclusive dengan ForceSmoothAnimations
    public static (bool ForceSmoothAnimations, bool ReducedMotion) ApplyReducedMotionToggle(bool reducedMotion, bool currentForceSmooth)
    {
        return reducedMotion ? (false, true) : (currentForceSmooth, false);
    }

    // Menentukan apakah animasi UI native Avalonia harus dijalankan (mengabaikan Windows Animation effects Off saat ForceSmoothAnimations aktif)
    public static bool ShouldEnableAnimations(bool forceSmoothAnimations, bool reducedMotion, bool osAnimationsEnabled)
    {
        if (reducedMotion)
        {
            return false;
        }

        if (forceSmoothAnimations)
        {
            return true;
        }

        return osAnimationsEnabled;
    }
}
