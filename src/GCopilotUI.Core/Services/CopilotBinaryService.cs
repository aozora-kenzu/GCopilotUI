using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using GCopilotUI.Core.Models;
using GCopilotUI.Core.Services.Abstractions;

namespace GCopilotUI.Core.Services;

// Mengelola deteksi biner GitHub Copilot CLI, PowerShell 7, serta unduhan portable dengan verifikasi SHA-256
public sealed partial class CopilotBinaryService : ICopilotBinaryService
{
    private const string CopilotRepoOwner = "github";
    private const string CopilotRepoName = "copilot-cli";

    private readonly PortableStorageService _storage;
    private readonly LogService _logger;
    private readonly HttpClient _httpClient;

    public CopilotBinaryService(
        PortableStorageService storage,
        LogService logger,
        HttpClient? httpClient = null)
    {
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _httpClient = httpClient ?? CreateDefaultHttpClient();
    }

    public async Task<BinaryStatusInfo> DetectAsync(
        string? customPath = null,
        CancellationToken cancellationToken = default)
    {
        _storage.EnsureDirectories();

        var portablePath = _storage.PortableCopilotExecutablePath;
        var hasPortable = File.Exists(portablePath);
        var systemCandidates = FindAllExecutablesOnPath(["copilot.exe", "copilot.cmd", "copilot.bat"]);

        var candidates = new List<(string Path, BinarySourceKind Kind)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (hasPortable && seen.Add(portablePath))
        {
            candidates.Add((portablePath, BinarySourceKind.Portable));
        }

        if (!string.IsNullOrWhiteSpace(customPath))
        {
            var trimmedCustom = customPath.Trim();
            if (File.Exists(trimmedCustom) && seen.Add(trimmedCustom))
            {
                candidates.Add((trimmedCustom, BinarySourceKind.CustomPath));
            }
        }

        foreach (var sysPath in systemCandidates)
        {
            if (File.Exists(sysPath) && seen.Add(sysPath))
            {
                candidates.Add((sysPath, BinarySourceKind.SystemPath));
            }
        }

        var status = new BinaryStatusInfo
        {
            PortableBinaryPath = portablePath,
            HasPortableBinary = hasPortable,
            SourceKind = BinarySourceKind.None,
            ExecutablePath = string.Empty,
            IsInstalled = false
        };

        string? rejectedDiagnostic = null;
        foreach (var candidate in candidates)
        {
            var versionResult = await RunQuickCommandAsync(
                candidate.Path,
                "--version",
                cancellationToken).ConfigureAwait(false);

            if (IsValidVersionProbeResult(versionResult.ExitCode, versionResult.StdOut, versionResult.StdErr))
            {
                status.IsInstalled = true;
                status.SourceKind = candidate.Kind;
                status.ExecutablePath = candidate.Path;
                status.Version = ExtractVersionString(versionResult.StdOut);
                status.DiagnosticMessage = null;
                break;
            }

            var detail = string.IsNullOrWhiteSpace(versionResult.StdErr)
                ? versionResult.StdOut.Trim()
                : versionResult.StdErr.Trim();
            rejectedDiagnostic ??= string.IsNullOrWhiteSpace(detail)
                ? $"Candidate '{candidate.Path}' failed --version check (exit code {versionResult.ExitCode})."
                : detail;
            _logger.Debug("Binary", $"Skipping non-functional Copilot candidate '{candidate.Path}' (exit {versionResult.ExitCode}).");
        }

        if (!status.IsInstalled)
        {
            status.DiagnosticMessage = rejectedDiagnostic
                ?? "GitHub Copilot CLI binary was not found in portable data/bin or system PATH.";
        }

        // Cek ketersediaan PowerShell 7 (pwsh) yang direkomendasikan Copilot CLI di Windows
        var pwshPath = FindPowerShell7Path();
        if (!string.IsNullOrWhiteSpace(pwshPath))
        {
            status.HasPowerShell7 = true;
            status.PowerShellPath = pwshPath;
            var pwshVer = await RunQuickCommandAsync(pwshPath, "--version", cancellationToken).ConfigureAwait(false);
            status.PowerShellVersion = pwshVer.ExitCode == 0
                ? ExtractVersionString(pwshVer.StdOut)
                : "7.x";
        }
        else
        {
            var winPs = FindExecutableOnPath(["powershell.exe"]);
            status.HasPowerShell7 = false;
            status.PowerShellPath = winPs ?? string.Empty;
            status.PowerShellVersion = string.IsNullOrWhiteSpace(winPs) ? string.Empty : "Windows PowerShell 5.1";
        }

        return status;
    }

