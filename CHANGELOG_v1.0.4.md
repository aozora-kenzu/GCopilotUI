# GCopilotUI v1.0.4 Release Notes (2026-12-15)

Native Windows notifications, collapsed projects by default, and self-update.

## Added
- Added automatic startup update checking (`AutoCheckUpdatesOnStartup`), a titlebar `Update vX.Y.Z` badge, and 1-click SHA-256 verified **Update & Restart** (`GitHubUpdateService.DownloadAndVerifyUpdateAsync` + `LaunchSelfReplaceUpdater`) in **Settings → General**.
- Added a **Collapse all projects** icon button (`chevrons-up.svg`) next to `+` in the sidebar **Projects** header.
- Added 3 offline unit tests in `GitHubUpdateServiceTests` (`79` deterministic xUnit tests total).

## Changed
- Switched desktop notifications to native Windows Notification Center (`Shell_NotifyIconW` `NIF_INFO` + `NOTIFYICON_VERSION_4`) with clean tray cleanup on exit, replacing the custom floating popup while retaining synthesized chimes and taskbar flashing.
- Changed sidebar project trees (`ProjectTreeGroupViewModel`) to start collapsed by default on launch (auto-expanding while searching or when explicitly clicked).
