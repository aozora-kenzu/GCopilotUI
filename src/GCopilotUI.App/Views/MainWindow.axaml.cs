using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using GCopilotUI.App.Services;
using GCopilotUI.App.ViewModels;
using GCopilotUI.Core.Models;
using GCopilotUI.Core.Services;

namespace GCopilotUI.App.Views;

public partial class MainWindow : Window
{
    private readonly MainWindowViewModel _vm = null!;
    private readonly PortableStorageService _storage = null!;
    private readonly WindowsNotificationService? _desktopNotifications;
    private PixelPoint _lastNormalPosition;
    private Size _lastNormalSize = new(1320, 840);
    private bool _restoreMaximizedOnOpen;
    private bool _isShuttingDown;

    public MainWindow()
    {
        InitializeComponent();
    }

    public MainWindow(MainWindowViewModel viewModel, PortableStorageService storage)
    {
        InitializeComponent();

        _vm = viewModel;
        _storage = storage;
        _desktopNotifications = new WindowsNotificationService(storage.DataDirectory);
        _desktopNotifications.Register(BringWindowToFront);
        DataContext = _vm;

        WirePlatformDelegates();
        ApplySavedWindowState();
        ApplyAnimationPreferences(_vm.CurrentSettings.ForceSmoothAnimations, _vm.CurrentSettings.ReducedMotion);

        PropertyChanged += OnWindowPropertyChanged;
        PositionChanged += OnWindowPositionChanged;
        Opened += OnWindowOpened;
        Closing += OnWindowClosing;
        KeyDown += OnWindowKeyDown;
    }