    public async Task<CopilotReleaseInfo?> GetLatestReleaseAsync(CancellationToken cancellationToken = default)
    {
        var apiUrl = $"https://api.github.com/repos/{CopilotRepoOwner}/{CopilotRepoName}/releases/latest";
        using var request = new HttpRequestMessage(HttpMethod.Get, apiUrl);
        using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        var root = doc.RootElement;

        var tagName = root.TryGetProperty("tag_name", out var tagEl) ? tagEl.GetString() ?? string.Empty : string.Empty;
        DateTimeOffset? publishedAt = null;
        if (root.TryGetProperty("published_at", out var pubEl) && pubEl.ValueKind == JsonValueKind.String &&
            DateTimeOffset.TryParse(pubEl.GetString(), out var parsedDate))
        {
            publishedAt = parsedDate;
        }

        string assetName = string.Empty;
        string downloadUrl = string.Empty;
        string checksumsUrl = string.Empty;

        if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assetsEl.EnumerateArray())
            {
                var name = asset.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? string.Empty : string.Empty;
                var url = asset.TryGetProperty("browser_download_url", out var uEl) ? uEl.GetString() ?? string.Empty : string.Empty;

                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(url))
                {
                    continue;
                }

                if (name.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("sha256", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
                {
                    checksumsUrl = url;
                    continue;
                }

                if (name.Equals("copilot-win32-x64.zip", StringComparison.OrdinalIgnoreCase))
                {
                    assetName = name;
                    downloadUrl = url;
                }
                else if (string.IsNullOrWhiteSpace(downloadUrl) &&
                         (name.Contains("win32-x64", StringComparison.OrdinalIgnoreCase) ||
                          name.Contains("windows-x64", StringComparison.OrdinalIgnoreCase) ||
                          name.Contains("win-x64", StringComparison.OrdinalIgnoreCase)) &&
                         (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ||
                          name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
                {
                    assetName = name;
                    downloadUrl = url;
                }
            }
        }

        if (string.IsNullOrWhiteSpace(downloadUrl))
        {
            return null;
        }

        return new CopilotReleaseInfo
        {
            TagName = tagName,
            Version = tagName.TrimStart('v', 'V'),
            AssetName = assetName,
            DownloadUrl = downloadUrl,
            ChecksumsUrl = checksumsUrl,
            PublishedAt = publishedAt
        };
    }

    public async Task<BinaryInstallResult> InstallOrUpdatePortableAsync(
        IProgress<BinaryDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        _storage.EnsureDirectories();
        var tempDir = Path.Combine(_storage.BinDirectory, $".tmp-{Guid.NewGuid():N}");

        try
        {
            progress?.Report(new BinaryDownloadProgress("Fetching latest GitHub Copilot CLI release metadata...", 5, 0, null));
            _logger.Info("Binary", "Querying latest GitHub Copilot CLI release...");

            var release = await GetLatestReleaseAsync(cancellationToken).ConfigureAwait(false);
            if (release is null)
            {
                return new BinaryInstallResult
                {
                    Success = false,
                    Message = "Could not find a compatible Windows x64 asset in github/copilot-cli releases."
                };
            }

            if (string.IsNullOrWhiteSpace(release.ChecksumsUrl))
            {
                _logger.Error("Binary", $"Release {release.TagName} does not publish SHA256SUMS.txt. Aborting installation.");
                return new BinaryInstallResult
                {
                    Success = false,
                    Message = "Release is missing SHA256SUMS.txt. Aborting installation for security."
                };
            }

            var safeAssetName = Path.GetFileName(release.AssetName);
            if (string.IsNullOrWhiteSpace(safeAssetName))
            {
                return new BinaryInstallResult
                {
                    Success = false,
                    Message = "Release asset filename is invalid."
                };
            }

            Directory.CreateDirectory(tempDir);
            var archivePath = Path.Combine(tempDir, safeAssetName);

            progress?.Report(new BinaryDownloadProgress($"Downloading {safeAssetName} ({release.TagName})...", 12, 0, null));
            _logger.Info("Binary", $"Downloading {safeAssetName} ({release.TagName})...");

            await DownloadFileWithProgressAsync(
                release.DownloadUrl,
                archivePath,
                progress,
                cancellationToken).ConfigureAwait(false);

            progress?.Report(new BinaryDownloadProgress("Computing SHA-256 hash...", 82, 0, null));
            var computedHash = await ComputeSha256HexAsync(archivePath, cancellationToken).ConfigureAwait(false);

            progress?.Report(new BinaryDownloadProgress("Verifying SHA-256 against SHA256SUMS.txt...", 86, 0, null));
            var sumsText = await _httpClient.GetStringAsync(release.ChecksumsUrl, cancellationToken).ConfigureAwait(false);
            var expectedHash = ParseSha256FromSums(sumsText, safeAssetName);

            if (string.IsNullOrWhiteSpace(expectedHash))
            {
                return new BinaryInstallResult
                {
                    Success = false,
                    Sha256Hash = computedHash,
                    Message = $"SHA256SUMS.txt did not contain an entry for {safeAssetName}."
                };
            }

            if (!string.Equals(expectedHash, computedHash, StringComparison.OrdinalIgnoreCase))
            {
                _logger.Error("Binary", $"SHA-256 mismatch for {safeAssetName}. Expected {expectedHash}, got {computedHash}.");
                return new BinaryInstallResult
                {
                    Success = false,
                    Sha256Hash = computedHash,
                    Message = "SHA-256 verification failed. Aborting installation for security."
                };
            }

            var checksumVerified = true;
            _logger.Info("Binary", $"SHA-256 verified ({computedHash[..12]}...).");

            progress?.Report(new BinaryDownloadProgress("Extracting portable copilot.exe...", 92, 0, null));
            var targetExe = _storage.PortableCopilotExecutablePath;
            var stagedExe = Path.Combine(tempDir, "copilot.staged.exe");

            if (release.AssetName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                using var zip = ZipFile.OpenRead(archivePath);
                var exeEntry = zip.Entries.FirstOrDefault(static e =>
                    e.Name.Equals("copilot.exe", StringComparison.OrdinalIgnoreCase));

                if (exeEntry is null)
                {
                    return new BinaryInstallResult
                    {
                        Success = false,
                        Sha256Hash = computedHash,
                        ChecksumVerified = checksumVerified,
                        Message = "Downloaded archive does not contain copilot.exe."
                    };
                }

                exeEntry.ExtractToFile(stagedExe, overwrite: true);
            }
            else
            {
                File.Copy(archivePath, stagedExe, overwrite: true);
            }

            // Biner yang sedang berjalan tidak bisa ditimpa, tetapi bisa di-rename; pindahkan dulu lalu pasang yang baru
            var oldExe = targetExe + ".old";
            var movedOld = false;
            if (File.Exists(targetExe))
            {
                File.Move(targetExe, oldExe, overwrite: true);
                movedOld = true;
            }

            try
            {
                File.Move(stagedExe, targetExe, overwrite: true);
            }
            catch
            {
                if (movedOld && !File.Exists(targetExe))
                {
                    File.Move(oldExe, targetExe, overwrite: true);
                }

                throw;
            }

            if (movedOld)
            {
                try { File.Delete(oldExe); } catch { /* masih dipakai proses lama; dibersihkan pada instalasi berikutnya */ }
            }

            progress?.Report(new BinaryDownloadProgress("Verifying installed binary...", 97, 0, null));
            var versionCheck = await RunQuickCommandAsync(targetExe, "--version", cancellationToken).ConfigureAwait(false);
            var installedVersion = versionCheck.ExitCode == 0
                ? ExtractVersionString(versionCheck.StdOut)
                : release.Version;

            progress?.Report(new BinaryDownloadProgress("Installation complete.", 100, 0, null));
            _logger.Info("Binary", $"Installed portable Copilot CLI {installedVersion} to data/bin/copilot.exe.");

            return new BinaryInstallResult
            {
                Success = true,
                InstalledPath = targetExe,
                Version = installedVersion,
                Sha256Hash = computedHash,
                ChecksumVerified = checksumVerified,
                Message = checksumVerified
                    ? $"Installed Copilot CLI {installedVersion} (SHA-256 verified)."
                    : $"Installed Copilot CLI {installedVersion}."
            };
        }
        catch (OperationCanceledException)
        {
            _logger.Warning("Binary", "Portable Copilot CLI download was cancelled.");
            return new BinaryInstallResult
            {
                Success = false,
                Message = "Download cancelled."
            };
        }
        catch (Exception ex)
        {
            _logger.Error("Binary", $"Failed to install portable Copilot CLI: {ex.Message}");
            return new BinaryInstallResult
            {
                Success = false,
                Message = $"Install failed: {ex.Message}"
            };
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                try
                {
                    Directory.Delete(tempDir, recursive: true);
                }
                catch
                {
                    // Abaikan sisa folder sementara
                }
            }
        }
    }

