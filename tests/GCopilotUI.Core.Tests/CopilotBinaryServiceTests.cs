using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using GCopilotUI.Core.Models;
using GCopilotUI.Core.Services;
using Xunit;

namespace GCopilotUI.Core.Tests;

public sealed class CopilotBinaryServiceTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"gcopilot-bin-{Guid.NewGuid():N}");

    [Fact]
    public void ParseSha256FromSums_ParsesStandardAndBinaryStarFormats()
    {
        const string hashWin = "a1b2c3d4e5f60718293a4b5c6d7e8f90112233445566778899aabbccddeeff00";
        const string hashLinux = "00ffeeddccbbaa99887766554433221109f8e7d6c5b4a39281706f5e4d3c2b1a";

        var sums = $"""
        # Release checksums
        {hashLinux}  copilot-linux-x64.tar.gz
        {hashWin.ToUpperInvariant()} *copilot-win32-x64.zip
        """;

        var parsedWin = CopilotBinaryService.ParseSha256FromSums(sums, "copilot-win32-x64.zip");
        var parsedLinux = CopilotBinaryService.ParseSha256FromSums(sums, "copilot-linux-x64.tar.gz");
        var missing = CopilotBinaryService.ParseSha256FromSums(sums, "copilot-darwin-arm64.tar.gz");

        Assert.Equal(hashWin, parsedWin);
        Assert.Equal(hashLinux, parsedLinux);
        Assert.Null(missing);
    }

    [Fact]
    public void ResolveBinaryPriority_PrefersPortableThenCustomThenSystem()
    {
        const string portable = @"X:\app\data\bin\copilot.exe";
        const string custom = @"X:\tools\copilot.exe";
        const string system = @"X:\sys\copilot.exe";

        var r1 = CopilotBinaryService.ResolveBinaryPriority(portable, custom, system, _ => true);
        Assert.Equal((portable, BinarySourceKind.Portable), r1);

        var r2 = CopilotBinaryService.ResolveBinaryPriority(portable, custom, system, p => p != portable);
        Assert.Equal((custom, BinarySourceKind.CustomPath), r2);

        var r3 = CopilotBinaryService.ResolveBinaryPriority(portable, custom, system, p => p == system);
        Assert.Equal((system, BinarySourceKind.SystemPath), r3);

        var r4 = CopilotBinaryService.ResolveBinaryPriority(portable, custom, system, _ => false);
        Assert.Equal((null, BinarySourceKind.None), r4);
    }

    [Fact]
    public void ExtractVersionString_ExtractsSemanticVersion()
    {
        Assert.Equal("1.4.2", CopilotBinaryService.ExtractVersionString("github-copilot-cli 1.4.2 (build 98)"));
        Assert.Equal("0.9.0-beta.1", CopilotBinaryService.ExtractVersionString("v0.9.0-beta.1\ncommit abc"));
        Assert.Equal("unknown", CopilotBinaryService.ExtractVersionString("   "));
    }

    [Fact]
    public void IsValidVersionProbeResult_RejectsStubShimAndAcceptsRealCli()
    {
        Assert.False(CopilotBinaryService.IsValidVersionProbeResult(127, string.Empty, "GitHub Copilot CLI was not found."));
        Assert.False(CopilotBinaryService.IsValidVersionProbeResult(0, "GitHub Copilot CLI was not found.", string.Empty));
        Assert.False(CopilotBinaryService.IsValidVersionProbeResult(1, "1.0.0", "error"));
        Assert.False(CopilotBinaryService.IsValidVersionProbeResult(0, "   ", string.Empty));
        Assert.True(CopilotBinaryService.IsValidVersionProbeResult(0, "github-copilot-cli 1.4.2", string.Empty));
    }

    [Fact]
    public async Task InstallOrUpdatePortableAsync_AbortsWhenChecksumsMissing()
    {
        var storage = new PortableStorageService(_tempRoot);
        var logger = new LogService(storage);
        var zipBytes = CreateMockZipWithCopilotExe("unverified-binary");

        using var http = CreateMockGitHubClientWithoutChecksums(zipBytes);
        var service = new CopilotBinaryService(storage, logger, http);

        var result = await service.InstallOrUpdatePortableAsync();

        Assert.False(result.Success);
        Assert.Contains("missing SHA256SUMS.txt", result.Message);
        Assert.False(File.Exists(storage.PortableCopilotExecutablePath));
    }

    [Fact]
    public async Task InstallOrUpdatePortableAsync_AbortsWhenSha256Mismatch()
    {
        var storage = new PortableStorageService(_tempRoot);
        var logger = new LogService(storage);
        var zipBytes = CreateMockZipWithCopilotExe("mock-binary-content");
        const string wrongHash = "ffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff";

        using var http = CreateMockGitHubClient(zipBytes, $"{wrongHash}  copilot-win32-x64.zip");
        var service = new CopilotBinaryService(storage, logger, http);

        var result = await service.InstallOrUpdatePortableAsync();

        Assert.False(result.Success);
        Assert.Contains("SHA-256 verification failed", result.Message);
        Assert.False(File.Exists(storage.PortableCopilotExecutablePath));
    }

    [Fact]
    public async Task InstallOrUpdatePortableAsync_ExtractsBinaryWhenSha256Matches()
    {
        var storage = new PortableStorageService(_tempRoot);
        var logger = new LogService(storage);
        var zipBytes = CreateMockZipWithCopilotExe("valid-binary-payload");
        var validHash = Convert.ToHexStringLower(SHA256.HashData(zipBytes));

        using var http = CreateMockGitHubClient(zipBytes, $"{validHash}  copilot-win32-x64.zip");
        var service = new CopilotBinaryService(storage, logger, http);

        var result = await service.InstallOrUpdatePortableAsync();

        Assert.True(result.Success);
        Assert.True(result.ChecksumVerified);
        Assert.Equal(validHash, result.Sha256Hash);
        Assert.True(File.Exists(storage.PortableCopilotExecutablePath));
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            try { Directory.Delete(_tempRoot, recursive: true); } catch { }
        }
    }

    private static byte[] CreateMockZipWithCopilotExe(string payload)
    {
        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = archive.CreateEntry("copilot.exe");
            using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
            writer.Write(payload);
        }

        return ms.ToArray();
    }

    private static HttpClient CreateMockGitHubClient(byte[] zipBytes, string shaSumsText)
    {
        var releaseJson = """
        {
          "tag_name": "v1.5.0",
          "published_at": "2026-12-10T00:00:00Z",
          "assets": [
            {
              "name": "copilot-win32-x64.zip",
              "browser_download_url": "https://mock.local/copilot-win32-x64.zip"
            },
            {
              "name": "SHA256SUMS.txt",
              "browser_download_url": "https://mock.local/SHA256SUMS.txt"
            }
          ]
        }
        """;

        var handler = new FakeHttpMessageHandler(req =>
        {
            var url = req.RequestUri?.ToString() ?? string.Empty;
            if (url.Contains("/releases/latest", StringComparison.OrdinalIgnoreCase))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(releaseJson, Encoding.UTF8, "application/json")
                };
            }

            if (url.EndsWith("copilot-win32-x64.zip", StringComparison.OrdinalIgnoreCase))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(zipBytes)
                };
            }

            if (url.EndsWith("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(shaSumsText, Encoding.UTF8, "text/plain")
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        return new HttpClient(handler);
    }

    private static HttpClient CreateMockGitHubClientWithoutChecksums(byte[] zipBytes)
    {
        var releaseJson = """
        {
          "tag_name": "v1.5.0",
          "published_at": "2026-12-10T00:00:00Z",
          "assets": [
            {
              "name": "copilot-win32-x64.zip",
              "browser_download_url": "https://mock.local/copilot-win32-x64.zip"
            }
          ]
        }
        """;

        var handler = new FakeHttpMessageHandler(req =>
        {
            var url = req.RequestUri?.ToString() ?? string.Empty;
            if (url.Contains("/releases/latest", StringComparison.OrdinalIgnoreCase))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(releaseJson, Encoding.UTF8, "application/json")
                };
            }

            if (url.EndsWith("copilot-win32-x64.zip", StringComparison.OrdinalIgnoreCase))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(zipBytes)
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        return new HttpClient(handler);
    }

    private sealed class FakeHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
