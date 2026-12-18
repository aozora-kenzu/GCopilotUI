# GCopilotUI v1.0.7 Release Notes (2026-12-19)

Single-instance mutex, smooth animations, About modal, and safe rollback.

## Added
- Added per-folder portable single-instance enforcement (`SingleInstanceGuard` named mutex + cross-instance activation event) that focuses the running window with an in-app toast instead of OS dialogs and releases cleanly during **Update & Restart** (`--post-update`).
- Added persistent `ForceSmoothAnimations` (default `true`) and mutually exclusive `ReducedMotion` toggles in **Settings → General** (`AnimationPolicyHelper`) that apply immediately without restarting and keep Avalonia animations smooth even when Windows *Animation effects* are turned off.
- Added 3 offline unit tests in `SingleInstanceAndAnimationTests` plus backup/rollback coverage in `GitHubUpdateServiceTests` (`86` deterministic xUnit tests total).

## Changed
- Upgraded `AboutModal` to match the full GitHub Dark card layout with a version badge, tagline/stack, embedded **Application Update** card (manual check, startup toggle, **Update & Restart**), complete key-value metadata table (including `Version`, `License`, `Stack`, runtime `App Folder`, and `Data Folder` with quick Explorer buttons), and bottom `GitHub Profile` / `Telegram` action buttons.
- Hardened `GitHubUpdateService.BuildSelfReplaceScript` with `.bak` backup and automatic rollback if replacing `GCopilotUI.exe` fails, while keeping `data/` untouched.
- Standardized destructive sidebar and attachment remove/delete icons (`x`, `trash`) in `ChatView` to semantic GitHub Dark red (`#f85149`), and documented the explicit WinRT Toast Notification override in `AGENTS.md`.
