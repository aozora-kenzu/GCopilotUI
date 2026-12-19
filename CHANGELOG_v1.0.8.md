# GCopilotUI v1.0.8 Release Notes (2026-12-20)

Code-review hardening, stable credit usage display, and secret-store safety.

## Security
- `DpapiSecretStore` no longer overwrites `secrets.dat` with an empty map when the file is locked or corrupted; writes fail loudly and reads retry transient I/O errors.
- Self-update now refuses to install when the release has no `.exe.sha256` asset.
- Markdown export masks session title, tool titles, workspace, model, and attachment names.
- ACP TCP mode verifies the port is free before launching `copilot`.
- "Allow for session" tool approvals now include the tool input for every non-read kind.

## Fixed
- The credits/usage popover no longer falls back to the CLI `/usage` token summary when the live refresh is throttled, running, or fails transiently.
- `SecretMasker` no longer redacts ordinary prose such as "basic usage" in saved chats.
- Session IDs that sanitize to the same file name no longer overwrite each other.
- **Update & Restart** works from non-ASCII folders (UTF-8 script) and matches the exact PID.
- Safer window close (state-save failure tolerated, child process killed on shutdown timeout).
- Unreadable attachments yield an explicit placeholder; slash commands warn that attachments are not sent.
- Portable `copilot.exe` can be updated while running (renamed to `.old`, rollback on failure).
- Single-instance activation signal no longer lost; version comparison handles `1.2` vs `1.2.0` and pre-releases; log I/O no longer blocks readers.
- Realtime quota follows the active account; quota numbers derive from a single source; the "Connected Connectors" CLI warning is filtered into logs and a one-time toast.

## Tests
- `106` deterministic xUnit tests, including new regression tests in `BugFixRegressionTests`.