    // Menolak shim stub (misalnya VS Code copilot-shim yang mengembalikan exit code 127 "was not found")
    internal static bool IsValidVersionProbeResult(int exitCode, string stdOut, string stdErr)
    {
        if (exitCode != 0 || string.IsNullOrWhiteSpace(stdOut))
        {
            return false;
        }

        var combined = stdOut + "\n" + stdErr;
        if (combined.Contains("was not found", StringComparison.OrdinalIgnoreCase) ||
            combined.Contains("not recognized as", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return true;
    }

    // Prioritas resolusi biner: Portable -> CustomPath -> SystemPath (diuji di unit test)
    internal static (string? Path, BinarySourceKind Source) ResolveBinaryPriority(
        string portablePath,
        string? customPath,
        string? systemPath,
        Func<string, bool> fileExists)
    {
        if (!string.IsNullOrWhiteSpace(portablePath) && fileExists(portablePath))
        {
            return (portablePath, BinarySourceKind.Portable);
        }

        if (!string.IsNullOrWhiteSpace(customPath) && fileExists(customPath.Trim()))
        {
            return (customPath.Trim(), BinarySourceKind.CustomPath);
        }

        if (!string.IsNullOrWhiteSpace(systemPath) && fileExists(systemPath.Trim()))
        {
            return (systemPath.Trim(), BinarySourceKind.SystemPath);
        }

        return (null, BinarySourceKind.None);
    }

    // Parsing file SHA256SUMS.txt standar (format: "<64-hex>  <filename>" atau "<64-hex> *<filename>")
    internal static string? ParseSha256FromSums(string sumsContent, string assetFileName)
    {
        if (string.IsNullOrWhiteSpace(sumsContent) || string.IsNullOrWhiteSpace(assetFileName))
        {
            return null;
        }

        var lines = sumsContent.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#'))
            {
                continue;
            }

            var match = Sha256LineRegex().Match(line);
            if (!match.Success)
            {
                continue;
            }

            var hash = match.Groups[1].Value;
            var fileToken = match.Groups[2].Value.Trim().TrimStart('*');
            var fileNameOnly = Path.GetFileName(fileToken);

            if (fileToken.Equals(assetFileName, StringComparison.OrdinalIgnoreCase) ||
                fileNameOnly.Equals(assetFileName, StringComparison.OrdinalIgnoreCase))
            {
                return hash.ToLowerInvariant();
            }
        }

        return null;
    }

    internal static string ExtractVersionString(string rawOutput)
    {
        if (string.IsNullOrWhiteSpace(rawOutput))
        {
            return "unknown";
        }

        var semverMatch = SemVerRegex().Match(rawOutput);
        if (semverMatch.Success)
        {
            return semverMatch.Groups[1].Value;
        }

        var firstLine = rawOutput.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return string.IsNullOrWhiteSpace(firstLine) ? "unknown" : firstLine.Trim();
    }

    private async Task DownloadFileWithProgressAsync(
        string url,
        string destinationPath,
        IProgress<BinaryDownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        using var response = await _httpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        var totalBytes = response.Content.Headers.ContentLength;
        await using var sourceStream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using var targetStream = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);

        var buffer = new byte[81920];
        long totalRead = 0;
        int bytesRead;

        while ((bytesRead = await sourceStream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            await targetStream.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken).ConfigureAwait(false);
            totalRead += bytesRead;

            var pct = totalBytes is > 0
                ? 12.0 + ((double)totalRead / totalBytes.Value) * 68.0
                : 45.0;

            progress?.Report(new BinaryDownloadProgress(
                $"Downloading... ({totalRead / 1024d / 1024d:F1} MB)",
                Math.Clamp(pct, 12.0, 80.0),
                totalRead,
                totalBytes));
        }
    }

