using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Threading;
using GCopilotUI.App.Views.Modals;
using GCopilotUI.Core.Models;

namespace GCopilotUI.App.Services;

// Mengelola suara notifikasi WAV in-memory, FlashWindowEx taskbar, dan popup desktop GitHub Dark secara 100% portable
public sealed class WindowsNotificationService
{
    private const uint SndAsync = 0x0001;
    private const uint SndNoDefault = 0x0002;
    private const uint SndMemory = 0x0004;
    private const uint FlashwAll = 3;
    private const uint FlashwTimerNoFg = 12;

    private static readonly ConcurrentDictionary<DesktopNotificationKind, IntPtr> SoundBuffers = new();
    private DesktopNotificationWindow? _activePopup;

    [StructLayout(LayoutKind.Sequential)]
    private struct FLASHWINFO
    {
        public uint cbSize;
        public IntPtr hwnd;
        public uint dwFlags;
        public uint uCount;
        public uint dwTimeout;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FlashWindowEx(ref FLASHWINFO pwfi);

    [DllImport("winmm.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PlaySoundW(IntPtr pszSound, IntPtr hmod, uint fdwSound);

    public void Notify(
        Window owner,
        AppSettings settings,
        string title,
        string message,
        DesktopNotificationKind kind,
        bool forceTest = false)
    {
        Dispatcher.UIThread.Post(() =>
        {
            var isForeground = IsWindowForeground(owner);
            if (!NotificationPolicyEvaluator.ShouldDispatch(settings, isForeground, forceTest))
            {
                return;
            }

            if (NotificationPolicyEvaluator.ShouldPlaySound(settings, isForeground, forceTest))
            {
                PlayKindSound(kind);
            }

            if (!isForeground)
            {
                FlashTaskbar(owner);
            }

            if (!isForeground || forceTest)
            {
                ShowDesktopPopup(owner, title, message, kind);
            }
        });
    }

    public void CloseActivePopup()
    {
        if (_activePopup is not null)
        {
            try
            {
                _activePopup.Close();
            }
            catch
            {
                // Abaikan jika jendela popup sudah tertutup
            }
            _activePopup = null;
        }
    }

    private static bool IsWindowForeground(Window owner)
    {
        if (owner.WindowState == WindowState.Minimized || !owner.IsVisible)
        {
            return false;
        }

        var hwnd = owner.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (hwnd != IntPtr.Zero)
        {
            return GetForegroundWindow() == hwnd;
        }

        return owner.IsActive;
    }

    private static void FlashTaskbar(Window owner)
    {
        try
        {
            var hwnd = owner.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (hwnd == IntPtr.Zero)
            {
                return;
            }

            var info = new FLASHWINFO
            {
                cbSize = (uint)Marshal.SizeOf<FLASHWINFO>(),
                hwnd = hwnd,
                dwFlags = FlashwAll | FlashwTimerNoFg,
                uCount = 4,
                dwTimeout = 0
            };
            FlashWindowEx(ref info);
        }
        catch
        {
            // Abaikan error Win32 non-kritis
        }
    }

    private static void PlayKindSound(DesktopNotificationKind kind)
    {
        try
        {
            var ptr = SoundBuffers.GetOrAdd(kind, static k =>
            {
                var wav = NotificationSoundSynthesizer.GenerateWav(k);
                var handle = GCHandle.Alloc(wav, GCHandleType.Pinned);
                return handle.AddrOfPinnedObject();
            });

            if (ptr != IntPtr.Zero)
            {
                PlaySoundW(ptr, IntPtr.Zero, SndMemory | SndAsync | SndNoDefault);
            }
        }
        catch
        {
            // Abaikan jika host tidak memiliki audio output device
        }
    }

    private void ShowDesktopPopup(Window owner, string title, string message, DesktopNotificationKind kind)
    {
        CloseActivePopup();

        var popup = new DesktopNotificationWindow(title, message, kind, () =>
        {
            if (owner.WindowState == WindowState.Minimized)
            {
                owner.WindowState = WindowState.Normal;
            }
            owner.Activate();
            owner.Focus();
        });

        _activePopup = popup;
        popup.Closed += (_, _) =>
        {
            if (ReferenceEquals(_activePopup, popup))
            {
                _activePopup = null;
            }
        };
        popup.Show();
    }
}
