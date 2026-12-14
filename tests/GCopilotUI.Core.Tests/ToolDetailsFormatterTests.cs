using System.Text.Json;
using GCopilotUI.Core.Models;
using GCopilotUI.Core.Services;
using Xunit;

namespace GCopilotUI.Core.Tests;

public sealed class ToolDetailsFormatterTests
{
    [Fact]
    public void FormatInputElement_ShellCommandAndPath_FormatsCleanReadableLines()
    {
        using var shellDoc = JsonDocument.Parse("""
        {
          "command": "git status --short",
          "description": "Verify review file was added"
        }
        """);

        var shellFormatted = ToolDetailsFormatter.FormatInputElement(shellDoc.RootElement);
        Assert.Equal("$ git status --short\nDescription: Verify review file was added", shellFormatted);

        using var viewDoc = JsonDocument.Parse("""
        {
          "path": "C:\\Work\\WideGit\\CODE_REVIEW.md",
          "pattern": "TrySave"
        }
        """);

        var pathFormatted = ToolDetailsFormatter.FormatInputElement(viewDoc.RootElement);
        Assert.Equal("Path: C:\\Work\\WideGit\\CODE_REVIEW.md\nPattern: TrySave", pathFormatted);
    }

    [Fact]
    public void FormatOutputElement_ApplyPatchDiffAndViewAndShellAndError_FormatsWithoutRawJsonWrappers()
    {
        using var patchDoc = JsonDocument.Parse("""
        {
          "content": "Added 1 file(s): C:\\Work\\CODE_REVIEW.md",
          "detailedContent": "\ndiff --git a/CODE_REVIEW.md b/CODE_REVIEW.md\n+# Review"
        }
        """);

        var patchFormatted = ToolDetailsFormatter.FormatOutputElement(patchDoc.RootElement);
        Assert.StartsWith("Added 1 file(s): C:\\Work\\CODE_REVIEW.md\n\ndiff --git", patchFormatted);
        Assert.DoesNotContain("\"detailedContent\"", patchFormatted);

        using var shellDoc = JsonDocument.Parse("""
        {
          "content": "?? CODE_REVIEW.md\r\n<shellId: 7 completed with exit code 0>",
          "detailedContent": "?? CODE_REVIEW.md\n<shellId: 7 completed with exit code 0>",
          "structuredContent": { "shellId": "7" }
        }
        """);

        var shellFormatted = ToolDetailsFormatter.FormatOutputElement(shellDoc.RootElement);
        Assert.Equal("?? CODE_REVIEW.md\n<shellId: 7 completed with exit code 0>", shellFormatted);

        using var errDoc = JsonDocument.Parse("""
        {
          "message": "No workflow registered with name \"noop\"",
          "code": "failure"
        }
        """);

        var errFormatted = ToolDetailsFormatter.FormatOutputElement(errDoc.RootElement);
        Assert.Equal("Error (failure): No workflow registered with name \"noop\"", errFormatted);
    }

    [Fact]
    public void SessionStoreService_PersistsAndLoadsChronologicalTimelineBlocks()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"gcopilot-timeline-{Guid.NewGuid():N}");
        try
        {
            var store = new SessionStoreService(new PortableStorageService(tempRoot));
            var session = new ChatSessionRecord
            {
                Id = "sess-timeline",
                Title = "Code Review",
                Messages =
                [
                    new ChatMessageItem
                    {
                        Role = ChatRole.Assistant,
                        Content = "Step 1\n\nStep 2",
                        TimelineBlocks =
                        [
                            new ChatTimelineBlock { Kind = ChatTimelineBlockKind.Text, Text = "Step 1" },
                            new ChatTimelineBlock
                            {
                                Kind = ChatTimelineBlockKind.ToolCall,
                                ToolEvent = new ChatToolEvent
                                {
                                    ToolCallId = "tc-1",
                                    Title = "git status --short",
                                    Status = "completed",
                                    InputSummary = "$ git status --short",
                                    OutputSummary = "?? CODE_REVIEW.md"
                                }
                            },
                            new ChatTimelineBlock { Kind = ChatTimelineBlockKind.Text, Text = "Step 2" }
                        ]
                    }
                ]
            };

            store.SaveSession(session);
            var loaded = store.LoadSession("sess-timeline");

            Assert.NotNull(loaded);
            var msg = Assert.Single(loaded!.Messages);
            Assert.Equal(3, msg.TimelineBlocks.Count);
            Assert.Equal(ChatTimelineBlockKind.Text, msg.TimelineBlocks[0].Kind);
            Assert.Equal("Step 1", msg.TimelineBlocks[0].Text);
            Assert.Equal(ChatTimelineBlockKind.ToolCall, msg.TimelineBlocks[1].Kind);
            Assert.Equal("git status --short", msg.TimelineBlocks[1].ToolEvent?.Title);
            Assert.Equal(ChatTimelineBlockKind.Text, msg.TimelineBlocks[2].Kind);
            Assert.Equal("Step 2", msg.TimelineBlocks[2].Text);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }
}