    private static async Task<string> ComputeSha256HexAsync(string filePath, CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(filePath);
        var hashBytes = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexStringLower(hashBytes);
    }

    private async Task<(int ExitCode, string StdOut, string StdErr)> RunQuickCommandAsync(
        string executablePath,
        string arguments,
        CancellationToken cancellationToken)
    {
        Process? process = null;
        try
        {
            var isBatch = executablePath.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) ||
                          executablePath.EndsWith(".bat", StringComparison.OrdinalIgnoreCase);

            var startInfo = new ProcessStartInfo
            {
                FileName = isBatch ? "cmd.exe" : executablePath,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true
            };

            if (isBatch)
            {
                startInfo.ArgumentList.Add("/d");
                startInfo.ArgumentList.Add("/c");
                startInfo.ArgumentList.Add(executablePath);
                if (!string.IsNullOrWhiteSpace(arguments))
                {
                    startInfo.ArgumentList.Add(arguments);
                }
            }
            else
            {
                startInfo.Arguments = arguments;
            }

            startInfo.Environment["COPILOT_HOME"] = _storage.CopilotHomeDirectory;
            startInfo.Environment["COPILOT_AUTO_UPDATE"] = "false";

            process = new Process { StartInfo = startInfo };
            if (!process.Start())
            {
                return (-1, string.Empty, "Failed to start process.");
            }

            // Tutup stdin langsung agar proses CLI tidak pernah menunggu input interaktif
            process.StandardInput.Close();

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(8));

