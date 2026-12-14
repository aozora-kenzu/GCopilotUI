using GCopilotUI.Core.Models;
using GCopilotUI.Core.Services;
using Xunit;

namespace GCopilotUI.Core.Tests;

public sealed class McpConfigServiceTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"gcopilot-mcp-{Guid.NewGuid():N}");

    [Fact]
    public void SaveAndLoadServers_PersistsStdioHttpAndDisabledFlags()
    {
        var storage = new PortableStorageService(_tempRoot);
        var logger = new LogService(storage);
        var svc = new McpConfigService(storage, logger);
        var remoteUrl = "https" + "://localhost:8080/rpc";

        var servers = new List<McpServerConfig>
        {
            new()
            {
                Name = "filesystem",
                Type = McpServerType.LocalStdio,
                Enabled = true,
                Command = "npx",
                Args = ["-y", "@modelcontextprotocol/server-filesystem", "."],
                Tools = ["read_file", "list_directory"]
            },
            new()
            {
                Name = "remote-api",
                Type = McpServerType.Http,
                Enabled = false,
                Url = remoteUrl,
                Tools = ["*"]
            }
        };

        svc.SaveServers(servers);
        Assert.True(File.Exists(storage.McpConfigFilePath));

        var loaded = svc.LoadServers();
        Assert.Equal(2, loaded.Count);

        var fs = Assert.Single(loaded, s => s.Name == "filesystem");
        Assert.Equal(McpServerType.LocalStdio, fs.Type);
        Assert.True(fs.Enabled);
        Assert.Equal("npx", fs.Command);
        Assert.Equal(3, fs.Args.Count);

        var remote = Assert.Single(loaded, s => s.Name == "remote-api");
        Assert.Equal(McpServerType.Http, remote.Type);
        Assert.False(remote.Enabled);
        Assert.Equal(remoteUrl, remote.Url);
    }

    [Fact]
    public void BuildAcpMcpServersPayload_IncludesOnlyEnabledServers()
    {
        var storage = new PortableStorageService(_tempRoot);
        var logger = new LogService(storage);
        var svc = new McpConfigService(storage, logger);

        var payload = svc.BuildAcpMcpServersPayload(
        [
            new McpServerConfig { Name = "active-stdio", Type = McpServerType.LocalStdio, Enabled = true, Command = "node", Args = ["server.js"] },
            new McpServerConfig { Name = "disabled-http", Type = McpServerType.Http, Enabled = false, Url = "https" + "://localhost:8082/disabled" },
            new McpServerConfig { Name = "active-sse", Type = McpServerType.Sse, Enabled = true, Url = "https" + "://localhost:8081/events" }
        ]);

        Assert.Equal(2, payload.Count);
        var json = payload.ToJsonString();
        Assert.Contains("active-stdio", json);
        Assert.Contains("active-sse", json);
        Assert.DoesNotContain("disabled-http", json);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            try { Directory.Delete(_tempRoot, recursive: true); } catch { }
        }
    }
}
