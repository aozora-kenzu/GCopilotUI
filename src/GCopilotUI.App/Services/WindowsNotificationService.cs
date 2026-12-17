using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;
using CommunityToolkit.WinUI.Notifications;
using GCopilotUI.Core.Models;

namespace GCopilotUI.App.Services;

// Mengirim Windows Toast Notification (Notification Center via CommunityToolkit.WinUI.Notifications dengan logo aplikasi & klik-untuk-fokus),
// disertai audio WAV in-memory (PlaySoundW) dan FlashWindowEx taskbar. Bila toast gagal di lingkungan Windows terbatas, fallback aman ke suara & flash.
public sealed class WindowsNotificationService : IDisposable
{
    private const uint SndAsync = 0x0001;
    private const uint SndNoDefault = 0x0002;
    private const uint SndMemory = 0x0004;

    private const uint FlashwAll = 3;
    private const uint FlashwTimerNoFg = 12;

    private const int SwRestore = 9;

    private static readonly ConcurrentDictionary<DesktopNotificationKind, IntPtr> SoundBuffers = new();
    private static readonly Lazy<IntPtr> CustomNotificationWavPtr = new(LoadCustomNotificationWavPointer);

    private readonly string _dataDirectory;
    private Action? _onActivated;
    private string? _logoFilePath;
    private bool _toastRegistered;
    private bool _toastAvailable;
    private bool _disposed;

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
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FlashWindowEx(ref FLASHWINFO pwfi);

    [DllImport("winmm.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PlaySoundW(IntPtr pszSound, IntPtr hmod, uint fdwSound);

    public WindowsNotificationService(string dataDirectory)
    {
        _dataDirectory = dataDirectory ?? throw new ArgumentNullException(nameof(dataDirectory));
    }

    public bool IsToastAvailable => _toastAvailable;

    public void Register(Action onActivated)
    {
        if (_disposed || _toastRegistered)
        {
            return;
        }

        _onActivated = onActivated;
        _logoFilePath = EnsureToastLogoFile();

        try
        {
            ToastNotificationManagerCompat.OnActivated += OnToastActivated;
            _toastRegistered = true;
            _toastAvailable = true;
        }
        catch
        {
            // Fallback senyap ke audio chime & taskbar flash bila WinRT toast tidak tersedia
            _toastAvailable = false;
        }
    }

    public void Notify(
        Window owner,
        AppSettings settings,
        string title,
        string message,
        DesktopNotificationKind kind,
        bool forceTest = false)
    {
        if (_disposed)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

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
                ShowWindowsToast(title, message, kind, forceTest);
            }
        });
    }

    public static void ForceBringToForeground(Window owner)
    {
        try
        {
            var hwnd = owner.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (hwnd != IntPtr.Zero)
            {
                if (IsIconic(hwnd))
                {
                    ShowWindow(hwnd, SwRestore);
                }

                SetForegroundWindow(hwnd);
            }

            if (owner.WindowState == WindowState.Minimized)
            {
                owner.WindowState = WindowState.Normal;
            }

            owner.Activate();

            // Jika Windows foreground lock menahan SetForegroundWindow, angkat sesaat lewat Topmost tanpa mengunci permanen
            if (hwnd != IntPtr.Zero && GetForegroundWindow() != hwnd)
            {
                var prevTopmost = owner.Topmost;
                owner.Topmost = true;
                owner.Activate();
                owner.Topmost = prevTopmost;
                SetForegroundWindow(hwnd);
            }

            owner.Focus();
        }
        catch
        {
            // Abaikan error Win32 non-kritis saat mengangkat jendela
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _onActivated = null;

        if (_toastRegistered)
        {
            try
            {
                ToastNotificationManagerCompat.OnActivated -= OnToastActivated;
            }
            catch
            {
                // Abaikan error cleanup saat shutdown
            }
            _toastRegistered = false;
        }
    }

    private void OnToastActivated(ToastNotificationActivatedEventArgsCompat e)
    {
        if (_disposed)
        {
            return;
        }

        _onActivated?.Invoke();
    }

    private void ShowWindowsToast(string title, string message, DesktopNotificationKind kind, bool forceTest)
    {
        if (!_toastAvailable)
        {
            return;
        }

        try
        {
            var safeTitle = NormalizeToastText(title, "GCopilotUI", 120);
            var safeBody = NormalizeToastText(message, "Click to open GCopilotUI.", 320);

            var builder = new ToastContentBuilder()
                .AddArgument("action", "focus")
                .AddArgument("kind", kind.ToString())
                .AddText(safeTitle)
                .AddText(safeBody)
                // Audio toast disenyapkan karena GCopilotUI sudah memutar custom WAV chime sendiri via PlaySoundW
                .AddAudio(new Uri("ms-winsoundevent:Notification.Default"), silent: true);

            if (string.IsNullOrWhiteSpace(_logoFilePath) || !File.Exists(_logoFilePath))
            {
                _logoFilePath = EnsureToastLogoFile();
            }

            if (!string.IsNullOrWhiteSpace(_logoFilePath) && File.Exists(_logoFilePath))
            {
                builder.AddAppLogoOverride(new Uri(_logoFilePath), ToastGenericAppLogoCrop.Default);
            }

            builder.Show(toast =>
            {
                toast.Tag = forceTest ? "gcopilot-test" : $"gcopilot-{kind}";
                toast.Group = "GCopilotUI";
            });
        }
        catch
        {
            // Bila WinRT toast gagal di host tertentu, matikan toast agar sesi tetap stabil dengan suara & taskbar flash
            _toastAvailable = false;
        }
    }

    private string? EnsureToastLogoFile()
    {
        try
        {
            var logoPath = Path.Combine(_dataDirectory, "appicon.png");
            if (File.Exists(logoPath) && new FileInfo(logoPath).Length > 0)
            {
                return logoPath;
            }

            var uri = new Uri("avares://GCopilotUI/Assets/appicon.png");
            if (!AssetLoader.Exists(uri))
            {
                return null;
            }

            Directory.CreateDirectory(_dataDirectory);
            using var src = AssetLoader.Open(uri);
            using var dst = File.Create(logoPath);
            src.CopyTo(dst);
            return logoPath;
        }
        catch
        {
            return null;
        }
    }

    private static string NormalizeToastText(string? value, string fallback, int maxLen)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        var clean = value.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return clean.Length <= maxLen ? clean : clean[..(maxLen - 3)] + "...";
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
            var ptr = CustomNotificationWavPtr.Value;
            if (ptr == IntPtr.Zero)
            {
                ptr = SoundBuffers.GetOrAdd(kind, static k =>
                {
                    var wav = NotificationSoundSynthesizer.GenerateWav(k);
                    var handle = GCHandle.Alloc(wav, GCHandleType.Pinned);
                    return handle.AddrOfPinnedObject();
                });
            }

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

    private static IntPtr LoadCustomNotificationWavPointer()
    {
        try
        {
            var uri = new Uri("avares://GCopilotUI/Assets/Sounds/notification.wav");
            if (!AssetLoader.Exists(uri))
            {
                return IntPtr.Zero;
            }

            using var stream = AssetLoader.Open(uri);
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            var wavBytes = ms.ToArray();
            if (wavBytes.Length < 44)
            {
                return IntPtr.Zero;
            }

            var handle = GCHandle.Alloc(wavBytes, GCHandleType.Pinned);
            return handle.AddrOfPinnedObject();
        }
        catch
        {
            return IntPtr.Zero;
        }
    }
}
