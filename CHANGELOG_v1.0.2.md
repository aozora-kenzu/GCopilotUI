# GCopilotUI v1.0.2 Release Notes (2026-12-15)

Collapsible activity tree, live working spinner, and composer input polish.

## Added
- Added `ActivityTreeBuilder` for concise action classification (`Analyzed`, `Searched`, `Edited`, `Ran`), automatic tool-group summaries (`Explored files, ran commands`), and duration formatting (`Worked for ...`), plus `WorkedDurationSeconds` persistence in `SessionStoreService`.
- Added an animated rotating spinner (`Border.spin-ring`) during active Copilot turns and running tool steps, plus 7 new offline unit tests in `ActivityTreeBuilderTests` (`70` deterministic xUnit tests total).

## Changed
- Refactored `ChatMessageViewModel` (`DisplaySegments`) and `ChatView` so assistant narration renders in full Markdown outside the tree while consecutive tool calls collapse inline (`Explored files, ran commands ▸ N steps`) with expandable `INPUT`/`OUTPUT` details.
- Increased `PromptInputBox` padding (`Padding="10,8"`, `CornerRadius="6"`) so chat input text has comfortable breathing room from the focus border.
