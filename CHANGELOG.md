# Changelog

All notable changes to **GCopilotUI** will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [1.0.7] - 2026-12-19
Single-instance mutex, smooth animations, About modal, and safe rollback.

### Added
- Added per-folder portable single-instance enforcement (`SingleInstanceGuard` named mutex + cross-instance activation event) that focuses the running window with an in-app toast instead of OS dialogs and releases cleanly during **Update & Restart** (`--post-update`).
- Added persistent `ForceSmoothAnimations` (default `true`) and mutually exclusive `ReducedMotion` toggles in **Settings → General** (`AnimationPolicyHelper`) that apply immediately without restarting and keep Avalonia animations smooth even when Windows *Animation effects* are turned off.
- Added 3 offline unit tests in `SingleInstanceAndAnimationTests` plus backup/rollback coverage in `GitHubUpdateServiceTests` (`86` deterministic xUnit tests total).

### Changed
- Upgraded `AboutModal` to match the full GitHub Dark card layout with a version badge, tagline/stack, embedded **Application Update** card (manual check, startup toggle, **Update & Restart**), complete key-value metadata table (including `Version`, `License`, `Stack`, runtime `App Folder`, and `Data Folder` with quick Explorer buttons), and bottom `GitHub Profile` / `Telegram` action buttons.
- Hardened `GitHubUpdateService.BuildSelfReplaceScript` with `.bak` backup and automatic rollback if replacing `GCopilotUI.exe` fails, while keeping `data/` untouched.
- Standardized destructive sidebar and attachment remove/delete icons (`x`, `trash`) in `ChatView` to semantic GitHub Dark red (`#f85149`), and documented the explicit WinRT Toast Notification override in `AGENTS.md`.

## [1.0.6] - 2026-12-17
Ctrl+V image paste, clickable Windows toasts, and outside-click menus.

### Added
- Added **Ctrl+V** clipboard image pasting (`WindowsClipboardImageService` + `ClipboardImageHelper`) supporting File Explorer image files (`CF_HDROP`), clipboard `PNG` payloads, and `CF_DIB`/`CF_DIBV5` screenshots saved atomically to `data/pasted-images/`, while allowing attachment-only prompts without mandatory text.
- Added 4 offline unit tests in `ClipboardImageHelperTests` plus `PastedImagesDirectory` coverage in `PortableStorageTests` (`83` deterministic xUnit tests total).

### Changed
- Migrated Windows desktop notifications in `WindowsNotificationService` from `Shell_NotifyIconW` balloons to WinRT Windows Toast Notifications (`CommunityToolkit.WinUI.Notifications` on `net10.0-windows10.0.19041.0`) displaying the `GCopilotUI` app logo (`data/appicon.png`) and bringing the window to the foreground when clicked, while retaining custom `notification.wav` chimes, taskbar flashing, and safe fallback.

### Fixed
- Fixed composer popovers (**Select Project**, **+ Add Context**, **Local Permissions**, **Usage**, **Slash Commands**, and **Instructions**) staying open until their toggle button was clicked again by propagating `HasAnyComposerPopoverOpen` change notifications and handling outside clicks across the full `TopLevel` window.

## [1.0.5] - 2026-12-15
Embedded custom WAV chime audio for native Windows desktop notifications.

### Changed
- Embedded custom 44.1 kHz 16-bit PCM `Assets/Sounds/notification.wav` as an `AvaloniaResource` inside `GCopilotUI.exe` and updated `WindowsNotificationService` to play it asynchronously from pinned memory via `PlaySoundW` (`SND_MEMORY | SND_ASYNC`), with automatic fallback to `NotificationSoundSynthesizer`.

## [1.0.4] - 2026-12-15
Native Windows notifications, collapsed projects by default, and self-update.

