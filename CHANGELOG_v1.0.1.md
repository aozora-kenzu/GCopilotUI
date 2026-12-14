# GCopilotUI v1.0.1 Release Notes (2026-12-15)

Chronological assistant timeline and cleaner formatted tool call details.

## Added
- Added `ToolDetailsFormatter` to parse ACP `rawInput` and `rawOutput` payloads into clean multi-line summaries (shell commands, file paths, patches, unified diffs, error messages) while removing noisy JSON wrappers and deduplicating identical shell output.
- Added chronological `TimelineBlocks` (`Text` <-> `ToolCall`) inside `ChatMessageItem`, `ChatMessageViewModel`, and `ChatView` so assistant narration and tool executions render step-by-step in exact chronological order rather than merging into one paragraph.
- Added `SecretMasker`-sanitized `TimelineBlocks` persistence in `SessionStoreService`, scrollable labeled `INPUT` and `OUTPUT` panels inside tool `Details` cards, and 3 new offline unit tests in `ToolDetailsFormatterTests` (`63` deterministic xUnit tests total).

## Changed
- Updated `AcpProtocolParser` to format structured tool call payloads prior to truncation, and updated `ChatMessageViewModel` to preserve full backwards compatibility when loading legacy chat sessions without `TimelineBlocks`.
