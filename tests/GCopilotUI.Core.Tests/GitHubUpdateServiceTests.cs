using System.Net;
using System.Security.Cryptography;
using System.Text;
using GCopilotUI.Core.Services;
using Xunit;

namespace GCopilotUI.Core.Tests;

public sealed class GitHubUpdateServiceTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"gcopilot-update-{Guid.NewGuid():N}");

    [Fact]
    public async Task CheckForUpdatesAsync_ParsesNewerReleaseAndAssetUrls()
    {
        const string releaseJson = """
        {
          "tag_name": "v1.0.4",
          "html_url": "https://github.com/aozora-kenzu/GCopilotUI/releases/tag/v1.0.4",
          "assets": [
            {
              "name": "GCopilotUI.exe",
              "browser_download_url": "https://example.test/GCopilotUI.exe"
            },
            {
              "name": "GCopilotUI.exe.sha256",
              "browser_download_url": "https://example.test/GCopilotUI.exe.sha256"
            }
          ]
        }
        """;

        using var httpClient = new HttpClient(new StubHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(releaseJson, Encoding.UTF8, "application/json")
            }));

        var service = new GitHubUpdateService(httpClient);
        var result = await service.CheckForUpdatesAsync("1.0.3");

        Assert.True(result.Success);
        Assert.True(result.UpdateAvailable);
        Assert.True(result.CanSelfUpdate);
        Assert.Equal("1.0.4", result.LatestVersion);
        Assert.Equal("https://example.test/GCopilotUI.exe", result.ExeDownloadUrl);
        Assert.Equal("https://example.test/GCopilotUI.exe.sha256", result.ChecksumDownloadUrl);
    }

    [Fact]
    public async Task DownloadAndVerifyUpdateAsync_ValidSha256Succeeds_AndMismatchDeletesStagedFile()
    {
        var fakeExeBytes = Encoding.UTF8.GetBytes("FAKE-PORTABLE-PE-PAYLOAD");
        var validHash = Convert.ToHexStringLower(SHA256.HashData(fakeExeBytes));

        using var okClient = new HttpClient(new StubHandler(req =>
        {
            if (req.RequestUri!.ToString().EndsWith(".sha256", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent($"{validHash}  GCopilotUI.exe\r\n", Encoding.ASCII)
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(fakeExeBytes)
            };
        }));

        var serviceOk = new GitHubUpdateService(okClient);
        var release = new AppUpdateCheckResult
        {
            UpdateAvailable = true,
            LatestVersion = "1.0.4",
            ExeDownloadUrl = "https://example.test/GCopilotUI.exe",
            ChecksumDownloadUrl = "https://example.test/GCopilotUI.exe.sha256"
        };

        var stagedPath = await serviceOk.DownloadAndVerifyUpdateAsync(release, _tempDir);
        Assert.True(File.Exists(stagedPath));
        Assert.Equal(fakeExeBytes, await File.ReadAllBytesAsync(stagedPath));

        var badHash = new string('0', 64);
        using var badClient = new HttpClient(new StubHandler(req =>
        {
            if (req.RequestUri!.ToString().EndsWith(".sha256", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent($"{badHash}  GCopilotUI.exe\r\n", Encoding.ASCII)
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(fakeExeBytes)
            };
        }));

        var failDir = Path.Combine(_tempDir, "fail");
        var serviceBad = new GitHubUpdateService(badClient);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            serviceBad.DownloadAndVerifyUpdateAsync(release, failDir));
        Assert.False(File.Exists(Path.Combine(failDir, "GCopilotUI-v1.0.4.exe.new")));
    }

    [Fact]
    public void BuildSelfReplaceScript_ContainsPidBackupRollbackAndRelaunchCommands()
    {
        var script = GitHubUpdateService.BuildSelfReplaceScript(
            4242,
            @"D:\Apps\GCopilotUI\GCopilotUI.exe",
            @"D:\Apps\GCopilotUI\data\updates\GCopilotUI-v1.0.4.exe.new");

        Assert.Contains("TARGET_PID=4242", script);
        Assert.Contains(@"CUR_EXE=D:\Apps\GCopilotUI\GCopilotUI.exe", script);
        Assert.Contains(@"NEW_EXE=D:\Apps\GCopilotUI\data\updates\GCopilotUI-v1.0.4.exe.new", script);
        Assert.Contains("BAK_EXE=%CUR_EXE%.bak", script);
        Assert.Contains(":backup_exe", script);
        Assert.Contains(":rollback", script);
        Assert.Contains("move /Y \"%CUR_EXE%\" \"%BAK_EXE%\"", script);
        Assert.Contains("move /Y \"%NEW_EXE%\" \"%CUR_EXE%\"", script);
        Assert.Contains("move /Y \"%BAK_EXE%\" \"%CUR_EXE%\"", script);
        Assert.Contains("start \"\" \"%CUR_EXE%\" --post-update", script);
        Assert.All(script, static c => Assert.True(c <= 127));
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            try { Directory.Delete(_tempDir, recursive: true); } catch { }
        }
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

        public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        {
            _responder = responder;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(_responder(request));
        }
    }
}
