<div align="center">

<img src="src/GCopilotUI.App/Assets/appicon.png" alt="GCopilotUI Logo" width="96" height="96" />

<h1>GCopilotUI v1 (v1.0.8)</h1>

<p><strong>Portable Windows Desktop GUI for GitHub Copilot CLI via Agent Client Protocol (ACP)</strong><br />
Built with <strong>.NET 10</strong> + <strong>Avalonia UI 12</strong> &middot; Zero Edge / WebView2 Overhead &middot; Styled with Zed.dev Layout, GitHub Dark Palette &amp; Ioskeley Mono</p>

<p>
  <a href="https://github.com/aozora-kenzu/GCopilotUI/actions/workflows/ci.yml"><img src="https://badges.botsec.dev/github/actions/workflow/status/aozora-kenzu/GCopilotUI/ci.yml?logo=githubactions&amp;logoColor=white" alt="CI" /></a>
  <a href="https://github.com/aozora-kenzu/GCopilotUI/actions/workflows/release.yml"><img src="https://badges.botsec.dev/github/actions/workflow/status/aozora-kenzu/GCopilotUI/release.yml?logo=githubactions&amp;label=release&amp;logoColor=white" alt="Release build" /></a>
  <a href="https://github.com/aozora-kenzu/GCopilotUI/releases"><img src="https://badges.botsec.dev/github/v/release/aozora-kenzu/GCopilotUI?logo=github&amp;logoColor=white" alt="Release" /></a>
  <a href="https://github.com/aozora-kenzu/GCopilotUI/commits/main"><img src="https://badges.botsec.dev/github/last-commit/aozora-kenzu/GCopilotUI?logo=github&amp;logoColor=white" alt="Last commit" /></a>
</p>

<p>
  <a href="LICENSE"><img src="https://badges.botsec.dev/github/license/aozora-kenzu/GCopilotUI?logo=github&amp;logoColor=white" alt="License" /></a>
  <a href="https://github.com/aozora-kenzu/GCopilotUI/releases"><img src="https://badges.botsec.dev/github/downloads/aozora-kenzu/GCopilotUI/total?logo=github&amp;logoColor=white" alt="Total downloads" /></a>
  <img src="https://badges.botsec.dev/badge/Windows-10%2F11-0078D4" alt="Windows 10/11" />
  <img src="https://badges.botsec.dev/badge/.NET-10-512BD4?logo=dotnet&amp;logoColor=white" alt=".NET 10" />
  <img src="https://badges.botsec.dev/badge/Avalonia-12.2-3fb950?logo=avaloniaui&amp;logoColor=white" alt="Avalonia 12.2" />
</p>

<p>
  <a href="https://t.me/AozoraKZ"><img src="https://badges.botsec.dev/badge/Telegram-2CA5E0?logo=telegram&amp;logoColor=white" alt="Telegram" /></a>
  <a href="mailto:aozora@botsec.dev"><img src="https://badges.botsec.dev/badge/Email-D14836?logo=gmail&amp;logoColor=white" alt="Email" /></a>
  <a href="https://botsec.dev"><img src="https://badges.botsec.dev/badge/Website-58a6ff?logo=googlechrome&amp;logoColor=white" alt="Website" /></a>
</p>

<br />

<img src="docs/screenshots/chat.png" alt="GCopilotUI v1 Main Chat Workspace" width="900" />

</div>

---

## Overview

**GCopilotUI v1** is a fast, 100% portable Windows desktop GUI for running, configuring, and managing **GitHub Copilot CLI** without opening a terminal. Built natively on **.NET 10** and **Avalonia UI 12** (zero WebView2 / Electron overhead), it communicates directly with `copilot --acp --stdio` (and optional TCP `--port` mode) over the official **Agent Client Protocol (ACP)** inside a Zed-inspired **GitHub Dark** workspace.

On every launch, **StartupPreflightService** asynchronously inspects your local `copilot.exe` binary, authentication state (OAuth in isolated `COPILOT_HOME`, Fine-Grained PAT, or BYOK), and PowerShell 7 (`pwsh`) availability — surfacing a one-click guided setup modal whenever prerequisites are missing. All settings, portable binaries, sessions, pasted images, logs, and **Windows DPAPI** (`CurrentUser` scope) encrypted secrets live strictly inside `data/` alongside `GCopilotUI.exe` — zero installer required.

---

## Screenshots

| Chat Workspace (`Chat`) | Startup Preflight (`SetupChecklistModal`) |
| :---: | :---: |
| <img src="docs/screenshots/chat.png" alt="Chat Workspace" /> | <img src="docs/screenshots/startup-preflight.png" alt="Startup Preflight Modal" /> |
| **Local Permissions (`Request Review / Auto / Turbo`)** | **Settings Modal — General (`General`)** |
| <img src="docs/screenshots/local-permissions.png" alt="Local Permissions Popover" /> | <img src="docs/screenshots/settings.png" alt="Settings Modal General" /> |
| **Settings Modal — MCP & Tools (`MCP & Tools`)** | **Settings Modal — Runtime & Auth (`Runtime & Auth`)** |
| <img src="docs/screenshots/mcp-tools.png" alt="Settings Modal MCP & Tools" /> | <img src="docs/screenshots/runtime-auth.png" alt="Settings Modal Runtime & Auth" /> |
| **Collapsible Live Logs (`Live Logs`)** | |
| <img src="docs/screenshots/live-logs.png" alt="Collapsible Live Logs Drawer" /> | |

