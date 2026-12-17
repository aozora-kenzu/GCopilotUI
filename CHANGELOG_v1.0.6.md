# GCopilotUI v1.0.6 Release Notes (2026-12-17)

Ctrl+V image paste, clickable Windows toasts, and outside-click menus.

## Added
- Added **Ctrl+V** clipboard image pasting (`WindowsClipboardImageService` + `ClipboardImageHelper`) supporting File Explorer image files (`CF_HDROP`), clipboard `PNG` payloads, and `CF_DIB`/`CF_DIBV5` screenshots saved atomically to `data/pasted-images/`, while allowing attachment-only prompts without mandatory text.
- Added 4 offline unit tests in `ClipboardImageHelperTests` plus `PastedImagesDirectory` coverage in `PortableStorageTests` (`83` deterministic xUnit tests total).

## Changed
- Migrated Windows desktop notifications in `WindowsNotificationService` from `Shell_NotifyIconW` balloons to WinRT Windows Toast Notifications (`CommunityToolkit.WinUI.Notifications` on `net10.0-windows10.0.19041.0`) displaying the `GCopilotUI` app logo (`data/appicon.png`) and bringing the window to the foreground when clicked, while retaining custom `notification.wav` chimes, taskbar flashing, and safe fallback.

## Fixed
- Fixed composer popovers (**Select Project**, **+ Add Context**, **Local Permissions**, **Usage**, **Slash Commands**, and **Instructions**) staying open until their toggle button was clicked again by propagating `HasAnyComposerPopoverOpen` change notifications and handling outside clicks across the full `TopLevel` window.