### Added
- Added automatic startup update checking (`AutoCheckUpdatesOnStartup`), a titlebar `Update vX.Y.Z` badge, and 1-click SHA-256 verified **Update & Restart** (`GitHubUpdateService.DownloadAndVerifyUpdateAsync` + `LaunchSelfReplaceUpdater`) in **Settings → General**.
- Added a **Collapse all projects** icon button (`chevrons-up.svg`) next to `+` in the sidebar **Projects** header.
- Added 3 offline unit tests in `GitHubUpdateServiceTests` (`79` deterministic xUnit tests total).

### Changed
- Switched desktop notifications to native Windows Notification Center (`Shell_NotifyIconW` `NIF_INFO` + `NOTIFYICON_VERSION_4`) with clean tray cleanup on exit, replacing the custom floating popup while retaining synthesized chimes and taskbar flashing.
- Changed sidebar project trees (`ProjectTreeGroupViewModel`) to start collapsed by default on launch (auto-expanding while searching or when explicitly clicked).

## [1.0.3] - 2026-12-15
Portable desktop notifications, synthesized sound chimes, and taskbar flash.

### Added
- Added 100% portable desktop notifications (`DesktopNotificationWindow` + `WindowsNotificationService`) featuring frameless GitHub Dark corner popups (click to focus GCopilotUI), Win32 `FlashWindowEx` taskbar alerts, and in-memory 16-bit PCM WAV chimes (`NotificationSoundSynthesizer` via `PlaySoundW` `SND_MEMORY | SND_ASYNC`) for **Completed**, **Approval Required**, and **Error** events.
- Added `EnableDesktopNotifications`, `EnableNotificationSound`, and `NotifyOnlyWhenUnfocused` (default `true`: notify only when window is in background or minimized) in `AppSettings`, plus a **Notifications & Sound** card with a **Test Notification** button in **Settings → General**.
- Added 6 offline unit tests in `NotificationServiceTests` (`76` deterministic xUnit tests total).

## [1.0.2] - 2026-12-15
Collapsible activity tree, live working spinner, and composer input polish.

### Added
- Added `ActivityTreeBuilder` for concise action classification (`Analyzed`, `Searched`, `Edited`, `Ran`), automatic tool-group summaries (`Explored files, ran commands`), and duration formatting (`Worked for ...`), plus `WorkedDurationSeconds` persistence in `SessionStoreService`.
- Added an animated rotating spinner (`Border.spin-ring`) during active Copilot turns and running tool steps, plus 7 new offline unit tests in `ActivityTreeBuilderTests` (`70` deterministic xUnit tests total).

### Changed
- Refactored `ChatMessageViewModel` (`DisplaySegments`) and `ChatView` so assistant narration renders in full Markdown outside the tree while consecutive tool calls collapse inline (`Explored files, ran commands ▸ N steps`) with expandable `INPUT`/`OUTPUT` details.
- Increased `PromptInputBox` padding (`Padding="10,8"`, `CornerRadius="6"`) so chat input text has comfortable breathing room from the focus border.

## [1.0.1] - 2026-12-15
Chronological assistant timeline and cleaner formatted tool call details.

### Added
- Added `ToolDetailsFormatter` to parse ACP `rawInput` and `rawOutput` payloads into clean multi-line summaries (shell commands, file paths, patches, unified diffs, error messages) while removing noisy JSON wrappers and deduplicating identical shell output.
- Added chronological `TimelineBlocks` (`Text` <-> `ToolCall`) inside `ChatMessageItem`, `ChatMessageViewModel`, and `ChatView` so assistant narration and tool executions render step-by-step in exact chronological order rather than merging into one paragraph.
- Added `SecretMasker`-sanitized `TimelineBlocks` persistence in `SessionStoreService`, scrollable labeled `INPUT` and `OUTPUT` panels inside tool `Details` cards, and 3 new offline unit tests in `ToolDetailsFormatterTests` (`63` deterministic xUnit tests total).

### Changed
- Updated `AcpProtocolParser` to format structured tool call payloads prior to truncation, and updated `ChatMessageViewModel` to preserve full backwards compatibility when loading legacy chat sessions without `TimelineBlocks`.