---

## Highlights

- **Automatic Startup Preflight & Guided Setup**
  `StartupPreflightService` checks `copilot.exe` availability, active authentication (`OAuth`, `PAT`, `BYOK`), and PowerShell 7 (`pwsh`) on startup without blocking the UI. Missing or unauthenticated setups open `SetupChecklistModal` with 1-click actions (and a persistent dismissible banner in `Chat`).
- **Zero-Terminal Binary Manager (`SHA256SUMS.txt` Verified)**
  Detects portable `data/bin/copilot.exe`, user-specified custom paths, or system PATH/WinGet/npm binaries. One-click **Install / Update Portable CLI** fetches the latest `github/copilot-cli` (`copilot-win32-x64.zip`) release, verifies its SHA-256 hash against `SHA256SUMS.txt`, extracts cleanly, and enforces `COPILOT_HOME` + `COPILOT_AUTO_UPDATE=false`.
- **Zero-Terminal Authentication & DPAPI Secret Vault**
  Supports headless **GitHub OAuth Device Flow** (`copilot login --device-code` with `DeviceLoginModal`), **Fine-Grained PAT** (`GH_TOKEN`), and **BYOK Providers** (`COPILOT_PROVIDER_*`). Secrets are encrypted locally via **Windows DPAPI (`CurrentUser` scope)** (`DpapiSecretStore`), injected solely via child-process environment variables, and automatically redacted by `SecretMasker`.
- **Full ACP Streaming, Local Permissions & Usage Card**
  Handles JSON-RPC 2.0 NDJSON streams (`agent_message_chunk`, `agent_thought_chunk`, `tool_call`, `tool_call_update`, `plan`, `available_commands_update`) with live `/` slash-command autocomplete, Markdown code-block copying, a composer **Local Permissions** dropdown (`Request Review` / `Auto` / `Turbo` with `From settings` indicator), and a VS Code-style **Credits & Usage** popover fed by `/usage`.
- **Antigravity Split Sidebar, Project Selector & Smart Auto-Grow Composer**
  Collapsible left sidebar (`Ctrl+B`) separating **Projects** (per-folder session trees, collapsed by default with a **Collapse all projects** button) from standalone **Chats** (`No Project`), inline **Project Selector Pill** (`Projects` / `New Project` / `No Project`) with Git branch, **Open in Explorer**, **Open terminal here** (`wt.exe` / `pwsh.exe`), and instructions preview, compact 1-line auto-grow composer (`Enter` to send, `Shift+Enter` for newline with **Automatic Lists / Auto-Numbering**, `Ctrl+V` clipboard image paste saved to `data/pasted-images/`), floating popovers that close on outside clicks (`+` code/text files, ACP multimodal `image` blocks, `--add-dir` folders, `/` commands, **Local Permissions**, and `/usage` card), plus native **Drag & Drop** support.
- **Clean Tabless Shell, Windows Toast Alerts, GitHub Avatars & Secret-Redacted Live Logs**
  Frameless custom titlebar with sidebar toggle, status & update badges, and **Live Logs** drawer toggle — free of cluttered top tabs — plus a dedicated **Settings & Configuration** modal (`General`, `MCP & Tools`, `Runtime & Auth`) with 1-click SHA-256 verified **Update & Restart**, clickable **Windows Toast Notifications** (Notification Center with `GCopilotUI` app logo, custom `notification.wav` chimes, and taskbar flash), live GitHub profile avatars cached locally for `YOU` alongside a GitHub mark for `COPILOT`, non-blocking icon-only tooltips, `IoskeleyMono` typography, and persistent `data/window-state.json`.

---

## Supported Capabilities

| Category | Included Features & Protocols |
| :--- | :--- |
| **Startup Preflight** | Async non-blocking check for `copilot.exe`, active auth (`OAuth` / `PAT` / `BYOK`), and `pwsh`; `SetupChecklistModal` + `Chat` status banner + titlebar **Re-check** |
| **Binary & Runtime Manager** | Priority binary resolution (`data/bin/copilot.exe` -> custom path -> PATH/WinGet/npm), 1-click portable download with `SHA256SUMS.txt` verification, Start / Restart / Stop ACP engine (`stdio` or TCP `--port`) |
| **Authentication & Secrets** | Headless GitHub Device Flow, DPAPI-encrypted Fine-Grained PAT (`GH_TOKEN`) & BYOK (`COPILOT_PROVIDER_*`), environment-only secret injection, automatic `SecretMasker` redaction |
| **ACP Chat & Composer** | Real-time streaming responses, collapsible thinking blocks, collapsible activity tree, agent plan steps, `/` slash-command picker, auto-grow composer (`Enter` send / `Shift+Enter` newline / `Ctrl+V` image paste), `+` attach menu (Files, ACP multimodal Images, `--add-dir` Folders), Drag & Drop, outside-click popovers, **Local Permissions** (`Request Review` / `Auto` / `Turbo`), and `/usage` Credits card |
| **Projects & Split Sidebar** | Collapsible Antigravity-style sidebar (`Ctrl+B`) separating **Projects** (per-folder trees) and **Chats** (`No Project`), inline composer **Project Selector**, Git branch detection, `.github/copilot-instructions.md` & `AGENTS.md` preview, and Markdown export |
| **MCP & Tool Controls** | Visual CRUD editor for `data/copilot-home/mcp-config.json` (`LocalStdio`, `Http`, & `Sse`), `--available-tools` allowlist, `--excluded-tools` denylist, `--sandbox` toggle |
| **Portability, Alerts & Updates** | Self-contained `data/` folder, per-folder single-instance named mutex, screen-validated `window-state.json`, `ForceSmoothAnimations` / `ReducedMotion` toggles, clickable Windows Toast Notifications with app logo & custom WAV chimes, and SHA-256 verified **Update & Restart** with `.bak` rollback (`GitHubUpdateService`) |

