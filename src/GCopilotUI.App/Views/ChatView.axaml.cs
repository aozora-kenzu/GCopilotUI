using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GCopilotUI.App.ViewModels;
using GCopilotUI.Core.Services;

namespace GCopilotUI.App.Views;

public partial class ChatView : UserControl
{
    private static readonly SolidColorBrush NormalBorderBrush = new(Color.Parse("#30363d"));
    private static readonly SolidColorBrush DragOverBorderBrush = new(Color.Parse("#58a6ff"));

    private ChatViewModel? _boundVm;
    private TopLevel? _attachedTopLevel;

    public ChatView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        AttachedToVisualTree += OnAttachedToVisualTree;
        DetachedFromVisualTree += OnDetachedFromVisualTree;

        // Pakai RoutingStrategies.Tunnel agar Enter mengirim pesan sebelum TextBox (AcceptsReturn=True) menyisipkan newline
        if (PromptInputBox is not null)
        {
            PromptInputBox.AddHandler(InputElement.KeyDownEvent, OnPromptKeyDown, RoutingStrategies.Tunnel);
        }

        if (ComposerDropCard is not null)
        {
            ComposerDropCard.AddHandler(DragDrop.DragOverEvent, OnComposerDragOver);
            ComposerDropCard.AddHandler(DragDrop.DragLeaveEvent, OnComposerDragLeave);
            ComposerDropCard.AddHandler(DragDrop.DropEvent, OnComposerDrop);
        }
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_boundVm is not null)
        {
            _boundVm.ScrollToBottomRequested -= OnScrollToBottomRequested;
        }

        _boundVm = DataContext as ChatViewModel;
        if (_boundVm is not null)
        {
            _boundVm.ScrollToBottomRequested += OnScrollToBottomRequested;
        }
    }

    private void OnScrollToBottomRequested()
    {
        Dispatcher.UIThread.Post(() =>
        {
            MessagesScroller?.ScrollToEnd();
        }, DispatcherPriority.Background);
    }

    private void OnPromptKeyDown(object? sender, KeyEventArgs e)
    {
        // Ctrl+V: jika clipboard berisi gambar (screenshot / copy image / file gambar), lampirkan otomatis ke composer
        if (e.Key == Key.V && e.KeyModifiers == KeyModifiers.Control)
        {
            if (_boundVm is not null && _boundVm.TryPasteImagesFromClipboard())
            {
                e.Handled = true;
            }
            return;
        }

        if (e.Key is not (Key.Enter or Key.Return))
        {
            return;
        }

        var hasShift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        var hasCtrlOrAlt = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Alt);
        if (hasCtrlOrAlt)
        {
            return;
        }

        // Shift+Enter: lanjutkan automatic list (1. -> 2. / - -> -) atau baris baru biasa
        if (hasShift)
        {
            if (PromptInputBox is not null &&
                ChatListHelper.TryContinueList(
                    PromptInputBox.Text,
                    PromptInputBox.CaretIndex,
                    out var updatedText,
                    out var updatedCaret))
            {
                e.Handled = true;
                PromptInputBox.Text = updatedText;
                PromptInputBox.CaretIndex = updatedCaret;
            }
            return;
        }

        // Enter tanpa Shift: langsung kirim pesan (atau pilih slash command teratas)
        if (_boundVm is { IsSlashPopupOpen: true } && _boundVm.FilteredSlashCommands.Count > 0)
        {
            e.Handled = true;
            _boundVm.ApplySlashCommandCommand.Execute(_boundVm.FilteredSlashCommands[0]);
            return;
        }

        e.Handled = true;
        if (_boundVm is { IsGenerating: false } && _boundVm.SendPromptCommand.CanExecute(null))
        {
            _boundVm.SendPromptCommand.Execute(null);
        }
    }

    private void OnRenameBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (_boundVm is null)
        {
            return;
        }

        if (e.Key is Key.Enter or Key.Return)
        {
            e.Handled = true;
            _boundVm.CommitRenameTitleCommand.Execute(null);
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            _boundVm.CancelRenameTitleCommand.Execute(null);
        }
    }

    private void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        DetachTopLevelPointerHandler();
        _attachedTopLevel = TopLevel.GetTopLevel(this);
        _attachedTopLevel?.AddHandler(
            InputElement.PointerPressedEvent,
            OnTopLevelPointerPressed,
            RoutingStrategies.Tunnel,
            handledEventsToo: true);
    }

    private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        DetachTopLevelPointerHandler();
    }

    private void DetachTopLevelPointerHandler()
    {
        if (_attachedTopLevel is not null)
        {
            _attachedTopLevel.RemoveHandler(InputElement.PointerPressedEvent, OnTopLevelPointerPressed);
            _attachedTopLevel = null;
        }
    }

    private void OnTopLevelPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_boundVm is not { HasAnyComposerPopoverOpen: true })
        {
            return;
        }

        if (e.Source is Visual sourceVisual && IsInsidePopoverOrToggle(sourceVisual))
        {
            return;
        }

        _boundVm.CloseComposerPopovers();
    }

    private bool IsInsidePopoverOrToggle(Visual sourceVisual)
    {
        foreach (var ancestor in sourceVisual.GetSelfAndVisualAncestors())
        {
            if (ReferenceEquals(ancestor, SlashPopupCard) ||
                ReferenceEquals(ancestor, ProjectMenuCard) ||
                ReferenceEquals(ancestor, AttachMenuCard) ||
                ReferenceEquals(ancestor, PermissionsMenuCard) ||
                ReferenceEquals(ancestor, UsagePopoverCard) ||
                ReferenceEquals(ancestor, InstructionsPopupCard) ||
                ReferenceEquals(ancestor, ProjectMenuToggleButton) ||
                ReferenceEquals(ancestor, AttachMenuToggleButton) ||
                ReferenceEquals(ancestor, PermissionsMenuToggleButton) ||
                ReferenceEquals(ancestor, UsagePopoverToggleButton) ||
                ReferenceEquals(ancestor, InstructionsToggleButton))
            {
                return true;
            }
        }

        return false;
    }

    private void OnComposerDragOver(object? sender, DragEventArgs e)
    {
        if (e.DataTransfer.Contains(DataFormat.File))
        {
            e.DragEffects = DragDropEffects.Copy;
            if (_boundVm is not null)
            {
                _boundVm.IsDragOver = true;
            }
            if (ComposerDropCard is not null)
            {
                ComposerDropCard.BorderBrush = DragOverBorderBrush;
            }
        }
        else
        {
            e.DragEffects = DragDropEffects.None;
        }

        e.Handled = true;
    }

    private void OnComposerDragLeave(object? sender, DragEventArgs e)
    {
        ResetDragVisualState();
    }

    private void OnComposerDrop(object? sender, DragEventArgs e)
    {
        ResetDragVisualState();

        if (_boundVm is null)
        {
            return;
        }

        var paths = e.DataTransfer.TryGetFiles()?
            .Select(static item => item.Path.LocalPath)
            .Where(static p => !string.IsNullOrWhiteSpace(p))
            .ToList();

        if (paths is { Count: > 0 })
        {
            _boundVm.AddAttachedPaths(paths);
        }

        e.Handled = true;
    }

    private void ResetDragVisualState()
    {
        if (_boundVm is not null)
        {
            _boundVm.IsDragOver = false;
        }
        if (ComposerDropCard is not null)
        {
            ComposerDropCard.BorderBrush = NormalBorderBrush;
        }
    }
}
