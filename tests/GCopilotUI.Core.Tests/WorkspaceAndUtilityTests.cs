using GCopilotUI.Core.Models;
using GCopilotUI.Core.Services;
using Xunit;

namespace GCopilotUI.Core.Tests;

public sealed class WorkspaceAndUtilityTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"gcopilot-util-{Guid.NewGuid():N}");

    [Fact]
    public void WorkspaceService_DetectsGitBranchAndProjectInstructions()
    {
        var repoDir = Path.Combine(_tempRoot, "my-repo");
        Directory.CreateDirectory(Path.Combine(repoDir, ".git"));
        Directory.CreateDirectory(Path.Combine(repoDir, ".github"));

        File.WriteAllText(Path.Combine(repoDir, ".git", "HEAD"), "ref: refs/heads/feature/acp-ui\n");
        File.WriteAllText(Path.Combine(repoDir, ".github", "copilot-instructions.md"), "# Project Rules\nUse Avalonia 12.");

        var svc = new WorkspaceService();
        var info = svc.Inspect(repoDir);

        Assert.True(info.Exists);
        Assert.True(info.IsGitRepository);
        Assert.Equal("feature/acp-ui", info.GitBranch);
        Assert.Equal(".github/copilot-instructions.md", info.InstructionsFileName);
        Assert.Contains("Use Avalonia 12.", info.InstructionsPreview);
    }

    [Fact]
    public void LogService_MasksSecretsAndExportsRedactedLogs()
    {
        var storage = new PortableStorageService(_tempRoot);
        var logger = new LogService(storage);

        logger.Info("Test", "Using token ghp_1234567890abcdef123456");

        var entries = logger.GetEntries();
        var entry = Assert.Single(entries);
        Assert.DoesNotContain("ghp_123456", entry.Message);
        Assert.Contains("[REDACTED]", entry.Message);

        var exported = logger.ExportLogs();
        Assert.True(File.Exists(exported));
        var content = File.ReadAllText(exported);
        Assert.DoesNotContain("ghp_123456", content);
    }

    [Fact]
    public void GitHubUpdateService_IsNewerVersion_ComparesSemverAccurately()
    {
        Assert.True(GitHubUpdateService.IsNewerVersion("1.0.0", "v1.0.1"));
        Assert.True(GitHubUpdateService.IsNewerVersion("1.0.0", "1.1.0"));
        Assert.False(GitHubUpdateService.IsNewerVersion("1.0.0", "v1.0.0"));
        Assert.False(GitHubUpdateService.IsNewerVersion("1.0.1", "1.0.0"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            try { Directory.Delete(_tempRoot, recursive: true); } catch { }
        }
    }
}