## [1.0.0] - 2026-12-14
Initial portable Windows release for terminal-free GitHub Copilot CLI via ACP.

### Added
- Portable single-file Windows desktop application (`win-x64`) built on `.NET 10` and `Avalonia UI 12.2.1` (zero WebView2 / Electron).
- Zed.dev-inspired dark desktop shell strictly using the **GitHub Dark** palette, embedded `IoskeleyMono` typography, 41 embedded Hugeicons SVGs (`SvgIcon`), custom frameless titlebar with quick workspace switcher and status badges, custom dark modals (zero OS `MessageBox`), in-app toast overlay, collapsible Live Logs drawer, and monitor-validated `data/window-state.json` persistence.
- Asynchronous **Startup Preflight Check** (`StartupPreflightService`) inspecting `copilot.exe` availability, authentication status (`OAuth`, `PAT`, `BYOK`), and PowerShell 7 (`pwsh`) on launch with `SetupChecklistModal` and a dismissible `Chat` status banner.
- Zero-terminal binary manager (`CopilotBinaryService`) detecting portable `data/bin/copilot.exe`, custom user paths, and system PATH/WinGet/npm installations, plus 1-click portable install/update from `github/copilot-cli` releases with `SHA256SUMS.txt` verification.
- Zero-terminal authentication (`CopilotAuthService`) supporting headless GitHub OAuth Device Flow (`DeviceLoginModal`), Fine-Grained PAT (`GH_TOKEN`), and BYOK provider configuration (`COPILOT_PROVIDER_*`).
- Full JSON-RPC 2.0 **Agent Client Protocol (ACP)** engine (`AcpClientService` & `AcpProtocolParser`) over `copilot --acp --stdio` (and optional TCP `--port` mode), supporting streaming chunks (`agent_message_chunk`, `agent_thought_chunk`), tool call cards, plan steps, dynamic `/` slash-command synchronization (`available_commands_update`), multimodal image attachments (`type: "image"`), `--add-dir` folder permissions, `session/cancel`, and interactive `session/request_permission` approvals.
- Clean tabless desktop shell focused on **Chat**, paired with a unified **Settings & Configuration** modal (`General`, `MCP & Tools`, `Runtime & Auth`) from the sidebar, a titlebar **Live Logs** drawer toggle, an Antigravity-style collapsible sidebar (`Ctrl+B`) separating **Projects** from standalone **Chats**, an inline **Project Selector** with Git branch, Explorer, and **Open terminal here** actions, a tunnel-handled 1-line auto-grow composer (`Enter` send / `Shift+Enter` newline with Automatic Lists / Auto-Numbering), floating popovers for `+` attachments, **Local Permissions**, and VS Code-style **Credits & Usage** (hybrid real-time quota via `gh auth token` → `copilot_internal/user` with `Copilot Free` SKU support and automatic `/usage` fallback), plus locally cached GitHub profile avatars for `YOU` and non-blocking icon-only tooltips.
- Deterministic `GCopilotUI.Core.Tests` xUnit suite (60 offline tests) and automated CI / GitHub Release workflows (`ci.yml`, `release.yml`, `build.bat`, `scripts/publish.ps1`).

### Security
- Encrypted all stored Fine-Grained PAT (`GH_TOKEN`) and BYOK (`COPILOT_PROVIDER_*`) credentials locally at rest in `data/secrets.dat` using **Windows DPAPI (`CurrentUser` scope)** via `DpapiSecretStore`, with zero Windows Registry or `%AppData%` storage.
- Injected secrets exclusively via child-process environment variables (`COPILOT_HOME` isolation and `COPILOT_AUTO_UPDATE=false`), never via CLI arguments or `settings.json`.
- Enforced automatic token/secret redaction via `SecretMasker` across the UI Live Logs drawer, ACP `stderr` capture, and daily `data/logs/` files, alongside a default **Ask Every Time** tool approval policy and `SHA256SUMS.txt` binary verification.
