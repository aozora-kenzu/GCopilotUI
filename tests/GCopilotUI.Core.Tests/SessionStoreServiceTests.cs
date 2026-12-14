using GCopilotUI.Core.Models;
using GCopilotUI.Core.Services;
using Xunit;

namespace GCopilotUI.Core.Tests;

public sealed class SessionStoreServiceTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"gcopilot-sessions-{Guid.NewGuid():N}");

    [Fact]
    public void SaveListLoadAndDeleteSession_FiltersByWorkspaceAndPersistsMessages()
    {
        var storage = new PortableStorageService(_tempRoot);
        var store = new SessionStoreService(storage);

        var s1 = new ChatSessionRecord
        {
            Id = "sess-alpha",
            Title = "Refactor Parser",
            WorkspacePath = @"C:\Work\Alpha",
            Model = "gpt-5",
            Messages =
            [
                new ChatMessageItem { Role = ChatRole.User, Content = "Check parser edge cases" },
                new ChatMessageItem { Role = ChatRole.Assistant, Content = "Found 2 edge cases." }
            ]
        };

        var s2 = new ChatSessionRecord
        {
            Id = "sess-beta",
            Title = "Fix Build",
            WorkspacePath = @"C:\Work\Beta"
        };

        store.SaveSession(s1);
        store.SaveSession(s2);

        var all = store.ListSessions();
        Assert.Equal(2, all.Count);

        var alphaOnly = store.ListSessions(@"C:\Work\Alpha");
        var summary = Assert.Single(alphaOnly);
        Assert.Equal("sess-alpha", summary.Id);
        Assert.Equal(2, summary.MessageCount);

        var loaded = store.LoadSession("sess-alpha");
        Assert.NotNull(loaded);
        Assert.Equal("Refactor Parser", loaded.Title);
        Assert.Equal(2, loaded.Messages.Count);

        store.DeleteSession("sess-alpha");
        Assert.Null(store.LoadSession("sess-alpha"));
    }

    [Fact]
    public void ExportToMarkdown_IncludesThinkingToolsAndMasksSecrets()
    {
        var storage = new PortableStorageService(_tempRoot);
        var store = new SessionStoreService(storage);

        var session = new ChatSessionRecord
        {
            Title = "Security Audit",
            WorkspacePath = @"C:\Work\Repo",
            Model = "claude-sonnet-4.5",
            Messages =
            [
                new ChatMessageItem
                {
                    Role = ChatRole.User,
                    Content = "Inspect token ghp_1234567890abcdef123456",
                    AttachedFiles = [@"C:\Work\Repo\Program.cs"]
                },
                new ChatMessageItem
                {
                    Role = ChatRole.Assistant,
                    Thinking = "Checking token leaks...",
                    Content = "Avoid logging tokens.",
                    ToolEvents =
                    [
                        new ChatToolEvent { Title = "Read Program.cs", Status = "completed" }
                    ]
                }
            ]
        };

        var md = store.ExportToMarkdown(session);

        Assert.Contains("# Security Audit", md);
        Assert.Contains("Program.cs", md);
        Assert.Contains("<details><summary>Reasoning</summary>", md);
        Assert.Contains("Read Program.cs", md);
        Assert.DoesNotContain("ghp_1234567890abcdef123456", md);
        Assert.Contains("[REDACTED]", md);

        var exportedPath = store.ExportToMarkdownFile(session);
        Assert.True(File.Exists(exportedPath));
    }

    [Fact]
    public void ChatSessionSummary_RelativeTimeDisplay_FormatsMinutesHoursAndDays()
    {
        var now = DateTimeOffset.UtcNow;
        Assert.Equal("now", new ChatSessionSummary { UpdatedAt = now.AddSeconds(-15) }.RelativeTimeDisplay);
        Assert.Equal("5m", new ChatSessionSummary { UpdatedAt = now.AddMinutes(-5) }.RelativeTimeDisplay);
        Assert.Equal("3h", new ChatSessionSummary { UpdatedAt = now.AddHours(-3) }.RelativeTimeDisplay);
        Assert.Equal("2d", new ChatSessionSummary { UpdatedAt = now.AddDays(-2) }.RelativeTimeDisplay);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            try { Directory.Delete(_tempRoot, recursive: true); } catch { }
        }
    }
}
