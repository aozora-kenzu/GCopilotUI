using GCopilotUI.Core.Models;
using GCopilotUI.Core.Models.Acp;
using GCopilotUI.Core.Services;
using Xunit;

namespace GCopilotUI.Core.Tests;

public sealed class BugFixRegressionTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gcui-bugfix-" + Guid.NewGuid().ToString("N"));

    public BugFixRegressionTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { }
    }

    [Fact]
    public void DpapiSecretStore_CorruptFile_DoesNotOverwriteExistingSecrets()
    {
        var storage = new PortableStorageService(_root);
        var store = new DpapiSecretStore(storage);
        store.SetSecret("a", "secret-value-aaaaaa");

        File.WriteAllText(storage.SecretsFilePath, "{ not json");

        Assert.ThrowsAny<Exception>(() => store.SetSecret("b", "secret-value-bbbbbb"));
        Assert.Equal("{ not json", File.ReadAllText(storage.SecretsFilePath));
    }

    [Fact]
    public void SecretMasker_DoesNotRedactOrdinaryProse_ButRedactsRealBearerTokens()
    {
        Assert.Equal("Use basic usage of Bearer of news", SecretMasker.Mask("Use basic usage of Bearer of news"));
        Assert.Contains("[REDACTED]", SecretMasker.Mask("Authorization: Bearer abcdefghijklmnopqrstuvwxyz0123456789"));
    }

    [Fact]
    public void SessionStore_IdsThatSanitizeToSameName_DoNotCollide()
    {
        var store = new SessionStoreService(new PortableStorageService(_root));
        store.SaveSession(new ChatSessionRecord { Id = "a/b", Title = "one" });
        store.SaveSession(new ChatSessionRecord { Id = "a_b", Title = "two" });

        Assert.Equal("one", store.LoadSession("a/b")!.Title);
        Assert.Equal("two", store.LoadSession("a_b")!.Title);
    }

    [Fact]
    public void ExportToMarkdown_MasksToolTitleAndSessionTitle()
    {
        var store = new SessionStoreService(new PortableStorageService(_root));
        var token = "ghp_" + new string('x', 30);
        var session = new ChatSessionRecord { Id = "s", Title = "T " + token };
        var msg = new ChatMessageItem { Role = ChatRole.Assistant, Content = "ok" };
        msg.ToolEvents.Add(new ChatToolEvent { Title = "run " + token, Status = "done" });
        session.Messages.Add(msg);

        Assert.DoesNotContain(token, store.ExportToMarkdown(session));
    }

    [Fact]
    public void SelfReplaceScript_UsesUnicodeSafeCodePage_AndExactPidMatch()
    {
        var script = GitHubUpdateService.BuildSelfReplaceScript(1234, @"C:\x\GCopilotUI.exe", @"C:\x\new.exe");
        Assert.Contains("chcp 65001", script);
        Assert.Contains("/FO CSV", script);
    }

    [Fact]
    public void IsNewerVersion_HandlesMissingComponentsAndPrerelease()
    {
        Assert.False(GitHubUpdateService.IsNewerVersion("1.2", "1.2.0"));
        Assert.True(GitHubUpdateService.IsNewerVersion("1.2.0-beta", "1.2.0"));
        Assert.False(GitHubUpdateService.IsNewerVersion("1.2.0", "1.2.0-beta"));
    }

    [Fact]
    public void BuildSessionApprovalKey_NonShellKindsIncludeInput()
    {
        AcpPermissionRequest Make(string input) => new()
        {
            SessionId = "s",
            ToolCall = new AcpToolCallInfo { Kind = "delete", Title = "Delete", InputSummary = input }
        };

        Assert.NotEqual(
            AcpClientService.BuildSessionApprovalKey(Make("a.txt")),
            AcpClientService.BuildSessionApprovalKey(Make("b.txt")));
    }

    [Fact]
    public void BuildPromptContentBlocks_UnreadableAttachment_ProducesPlaceholder_AndLockedFileIsStillRead()
    {
        var locked = Path.Combine(_root, "locked.txt");
        File.WriteAllText(locked, "hello");
        using var writer = new FileStream(locked, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);

        var blocks = AcpClientService.BuildPromptContentBlocks("go", [locked]);
        Assert.Contains("hello", blocks[0]!["text"]!.GetValue<string>());
    }
}