            var stdOutTask = process.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            var stdErrTask = process.StandardError.ReadToEndAsync(timeoutCts.Token);

            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            return (process.ExitCode, await stdOutTask.ConfigureAwait(false), await stdErrTask.ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            TryKillProcessTree(process);
            return (-1, string.Empty, "Command timed out or was cancelled.");
        }
        catch (Exception ex)
        {
            TryKillProcessTree(process);
            return (-1, string.Empty, ex.Message);
        }
        finally
        {
            process?.Dispose();
        }
    }

    private static void TryKillProcessTree(Process? process)
    {
        if (process is null)
        {
            return;
        }

        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // Abaikan bila proses sudah berhenti
        }
    }

    private static string? FindPowerShell7Path()
    {
        var fromPath = FindExecutableOnPath(["pwsh.exe"]);
        if (!string.IsNullOrWhiteSpace(fromPath))
        {
            return fromPath;
        }

        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (!string.IsNullOrWhiteSpace(programFiles))
        {
            var candidate = Path.Combine(programFiles, "PowerShell", "7", "pwsh.exe");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static string? FindExecutableOnPath(string[] names) =>
        FindAllExecutablesOnPath(names).FirstOrDefault();

    private static List<string> FindAllExecutablesOnPath(string[] names)
    {
        var results = new List<string>();
        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathEnv))
        {
            return results;
        }

        var directories = pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        foreach (var dir in directories)
        {
            var cleanDir = dir.Trim().Trim('"');
            if (string.IsNullOrWhiteSpace(cleanDir) || !Directory.Exists(cleanDir))
            {
                continue;
            }

            foreach (var name in names)
            {
                var candidate = Path.Combine(cleanDir, name);
                if (File.Exists(candidate))
                {
                    results.Add(candidate);
                }
            }
        }

        return results;
    }

    private static HttpClient CreateDefaultHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("GCopilotUI", AppVersionInfo.CurrentVersion));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    [GeneratedRegex(@"^([0-9a-fA-F]{64})\s+(.+)$", RegexOptions.Compiled)]
    private static partial Regex Sha256LineRegex();

    [GeneratedRegex(@"(?:^|[\s(])v?(\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?)\b", RegexOptions.Compiled)]
    private static partial Regex SemVerRegex();
}