    private void WirePlatformDelegates()
    {
        _vm.CopyToClipboardAsync = async text =>
        {
            if (Clipboard is not null)
            {
                await Clipboard.SetTextAsync(text);
            }
        };

        _vm.PickFolderDialogAsync = async () =>
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "Select Workspace Folder",
                AllowMultiple = false
            });

            return folders.FirstOrDefault()?.Path.LocalPath;
        };

        _vm.BrowseExeDialogAsync = async () =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Select GitHub Copilot CLI Executable",
                AllowMultiple = false,
                FileTypeFilter =
                [
                    new FilePickerFileType("Executable (*.exe, *.cmd, *.bat)") { Patterns = ["*.exe", "*.cmd", "*.bat"] },
                    FilePickerFileTypes.All
                ]
            });

            return files.FirstOrDefault()?.Path.LocalPath;
        };

        _vm.PickContextFilesDialogAsync = async () =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Attach Context Files",
                AllowMultiple = true,
                FileTypeFilter = [FilePickerFileTypes.All]
            });

            return files
                .Select(static f => f.Path.LocalPath)
                .Where(static p => !string.IsNullOrWhiteSpace(p))
                .ToList();
        };

        _vm.PickImageFilesDialogAsync = async () =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Attach Images",
                AllowMultiple = true,
                FileTypeFilter =
                [
                    new FilePickerFileType("Images (*.png, *.jpg, *.jpeg, *.webp, *.gif, *.bmp)")
                    {
                        Patterns = ["*.png", "*.jpg", "*.jpeg", "*.webp", "*.gif", "*.bmp"]
                    },
                    FilePickerFileTypes.All
                ]
            });

            return files
                .Select(static f => f.Path.LocalPath)
                .Where(static p => !string.IsNullOrWhiteSpace(p))
                .ToList();
        };

        _vm.SaveTextFileDialogAsync = async (defaultName, filterLabel, content) =>
        {
            var ext = Path.GetExtension(defaultName).TrimStart('.');
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export Conversation",
                SuggestedFileName = defaultName,
                FileTypeChoices =
                [
                    new FilePickerFileType(filterLabel) { Patterns = [string.IsNullOrWhiteSpace(ext) ? "*.*" : $"*.{ext}"] },
                    FilePickerFileTypes.All
                ]
            });

            if (file is null)
            {
                return null;
            }

            await using var stream = await file.OpenWriteAsync();
            await using var writer = new StreamWriter(stream);
            await writer.WriteAsync(content);
            return file.Path.LocalPath;
        };

        _vm.NotifyDesktop = (title, message, kind, forceTest) =>
            _desktopNotifications?.Notify(this, _vm.CurrentSettings, title, message, kind, forceTest);
        _vm.PasteClipboardImages = () =>
            WindowsClipboardImageService.TryExtractImages(_storage.PastedImagesDirectory);
        _vm.ApplyAnimationPreferences = ApplyAnimationPreferences;
        _vm.RequestWindowClose = Close;
    }

    private void ApplySavedWindowState()
    {
        var saved = _storage.LoadWindowState();

        var width = Math.Clamp(saved.Width, MinWidth, 3840);
        var height = Math.Clamp(saved.Height, MinHeight, 2160);
        Width = width;
        Height = height;
        _lastNormalSize = new Size(width, height);

        if (saved.X.HasValue && saved.Y.HasValue && TryClampPositionToScreen(saved.X.Value, saved.Y.Value, out var clampedPos))
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = clampedPos;
            _lastNormalPosition = clampedPos;
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        if (saved.IsMaximized)
        {
            _restoreMaximizedOnOpen = true;
            WindowState = WindowState.Maximized;
            _vm.IsMaximized = true;
        }
    }

    private bool TryClampPositionToScreen(int x, int y, out PixelPoint clamped)
    {
        try
        {
            var screens = Screens?.All;
            if (screens is null || screens.Count == 0)
            {
                if (x > -2000 && y >= 0)
                {
                    clamped = new PixelPoint(x, y);
                    return true;
                }

                clamped = default;
                return false;
            }

            // Validasi dan clamp posisi ke WorkingArea monitor aktif agar titlebar custom tidak terpotong tepi atas
            var anchor = new PixelPoint(x + 80, y + 40);
            var targetScreen = screens.FirstOrDefault(s => s.WorkingArea.Contains(anchor));
            if (targetScreen is null)
            {
                clamped = default;
                return false;
            }

            var area = targetScreen.WorkingArea;
            var maxX = Math.Max(area.X, area.Right - 220);
            var maxY = Math.Max(area.Y, area.Bottom - 120);
            clamped = new PixelPoint(Math.Clamp(x, area.X, maxX), Math.Clamp(y, area.Y, maxY));
            return true;
        }
        catch
        {
            if (x > -2000 && y >= 0)
            {
                clamped = new PixelPoint(x, y);
                return true;
            }

            clamped = default;
            return false;
        }
    }

    private async void OnWindowOpened(object? sender, EventArgs e)
    {
        try
        {
            if (_restoreMaximizedOnOpen && WindowState != WindowState.Maximized)
            {
                WindowState = WindowState.Maximized;
                _vm.IsMaximized = true;
            }

            await _vm.InitializeAsync();
        }
        catch
        {
            // Abaikan error tak terduga saat inisialisasi agar proses UI tidak crash
        }
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == WindowStateProperty)
        {
            _vm.IsMaximized = WindowState == WindowState.Maximized;
        }
        else if ((e.Property == ClientSizeProperty || e.Property == WidthProperty || e.Property == HeightProperty) &&
                 WindowState == WindowState.Normal &&
                 Width >= MinWidth && Height >= MinHeight)
        {
            _lastNormalSize = new Size(Width, Height);
        }
    }

    private void OnWindowPositionChanged(object? sender, PixelPointEventArgs e)
    {
        if (WindowState == WindowState.Normal && !_isShuttingDown)
        {
            var clampedX = e.Point.X;
            var clampedY = Math.Max(0, e.Point.Y);
            if (TryClampPositionToScreen(e.Point.X, e.Point.Y, out var validPos))
            {
                _lastNormalPosition = validPos;
            }
            else
            {
                _lastNormalPosition = new PixelPoint(clampedX, clampedY);
            }
        }
    }

    private async void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_isShuttingDown)
        {
            return;
        }

        try
        {
            SaveCurrentWindowState();
        }
        catch
        {
            // Gagal menyimpan state window tidak boleh mencegah aplikasi menutup
        }

        _desktopNotifications?.Dispose();
        e.Cancel = true;
        _isShuttingDown = true;

        try
        {
            await _vm.ShutdownAsync().WaitAsync(TimeSpan.FromSeconds(3));
        }
        catch
        {
            // Timeout: pastikan proses anak Copilot CLI tidak tertinggal
            try { _vm.KillEngineImmediate(); } catch { }
        }

        Close();
    }

    private void SaveCurrentWindowState()
    {
        var currentY = WindowState == WindowState.Normal ? Math.Max(0, Position.Y) : Math.Max(0, _lastNormalPosition.Y);
        var currentX = WindowState == WindowState.Normal ? Position.X : _lastNormalPosition.X;

        var state = new WindowStateData
        {
            Width = WindowState == WindowState.Normal ? Width : _lastNormalSize.Width,
            Height = WindowState == WindowState.Normal ? Height : _lastNormalSize.Height,
            X = currentX,
            Y = currentY,
            IsMaximized = WindowState == WindowState.Maximized
        };

        _storage.SaveWindowState(state);
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.B && e.KeyModifiers.HasFlag(KeyModifiers.Control) && !_vm.HasAnyModalOpen)
        {
            _vm.Chat.ToggleSidebarCommand.Execute(null);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape)
        {
            if (_vm.HasAnyModalOpen)
            {
                _vm.CloseAllModalsCommand.Execute(null);
                e.Handled = true;
            }
            else if (_vm.Chat.HasAnyComposerPopoverOpen)
            {
                _vm.Chat.CloseComposerPopovers();
                e.Handled = true;
            }
        }
    }

    private void OnTitleBarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        // Jangan seret jendela saat klik terjadi pada kontrol interaktif di titlebar
        if (e.Source is Visual sourceVisual &&
            sourceVisual.GetSelfAndVisualAncestors().Any(static v => v is Button or ComboBox or TextBox))
        {
            return;
        }

        if (e.ClickCount == 2)
        {
            ToggleMaximizeRestore();
        }
        else
        {
            BeginMoveDrag(e);
        }
    }

    private void OnMinimizeClick(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximizeRestoreClick(object? sender, RoutedEventArgs e) => ToggleMaximizeRestore();

    private void ToggleMaximizeRestore()
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    public void OnSecondInstanceActivated()
    {
        BringWindowToFront();
        _vm?.ShowToast("Already Running", "GCopilotUI is already running in this portable folder.", ToastKind.Info);
    }

    private void ApplyAnimationPreferences(bool forceSmoothAnimations, bool reducedMotion)
    {
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            var osAnimationsEnabled = QueryWindowsAnimationsEnabled();
            var shouldAnimate = AnimationPolicyHelper.ShouldEnableAnimations(
                forceSmoothAnimations,
                reducedMotion,
                osAnimationsEnabled);
            Classes.Set("reduced-motion", !shouldAnimate);
        });
    }

    private static bool QueryWindowsAnimationsEnabled()
    {
        try
        {
            const uint spiGetClientAreaAnimation = 0x1042;
            if (SystemParametersInfoW(spiGetClientAreaAnimation, 0, out var enabled, 0))
            {
                return enabled;
            }
        }
        catch
        {
            // Fallback aman bila API Win32 tidak tersedia
        }

        return true;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfoW(uint uiAction, uint uiParam, [MarshalAs(UnmanagedType.Bool)] out bool pvParam, uint fWinIni);

    private void BringWindowToFront()
    {
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (_isShuttingDown)
            {
                return;
            }

            if (!IsVisible)
            {
                Show();
            }

            WindowsNotificationService.ForceBringToForeground(this);
        });
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}
