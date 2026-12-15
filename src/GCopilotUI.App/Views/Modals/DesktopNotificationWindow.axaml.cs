using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using GCopilotUI.Core.Models;

namespace GCopilotUI.App.Views.Modals;

public partial class DesktopNotificationWindow : Window
{
    private readonly Action? _onActivate;
    private readonly DispatcherTimer _autoCloseTimer;

    public DesktopNotificationWindow()
    {
        InitializeComponent();
        _autoCloseTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5.5) };
    }

    public DesktopNotificationWindow(
        string title,
        string message,
        DesktopNotificationKind kind,
        Action onActivate)
    {
        InitializeComponent();
        _onActivate = onActivate;

        TitleBlock.Text = title;
        MessageBlock.Text = message;
        AccentBar.Background = new SolidColorBrush(Color.Parse(kind switch
        {
            DesktopNotificationKind.Completed => "#3fb950",
            DesktopNotificationKind.ApprovalRequired => "#d29922",
            DesktopNotificationKind.Error => "#f85149",
            _ => "#58a6ff"
        }));

        var timeout = kind == DesktopNotificationKind.ApprovalRequired
            ? TimeSpan.FromSeconds(8.5)
            : TimeSpan.FromSeconds(5.5);

        _autoCloseTimer = new DispatcherTimer { Interval = timeout };
        _autoCloseTimer.Tick += (_, _) =>
        {
            _autoCloseTimer.Stop();
            Close();
        };

        Opened += (_, _) =>
        {
            PositionBottomRight();
            _autoCloseTimer.Start();
        };
        Closed += (_, _) => _autoCloseTimer.Stop();
    }

    private void PositionBottomRight()
    {
        var screen = Screens?.Primary ?? Screens?.All.FirstOrDefault();
        if (screen is null)
        {
            return;
        }

        var workArea = screen.WorkingArea;
        var scale = screen.Scaling > 0 ? screen.Scaling : 1.0;
        var widthPx = (int)Math.Ceiling((Width > 0 ? Width : 360) * scale);
        var heightPx = (int)Math.Ceiling((Bounds.Height > 0 ? Bounds.Height : 96) * scale);
        var marginPx = (int)Math.Ceiling(16 * scale);

        Position = new PixelPoint(
            Math.Max(workArea.X, workArea.Right - widthPx - marginPx),
            Math.Max(workArea.Y, workArea.Bottom - heightPx - marginPx));
    }

    private void OnCardPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        _onActivate?.Invoke();
        Close();
    }

    private void OnDismissClick(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
        Close();
    }
}
