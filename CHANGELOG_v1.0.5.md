# GCopilotUI v1.0.5 Release Notes (2026-12-15)

Embedded custom WAV chime audio for native Windows desktop notifications.

## Changed
- Embedded custom 44.1 kHz 16-bit PCM `Assets/Sounds/notification.wav` as an `AvaloniaResource` inside `GCopilotUI.exe` and updated `WindowsNotificationService` to play it asynchronously from pinned memory via `PlaySoundW` (`SND_MEMORY | SND_ASYNC`), with automatic fallback to `NotificationSoundSynthesizer`.