---

## Portable Setup & Directory Layout

Download either the standalone `GCopilotUI.exe` or the portable `GCopilotUI-v1.0.8-win-x64-portable.zip` archive from the [Releases](https://github.com/aozora-kenzu/GCopilotUI/releases) page (verify integrity via `GCopilotUI.exe.sha256` / `.zip.sha256`) and place `GCopilotUI.exe` in any writable folder (e.g., `D:\Tools\GCopilotUI\`).

All binaries, Copilot CLI state, DPAPI-encrypted secrets, sessions, pasted images, window geometry, and logs remain strictly inside `data/` next to `GCopilotUI.exe` — zero installer required. Every `copilot.exe` process receives `COPILOT_HOME=<exe_dir>\data\copilot-home` and `COPILOT_AUTO_UPDATE=false`:

```text
GCopilotUI/
├── GCopilotUI.exe
└── data/
    ├── bin/
    │   └── copilot.exe        # Portable GitHub Copilot CLI binary (SHA-256 verified)
    ├── copilot-home/          # Isolated COPILOT_HOME state & mcp-config.json
    ├── pasted-images/         # Clipboard images pasted via Ctrl+V
    ├── settings.json          # App preferences, workspaces, tool filters & approval policy
    ├── secrets.dat            # Windows DPAPI (CurrentUser) encrypted PAT / BYOK credentials
    ├── window-state.json      # Persisted window size, position & Maximized state
    ├── sessions/              # Local conversation history per workspace
    └── logs/                  # Daily secret-redacted application & ACP diagnostic logs
```

---

## Build, Test & Publish from Source

### Prerequisites
- [Windows 10 (1903+) / 11 (x64)](https://www.microsoft.com/windows)
- [.NET 10 SDK](https://dotnet.microsoft.com/download)

### Quick Build & Test (`build.bat`)
Runs the `Release` unit test suite (`GCopilotUI.Core.Tests`) and publishes a self-contained single-file executable to `dist\win-x64\GCopilotUI.exe` along with `dist\win-x64\GCopilotUI.exe.sha256`:
```bat
build.bat
```
Optional flags:
- `build.bat --no-pause` — skip the final `pause` prompt for CI or automated runs

### Manual Commands
```powershell
dotnet test GCopilotUI.slnx --configuration Release
dotnet build src\GCopilotUI.App\GCopilotUI.App.csproj -c Release
powershell -ExecutionPolicy Bypass -File scripts\publish.ps1 -Configuration Release -Runtime win-x64
```

---

## Solution Architecture

```text
GCopilotUI/
├── .github/workflows/           # Automated CI (ci.yml) & tag-triggered GitHub Releases (release.yml)
├── build.bat                    # One-click Release test + portable single-file build wrapper
├── docs/screenshots/            # Application screenshots used in documentation
├── src/
│   ├── GCopilotUI.Core/         # Pure .NET 10 services: ACP NDJSON parser & client, preflight, DPAPI, binary/auth/MCP/session/workspace managers
│   └── GCopilotUI.App/          # Avalonia UI 12 MVVM app, GitHub Dark theme, embedded IoskeleyMono font & 41 Hugeicons SVGs
├── tests/
│   └── GCopilotUI.Core.Tests/   # Offline xUnit verification suite (106 deterministic tests)
└── scripts/
    ├── generate-icon.ps1        # Programmatic multi-size icon.ico & appicon.png generator
    └── publish.ps1              # Single-file win-x64 release publisher + SHA-256 generator
```

---

## Support & Links

- **Developer:** Aozora Kenzu
- **Organization:** AKZ Team
- **Email:** [aozora@botsec.dev](mailto:aozora@botsec.dev)
- **Website:** [https://botsec.dev](https://botsec.dev)
- **Telegram:** [@AozoraKZ](https://t.me/AozoraKZ)
- **Repository:** [aozora-kenzu/GCopilotUI](https://github.com/aozora-kenzu/GCopilotUI)

---

## License

This project is licensed under the **MIT License** — see the [LICENSE](LICENSE) file for full details.
