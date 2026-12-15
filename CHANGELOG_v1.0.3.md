# GCopilotUI v1.0.3 Release Notes (2026-12-15)

Portable desktop notifications, synthesized sound chimes, and taskbar flash.

## Added
- Added 100% portable desktop notifications (`DesktopNotificationWindow` + `WindowsNotificationService`) featuring frameless GitHub Dark corner popups (click to focus GCopilotUI), Win32 `FlashWindowEx` taskbar alerts, and in-memory 16-bit PCM WAV chimes (`NotificationSoundSynthesizer` via `PlaySoundW` `SND_MEMORY | SND_ASYNC`) for **Completed**, **Approval Required**, and **Error** events.
- Added `EnableDesktopNotifications`, `EnableNotificationSound`, and `NotifyOnlyWhenUnfocused` (default `true`: notify only when window is in background or minimized) in `AppSettings`, plus a **Notifications & Sound** card with a **Test Notification** button in **Settings → General**.
- Added 6 offline unit tests in `NotificationServiceTests` (`76` deterministic xUnit tests total).
