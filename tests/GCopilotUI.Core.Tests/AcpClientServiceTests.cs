using System.Text.Json;
using GCopilotUI.Core.Models;
using GCopilotUI.Core.Models.Acp;
using GCopilotUI.Core.Services;
using Xunit;

namespace GCopilotUI.Core.Tests;

public sealed class AcpClientServiceTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"gcopilot-acp-{Guid.NewGuid():N}");

    [Fact]
    public void BuildServerArguments_FormatsTransportModelEffortToolFiltersAndSandbox()
    {
        var settings = new AppSettings
        {
            TransportMode = AcpTransportMode.Tcp,
            TcpPort = 4200,
            DefaultModel = "claude-sonnet-4.5",
            DefaultReasoningEffort = "high",
            AvailableTools = "view,edit",
            ExcludedTools = "web_fetch",
            EnableSandbox = true
        };

        var args = AcpClientService.BuildServerArguments(settings);

        Assert.Equal("--acp", args[0]);
        Assert.Contains("--port", args);
        Assert.Contains("4200", args);
        Assert.Contains("--model", args);
        Assert.Contains("claude-sonnet-4.5", args);
        Assert.Contains("--effort=high", args);
        Assert.Contains("--available-tools=view,edit", args);
        Assert.Contains("--excluded-tools=web_fetch", args);
        Assert.Contains("--sandbox", args);
    }

    [Fact]
    public void BuildPromptContentBlocks_SendsSlashCommandAsSingleBlockAndSkipsBinaryAttachments()
    {
        Directory.CreateDirectory(_tempRoot);
        var binFile = Path.Combine(_tempRoot, "sample.bin");
        File.WriteAllBytes(binFile, [0x4D, 0x5A, 0x00, 0x01, 0x02]);
        var textFile = Path.Combine(_tempRoot, "notes.md");
        File.WriteAllText(textFile, "```csharp\nConsole.WriteLine();\n```");

        var slashBlocks = AcpClientService.BuildPromptContentBlocks("/plan refactor parser", [textFile]);
        Assert.Single(slashBlocks);
        Assert.Equal("/plan refactor parser", slashBlocks[0]!["text"]!.GetValue<string>());

        var normalBlocks = AcpClientService.BuildPromptContentBlocks("Check these files", [binFile, textFile]);
        Assert.Equal(3, normalBlocks.Count);
        Assert.Contains("Attached Binary File Skipped", normalBlocks[0]!["text"]!.GetValue<string>());
        Assert.Contains("~~~~", normalBlocks[1]!["text"]!.GetValue<string>());
        Assert.Equal("Check these files", normalBlocks[2]!["text"]!.GetValue<string>());
    }

    [Fact]
    public void IsReadOnlyOperation_ExcludesFetchAndExecuteAndRespectsReadKinds()
    {
        var readReq = new AcpPermissionRequest { ToolCall = new AcpToolCallInfo { Kind = "read", Title = "Read Program.cs" } };
        var fetchReq = new AcpPermissionRequest { ToolCall = new AcpToolCallInfo { Kind = "fetch", Title = "Fetch URL" } };
        var execReadLookingReq = new AcpPermissionRequest { ToolCall = new AcpToolCallInfo { Kind = "execute", Title = "list files && rm -rf /" } };

        Assert.True(readReq.IsReadOnlyOperation);
        Assert.False(fetchReq.IsReadOnlyOperation);
        Assert.False(execReadLookingReq.IsReadOnlyOperation);
    }

    [Fact]
    public void ResolveOptionIdForDecision_DoesNotEscalateAllowOnceToAllowAlways()
    {
        var req = new AcpPermissionRequest
        {
            Options =
            [
                new AcpPermissionOption { OptionId = "opt-always", Name = "Allow always", Kind = "allow_always" },
                new AcpPermissionOption { OptionId = "opt-deny", Name = "Reject", Kind = "reject_once" }
            ]
        };

        // AllowOnce tidak boleh dieskalasi ke allow_always; lebih aman mengembalikan null (cancelled)
        var onceOption = AcpProtocolParser.ResolveOptionIdForDecision(
            req,
            AcpPermissionDecision.SelectOption(AcpPermissionDecisionKind.AllowOnce, null));
        Assert.Null(onceOption);

        var sessionOption = AcpProtocolParser.ResolveOptionIdForDecision(
            req,
            AcpPermissionDecision.SelectOption(AcpPermissionDecisionKind.AllowSession, null));
        Assert.Equal("opt-always", sessionOption);
    }

    [Fact]
    public void BuildSessionApprovalKey_IncludesSessionIdAndShellInput()
    {
        var req1 = new AcpPermissionRequest
        {
            SessionId = "s-1",
            ToolCall = new AcpToolCallInfo { Kind = "execute", Title = "Run shell", InputSummary = "git status" }
        };
        var req2 = new AcpPermissionRequest
        {
            SessionId = "s-1",
            ToolCall = new AcpToolCallInfo { Kind = "execute", Title = "Run shell", InputSummary = "rm -rf ." }
        };
        var req3 = new AcpPermissionRequest
        {
            SessionId = "s-2",
            ToolCall = new AcpToolCallInfo { Kind = "execute", Title = "Run shell", InputSummary = "git status" }
        };

        Assert.NotEqual(AcpClientService.BuildSessionApprovalKey(req1), AcpClientService.BuildSessionApprovalKey(req2));
        Assert.NotEqual(AcpClientService.BuildSessionApprovalKey(req1), AcpClientService.BuildSessionApprovalKey(req3));
    }

    [Fact]
    public void BuildServerArguments_IncludesAddDirForExistingAdditionalDirectories()
    {
        Directory.CreateDirectory(_tempRoot);
        var extraDir = Path.Combine(_tempRoot, "extra-lib");
        Directory.CreateDirectory(extraDir);

        var settings = new AppSettings
        {
            AdditionalDirectories = [extraDir, extraDir, Path.Combine(_tempRoot, "missing-dir")]
        };

        var args = AcpClientService.BuildServerArguments(settings);
        var addDirCount = args.Count(static a => a == "--add-dir");

        Assert.Equal(1, addDirCount);
        Assert.Contains(extraDir, args);
    }

    [Fact]
    public void BuildPromptContentBlocks_EmitsImageBlockAndFolderListing()
    {
        Directory.CreateDirectory(_tempRoot);
        var subDir = Path.Combine(_tempRoot, "src");
        Directory.CreateDirectory(subDir);
        File.WriteAllText(Path.Combine(subDir, "App.cs"), "// hello");

        var pngFile = Path.Combine(_tempRoot, "preview.png");
        File.WriteAllBytes(pngFile, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        var blocks = AcpClientService.BuildPromptContentBlocks("Inspect image and folder", [pngFile, subDir]);

        Assert.Equal(3, blocks.Count);
        Assert.Equal("image", blocks[0]!["type"]!.GetValue<string>());
        Assert.Equal("image/png", blocks[0]!["mimeType"]!.GetValue<string>());
        Assert.False(string.IsNullOrWhiteSpace(blocks[0]!["data"]!.GetValue<string>()));

        var folderText = blocks[1]!["text"]!.GetValue<string>();
        Assert.Contains("[Attached Folder:", folderText);
        Assert.Contains("App.cs", folderText);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            try { Directory.Delete(_tempRoot, recursive: true); } catch { }
        }
    }
}
