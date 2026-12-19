using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using GCopilotUI.Core.Models;
using GCopilotUI.Core.Models.Acp;
using GCopilotUI.Core.Services.Abstractions;

namespace GCopilotUI.Core.Services;

// Client engine Agent Client Protocol (ACP) untuk mengelola proses GitHub Copilot CLI (--acp --stdio / --port)
public sealed class AcpClientService : IAcpClientService
{
    private const int AcpProtocolVersion = 1;
    private const int MaxAttachedFileBytes = 128 * 1024;
    private const int MaxAttachedImageBytes = 10 * 1024 * 1024;

    private static readonly Dictionary<string, string> ImageMimeTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".webp"] = "image/webp",
        [".gif"] = "image/gif",
        [".bmp"] = "image/bmp"
    };

    private readonly ICopilotAuthService _authService;
    private readonly McpConfigService _mcpConfigService;
    private readonly LogService _logger;

    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly ConcurrentDictionary<string, TaskCompletionSource<AcpRpcMessage>> _pendingRequests = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, byte> _sessionAllowedTools = new(StringComparer.OrdinalIgnoreCase);

    private Process? _process;
    private TcpClient? _tcpClient;
    private StreamWriter? _writer;
    private StreamReader? _reader;
    private CancellationTokenSource? _engineCts;
    private Task? _readLoopTask;
    private Task? _stderrLoopTask;

    private long _nextRequestId;
    private int? _activeProcessId;
    private volatile bool _isDisposed;
    private ToolApprovalPolicy _activeApprovalPolicy = ToolApprovalPolicy.AskEveryTime;

    public AcpClientService(
        ICopilotAuthService authService,
        McpConfigService mcpConfigService,
        LogService logger)
    {
        _authService = authService ?? throw new ArgumentNullException(nameof(authService));
        _mcpConfigService = mcpConfigService ?? throw new ArgumentNullException(nameof(mcpConfigService));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public AcpEngineState State { get; private set; } = AcpEngineState.Stopped;
    public string? ActiveExecutablePath { get; private set; }
    public int? ActiveProcessId => _activeProcessId;
    public AcpInitializeResult? ServerInfo { get; private set; }

    public event Action<AcpEngineState, string?>? StateChanged;
    public event Action<AcpSessionUpdate>? SessionUpdated;
    public event Action<string>? RawErrorReceived;

    public Func<AcpPermissionRequest, CancellationToken, Task<AcpPermissionDecision>>? PermissionHandler { get; set; }

    public void UpdateApprovalPolicy(ToolApprovalPolicy policy)
    {
        _activeApprovalPolicy = policy;
    }

    public void ResetSessionApprovals()
    {
        _sessionAllowedTools.Clear();
    }

    public async Task<AcpInitializeResult> StartAsync(
        string copilotExecutablePath,
        AppSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (string.IsNullOrWhiteSpace(copilotExecutablePath) || !File.Exists(copilotExecutablePath))
        {
            throw new FileNotFoundException("GitHub Copilot CLI executable was not found.", copilotExecutablePath);
        }

        await _lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await StopInternalAsync().ConfigureAwait(false);

            _activeApprovalPolicy = settings.ApprovalPolicy;
            _sessionAllowedTools.Clear();
            ActiveExecutablePath = copilotExecutablePath;
            SetState(AcpEngineState.Starting, "Launching GitHub Copilot CLI ACP server...");

            var args = BuildServerArguments(settings);
            var envVars = _authService.BuildChildEnvironmentVariables(settings);
            var isBatch = copilotExecutablePath.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) ||
                          copilotExecutablePath.EndsWith(".bat", StringComparison.OrdinalIgnoreCase);

            var startInfo = new ProcessStartInfo
            {
                FileName = isBatch ? "cmd.exe" : copilotExecutablePath,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = settings.TransportMode == AcpTransportMode.Stdio,
                RedirectStandardOutput = settings.TransportMode == AcpTransportMode.Stdio,
                RedirectStandardError = true,
                StandardErrorEncoding = Encoding.UTF8
            };

            if (settings.TransportMode == AcpTransportMode.Stdio)
            {
                startInfo.StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
                startInfo.StandardOutputEncoding = Encoding.UTF8;
            }

            if (isBatch)
            {
                startInfo.ArgumentList.Add("/d");
                startInfo.ArgumentList.Add("/c");
                startInfo.ArgumentList.Add(copilotExecutablePath);
            }

            foreach (var arg in args)
            {
                startInfo.ArgumentList.Add(arg);
            }

            // Bersihkan env auth yang saling bertentangan agar mode aktif selalu konsisten
            if (envVars.ContainsKey("COPILOT_PROVIDER_API_KEY") ||
                (_authService is CopilotAuthService concreteAuth && !string.IsNullOrWhiteSpace(concreteAuth.DetectPortableOAuthSession())))
            {
                startInfo.Environment.Remove("GH_TOKEN");
                startInfo.Environment.Remove("GITHUB_TOKEN");
                startInfo.Environment.Remove("COPILOT_GITHUB_TOKEN");
            }

            if (!envVars.ContainsKey("COPILOT_PROVIDER_API_KEY"))
            {
                startInfo.Environment.Remove("COPILOT_PROVIDER_TYPE");
                startInfo.Environment.Remove("COPILOT_PROVIDER_BASE_URL");
                startInfo.Environment.Remove("COPILOT_PROVIDER_API_KEY");
                startInfo.Environment.Remove("COPILOT_PROVIDER_WIRE_API");
            }

            foreach (var kv in envVars)
            {
                startInfo.Environment[kv.Key] = kv.Value;
            }

            _logger.Info("ACP", $"Starting Copilot CLI ({settings.TransportMode}): {Path.GetFileName(copilotExecutablePath)} {string.Join(' ', args)}");

            if (settings.TransportMode == AcpTransportMode.Tcp)
            {
                EnsurePortIsFree(Math.Clamp(settings.TcpPort, 1024, 65535));
            }

            var proc = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
            if (!proc.Start())
            {
                throw new InvalidOperationException("Failed to start Copilot CLI ACP process.");
            }

            _process = proc;
            _activeProcessId = proc.Id;
            _engineCts = new CancellationTokenSource();
            var engineToken = _engineCts.Token;

            _stderrLoopTask = Task.Run(() => ReadStderrLoopAsync(proc, engineToken), CancellationToken.None);

            if (settings.TransportMode == AcpTransportMode.Tcp)
            {
                var port = Math.Clamp(settings.TcpPort, 1024, 65535);
                var tcpClient = await ConnectTcpWithRetryAsync(port, proc, cancellationToken).ConfigureAwait(false);
                _tcpClient = tcpClient;
                var stream = tcpClient.GetStream();
                _reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
                _writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), leaveOpen: true)
                {
                    AutoFlush = true,
                    NewLine = "\n"
                };
            }
            else
            {
                _reader = proc.StandardOutput;
                _writer = proc.StandardInput;
                _writer.AutoFlush = true;
                _writer.NewLine = "\n";
            }

            _readLoopTask = Task.Run(() => ReadProtocolLoopAsync(_reader, engineToken), CancellationToken.None);

            // Handshake initialize resmi ACP
            var initParams = new JsonObject
            {
                ["protocolVersion"] = AcpProtocolVersion,
                ["clientCapabilities"] = new JsonObject(),
                ["clientInfo"] = new JsonObject
                {
                    ["name"] = "GCopilotUI",
                    ["version"] = AppVersionInfo.CurrentVersion
                }
            };

            var initResponse = await SendRequestAsync("initialize", initParams, TimeSpan.FromSeconds(25), cancellationToken).ConfigureAwait(false);
            ServerInfo = ParseInitializeResult(initResponse.Result);

            SetState(AcpEngineState.Running, $"Connected to {ServerInfo.AgentName} ({settings.TransportMode}).");
            _logger.Info("ACP", $"ACP initialized (protocol v{ServerInfo.ProtocolVersion}, PID {proc.Id}).");

            return ServerInfo;
        }
        catch (Exception ex)
        {
            _logger.Error("ACP", $"Failed to start ACP engine: {ex.Message}");
            await StopInternalAsync().ConfigureAwait(false);
            SetState(AcpEngineState.Error, ex.Message);
            throw;
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        await _lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await StopInternalAsync().ConfigureAwait(false);
            SetState(AcpEngineState.Stopped, "ACP engine stopped.");
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public async Task<AcpNewSessionResult> NewSessionAsync(
        string workingDirectory,
        IEnumerable<McpServerConfig> mcpServers,
        CancellationToken cancellationToken = default)
    {
        EnsureRunning();

        var fallbackDir = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(fallbackDir) || !Directory.Exists(fallbackDir))
        {
            fallbackDir = Path.GetTempPath();
        }

        var resolvedCwd = string.IsNullOrWhiteSpace(workingDirectory) || !Directory.Exists(workingDirectory)
            ? fallbackDir
            : Path.GetFullPath(workingDirectory);

        var mcpPayload = _mcpConfigService.BuildAcpMcpServersPayload(mcpServers);
        var sessionParams = new JsonObject
        {
            ["cwd"] = resolvedCwd,
            ["mcpServers"] = mcpPayload
        };

        _logger.Info("ACP", $"Creating ACP session in workspace: {resolvedCwd} ({mcpPayload.Count} MCP server(s)).");
        var response = await SendRequestAsync("session/new", sessionParams, TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false);

        var result = ParseNewSessionResult(response.Result);
        if (string.IsNullOrWhiteSpace(result.SessionId))
        {
            throw new InvalidOperationException("ACP server returned an empty sessionId for session/new.");
        }

        _logger.Info("ACP", $"ACP session ready: {result.SessionId}");
        return result;
    }

    public async Task<AcpPromptResult> SendPromptAsync(
        string sessionId,
        string promptText,
        IEnumerable<string>? attachedFiles = null,
        CancellationToken cancellationToken = default)
    {
        EnsureRunning();

        if (string.IsNullOrWhiteSpace(sessionId))
        {
            throw new ArgumentException("ACP sessionId cannot be empty.", nameof(sessionId));
        }

        var promptBlocks = BuildPromptContentBlocks(promptText, attachedFiles);
        if ((promptText ?? string.Empty).TrimStart().StartsWith('/') &&
            attachedFiles is not null && attachedFiles.Any(static f => !string.IsNullOrWhiteSpace(f)))
        {
            const string note = "Slash commands are sent as a single text block; attached files were not included.";
            _logger.Warning("ACP", note);
            RawErrorReceived?.Invoke(note);
        }
        var promptParams = new JsonObject
        {
            ["sessionId"] = sessionId,
            ["prompt"] = promptBlocks
        };

        var response = await SendRequestAsync("session/prompt", promptParams, TimeSpan.FromMinutes(15), cancellationToken).ConfigureAwait(false);

        var stopReason = "end_turn";
        if (response.Result is { ValueKind: JsonValueKind.Object } resObj &&
            resObj.TryGetProperty("stopReason", out var srEl) &&
            srEl.ValueKind == JsonValueKind.String)
        {
            stopReason = srEl.GetString() ?? "end_turn";
        }

        return new AcpPromptResult { StopReason = stopReason };
    }

    public async Task CancelSessionAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        if (State != AcpEngineState.Running || string.IsNullOrWhiteSpace(sessionId))
        {
            return;
        }

        var notification = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["method"] = "session/cancel",
            ["params"] = new JsonObject
            {
                ["sessionId"] = sessionId
            }
        };

        _logger.Info("ACP", $"Sending session/cancel for session {sessionId}.");
        await WriteJsonLineAsync(notification.ToJsonString(), cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        if (_isDisposed)
        {
            return;
        }

        await _lifecycleLock.WaitAsync().ConfigureAwait(false);
        try
        {
            _isDisposed = true;
            await StopInternalAsync().ConfigureAwait(false);
        }
        finally
        {
            _lifecycleLock.Release();
            _lifecycleLock.Dispose();
            _writeLock.Dispose();
        }
    }

    public void KillProcessImmediate()
    {
        try
        {
            var proc = _process;
            if (proc is not null && !proc.HasExited)
            {
                proc.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // Abaikan error saat emergency process exit cleanup
        }
        finally
        {
            _activeProcessId = null;
        }
    }

    // Membangun argumen CLI startup server ACP secara deterministik (dapat diuji unit test)
    internal static List<string> BuildServerArguments(AppSettings settings)
    {
        var args = new List<string> { "--acp" };

        if (settings.TransportMode == AcpTransportMode.Tcp)
        {
            var port = Math.Clamp(settings.TcpPort, 1024, 65535);
            args.Add("--port");
            args.Add(port.ToString());
        }
        else
        {
            args.Add("--stdio");
        }

        if (!string.IsNullOrWhiteSpace(settings.DefaultModel))
        {
            args.Add("--model");
            args.Add(settings.DefaultModel.Trim());
        }

        if (!string.IsNullOrWhiteSpace(settings.DefaultReasoningEffort))
        {
            var normalizedEffort = settings.DefaultReasoningEffort.Trim().ToLowerInvariant();
            if (normalizedEffort is "low" or "medium" or "high" or "xhigh" or "max")
            {
                args.Add($"--effort={normalizedEffort}");
            }
        }

        if (!string.IsNullOrWhiteSpace(settings.AvailableTools))
        {
            args.Add($"--available-tools={settings.AvailableTools.Trim()}");
        }

        if (!string.IsNullOrWhiteSpace(settings.ExcludedTools))
        {
            args.Add($"--excluded-tools={settings.ExcludedTools.Trim()}");
        }

        if (settings.EnableSandbox)
        {
            args.Add("--sandbox");
        }

        if (settings.AdditionalDirectories is { Count: > 0 })
        {
            foreach (var dir in settings.AdditionalDirectories
                         .Where(static d => !string.IsNullOrWhiteSpace(d) && Directory.Exists(d))
                         .Select(static d => Path.GetFullPath(d.Trim()))
                         .Distinct(StringComparer.OrdinalIgnoreCase))
            {
                args.Add("--add-dir");
                args.Add(dir);
            }
        }

        return args;
    }

    internal static JsonArray BuildPromptContentBlocks(string promptText, IEnumerable<string>? attachedFiles)
    {
        var blocks = new JsonArray();
        var trimmed = (promptText ?? string.Empty).Trim();

        // Sesuai dokumentasi ACP Copilot CLI: slash command harus dikirim sebagai 1 text block tunggal
        if (trimmed.StartsWith('/'))
        {
            blocks.Add(new JsonObject
            {
                ["type"] = "text",
                ["text"] = trimmed
            });
            return blocks;
        }

        if (attachedFiles is not null)
        {
            foreach (var filePath in attachedFiles.Where(static f => !string.IsNullOrWhiteSpace(f)))
            {
                var contextBlock = TryReadAttachedFileBlock(filePath);
                if (contextBlock is not null)
                {
                    blocks.Add(contextBlock);
                }
            }
        }

        blocks.Add(new JsonObject
        {
            ["type"] = "text",
            ["text"] = promptText ?? string.Empty
        });

        return blocks;
    }

    private static JsonObject? TryReadAttachedFileBlock(string filePath)
    {
        try
        {
            if (Directory.Exists(filePath))
            {
                var fullDir = Path.GetFullPath(filePath);
                var entries = Directory.EnumerateFileSystemEntries(fullDir)
                    .Take(40)
                    .Select(p => Directory.Exists(p) ? $"[DIR]  {Path.GetFileName(p)}" : $"[FILE] {Path.GetFileName(p)}")
                    .ToList();

                var listing = entries.Count == 0
                    ? "(empty directory)"
                    : string.Join('\n', entries);

                return new JsonObject
                {
                    ["type"] = "text",
                    ["text"] = $"[Attached Folder: {fullDir}]\nTop-level entries ({entries.Count}):\n{listing}"
                };
            }

            if (!File.Exists(filePath))
            {
                return null;
            }

            var info = new FileInfo(filePath);
            var ext = Path.GetExtension(filePath);
            if (ImageMimeTypes.TryGetValue(ext, out var mimeType))
            {
                if (info.Length > MaxAttachedImageBytes)
                {
                    return new JsonObject
                    {
                        ["type"] = "text",
                        ["text"] = $"[Attached Image Too Large (>10 MB): {filePath} ({info.Length} bytes)]"
                    };
                }

                var imageBytes = File.ReadAllBytes(filePath);
                return new JsonObject
                {
                    ["type"] = "image",
                    ["mimeType"] = mimeType,
                    ["data"] = Convert.ToBase64String(imageBytes)
                };
            }

            byte[] content;
            var truncated = false;
            using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                var buffer = new byte[MaxAttachedFileBytes];
                var total = 0;
                int read;
                while (total < buffer.Length && (read = fs.Read(buffer, total, buffer.Length - total)) > 0)
                {
                    total += read;
                }

                truncated = total == buffer.Length && fs.ReadByte() >= 0;
                content = buffer.AsSpan(0, total).ToArray();
            }

            if (content.AsSpan(0, Math.Min(4096, content.Length)).IndexOf((byte)0) >= 0)
            {
                return new JsonObject
                {
                    ["type"] = "text",
                    ["text"] = $"[Attached Binary File Skipped: {filePath} ({info.Length} bytes)]"
                };
            }

            var body = Encoding.UTF8.GetString(content);
            if (truncated)
            {
                body += "\n... (file truncated at 128 KB)";
            }

            var fence = "~~~~";
            while (body.Contains(fence, StringComparison.Ordinal))
            {
                fence += "~~";
            }

            return new JsonObject
            {
                ["type"] = "text",
                ["text"] = $"[Attached File: {filePath}]\n{fence}\n{body}\n{fence}"
            };
        }
        catch (Exception ex)
        {
            return new JsonObject
            {
                ["type"] = "text",
                ["text"] = $"[Attachment could not be read: {filePath} ({ex.GetType().Name})]"
            };
        }
    }

    private async Task<AcpRpcMessage> SendRequestAsync(
        string method,
        JsonObject parameters,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var id = Interlocked.Increment(ref _nextRequestId);
        var idKey = id.ToString();

        var tcs = new TaskCompletionSource<AcpRpcMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingRequests[idKey] = tcs;

        var payload = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id,
            ["method"] = method,
            ["params"] = parameters
        };

        try
        {
            await WriteJsonLineAsync(payload.ToJsonString(), cancellationToken).ConfigureAwait(false);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(timeout);

            using var reg = timeoutCts.Token.Register(() =>
            {
                tcs.TrySetCanceled(timeoutCts.Token);
            });

            var response = await tcs.Task.ConfigureAwait(false);
            if (response.Error is not null)
            {
                throw new InvalidOperationException($"ACP {method} error ({response.Error.Code}): {response.Error.Message}");
            }

            return response;
        }
        finally
        {
            _pendingRequests.TryRemove(idKey, out _);
        }
    }

    private async Task WriteJsonLineAsync(string jsonLine, CancellationToken cancellationToken)
    {
        if (_isDisposed)
        {
            throw new ObjectDisposedException(nameof(AcpClientService));
        }

        var writer = _writer;
        if (writer is null)
        {
            throw new InvalidOperationException("ACP transport stream is not open.");
        }

        try
        {
            await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            throw new InvalidOperationException("ACP engine has been disposed.");
        }

        try
        {
            await writer.WriteLineAsync(jsonLine.AsMemory(), cancellationToken).ConfigureAwait(false);
            await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (!_isDisposed)
            {
                try
                {
                    _writeLock.Release();
                }
                catch (ObjectDisposedException)
                {
                    // Abaikan bila engine sedang di-dispose
                }
            }
        }
    }

    private async Task ReadProtocolLoopAsync(StreamReader reader, CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                if (line is null)
                {
                    break;
                }

                if (!AcpProtocolParser.TryParseRpcLine(line, out var message) || message is null)
                {
                    if (!string.IsNullOrWhiteSpace(line))
                    {
                        _logger.Debug("ACP", $"Non-RPC stdout: {line}");
                    }
                    continue;
                }

                switch (message.Kind)
                {
                    case AcpRpcMessageKind.Response:
                        if (!string.IsNullOrWhiteSpace(message.IdKey) &&
                            _pendingRequests.TryRemove(message.IdKey, out var pending))
                        {
                            pending.TrySetResult(message);
                        }
                        break;

                    case AcpRpcMessageKind.Notification:
                        HandleNotification(message);
                        break;

                    case AcpRpcMessageKind.InboundRequest:
                        _ = Task.Run(() => HandleInboundRequestAsync(message, cancellationToken), CancellationToken.None);
                        break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Normal saat shutdown
        }
        catch (Exception ex)
        {
            _logger.Error("ACP", $"Protocol reader interrupted: {ex.Message}");
            RawErrorReceived?.Invoke(ex.Message);
        }
        finally
        {
            FailAllPendingRequests("ACP connection closed.");
            if (!cancellationToken.IsCancellationRequested && State == AcpEngineState.Running)
            {
                SetState(AcpEngineState.Error, "Copilot CLI ACP process exited unexpectedly.");
            }
        }
    }

    private void HandleNotification(AcpRpcMessage message)
    {
        if (!string.Equals(message.Method, "session/update", StringComparison.OrdinalIgnoreCase) ||
            message.Params is null)
        {
            return;
        }

        var update = AcpProtocolParser.ParseSessionUpdate(message.Params.Value);
        if (update is not null)
        {
            SessionUpdated?.Invoke(update);
        }
    }

    private async Task HandleInboundRequestAsync(AcpRpcMessage message, CancellationToken cancellationToken)
    {
        if (message.RawId is null)
        {
            return;
        }

        try
        {
            if (string.Equals(message.Method, "session/request_permission", StringComparison.OrdinalIgnoreCase) &&
                message.Params is not null)
            {
                var request = AcpProtocolParser.ParsePermissionRequest(
                    message.IdKey ?? string.Empty,
                    message.RawId,
                    message.Params.Value);

                if (request is null)
                {
                    var cancelJson = AcpProtocolParser.BuildPermissionResponseJson(
                        message.RawId.Value,
                        new AcpPermissionRequest(),
                        AcpPermissionDecision.Cancelled());
                    await WriteJsonLineAsync(cancelJson, cancellationToken).ConfigureAwait(false);
                    return;
                }

                var decision = await EvaluatePermissionAsync(request, cancellationToken).ConfigureAwait(false);
                var responseJson = AcpProtocolParser.BuildPermissionResponseJson(message.RawId.Value, request, decision);
                await WriteJsonLineAsync(responseJson, cancellationToken).ConfigureAwait(false);
                return;
            }

            // Method server->client lain yang tidak diaktifkan di clientCapabilities
            var unsupportedJson = AcpProtocolParser.BuildMethodNotFoundResponseJson(message.RawId.Value, message.Method);
            await WriteJsonLineAsync(unsupportedJson, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.Error("ACP", $"Failed handling inbound request '{message.Method}': {ex.Message}");
        }
    }

    internal static string BuildSessionApprovalKey(AcpPermissionRequest request)
    {
        var sessionScope = string.IsNullOrWhiteSpace(request.SessionId) ? "default" : request.SessionId.Trim();
        var kind = (request.ToolCall.Kind ?? string.Empty).Trim().ToLowerInvariant();
        var title = (request.ToolCall.Title ?? string.Empty).Trim();

        // Operasi baca saja boleh berbagi izin per judul; semua operasi lain (edit/delete/fetch/dll.) wajib menyertakan InputSummary
        if (kind is "read" or "search" or "think")
        {
            return $"{sessionScope}|{kind}|{title}";
        }

        return $"{sessionScope}|{kind}|{title}|{request.ToolCall.InputSummary}";
    }

    private async Task<AcpPermissionDecision> EvaluatePermissionAsync(
        AcpPermissionRequest request,
        CancellationToken cancellationToken)
    {
        var toolKey = BuildSessionApprovalKey(request);

        // Kebijakan otomatis berdasarkan pengaturan pengguna
        if (_activeApprovalPolicy == ToolApprovalPolicy.AutoApprove)
        {
            _logger.Info("ACP", $"Auto-approved tool request: {request.ToolCall.Title}");
            return AcpPermissionDecision.SelectOption(AcpPermissionDecisionKind.AllowOnce, null);
        }

        if (_activeApprovalPolicy == ToolApprovalPolicy.ReadOnlyAuto && request.IsReadOnlyOperation)
        {
            _logger.Info("ACP", $"Auto-approved read-only tool: {request.ToolCall.Title}");
            return AcpPermissionDecision.SelectOption(AcpPermissionDecisionKind.AllowOnce, null);
        }

        if (_sessionAllowedTools.ContainsKey(toolKey))
        {
            _logger.Info("ACP", $"Approved via session allowlist: {request.ToolCall.Title}");
            return AcpPermissionDecision.SelectOption(AcpPermissionDecisionKind.AllowSession, null);
        }

        var handler = PermissionHandler;
        if (handler is null)
        {
            _logger.Warning("ACP", $"No UI permission handler registered; denying '{request.ToolCall.Title}'.");
            return AcpPermissionDecision.Cancelled();
        }

        var decision = await handler(request, cancellationToken).ConfigureAwait(false);
        if (decision.Kind == AcpPermissionDecisionKind.AllowSession)
        {
            _sessionAllowedTools.TryAdd(toolKey, 0);
        }

        _logger.Info("ACP", $"Permission decision for '{request.ToolCall.Title}': {decision.Kind}");
        return decision;
    }

    private async Task ReadStderrLoopAsync(Process process, CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var line = await process.StandardError.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                if (line is null)
                {
                    break;
                }

                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                var masked = SecretMasker.Mask(line);
                _logger.Warning("CopilotCLI", masked);
                RawErrorReceived?.Invoke(masked);
            }
        }
        catch (OperationCanceledException)
        {
            // Normal saat shutdown
        }
        catch
        {
            // Abaikan error saat stream stderr ditutup
        }
    }

    private static void EnsurePortIsFree(int port)
    {
        // Cegah tersambung ke proses lain/lama yang sudah memakai port ACP TCP
        try
        {
            var listener = new TcpListener(System.Net.IPAddress.Loopback, port);
            listener.Start();
            listener.Stop();
        }
        catch (SocketException)
        {
            throw new InvalidOperationException($"TCP port {port} is already in use. Choose another ACP port.");
        }
    }

    private static async Task<TcpClient> ConnectTcpWithRetryAsync(
        int port,
        Process process,
        CancellationToken cancellationToken)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(12);
        Exception? lastError = null;

        while (DateTimeOffset.UtcNow < deadline && !cancellationToken.IsCancellationRequested)
        {
            if (process.HasExited)
            {
                throw new InvalidOperationException($"Copilot CLI TCP server exited early with code {process.ExitCode}.");
            }

            var client = new TcpClient();
            try
            {
                await client.ConnectAsync("127.0.0.1", port, cancellationToken).ConfigureAwait(false);
                return client;
            }
            catch (Exception ex)
            {
                client.Dispose();
                lastError = ex;
                await Task.Delay(250, cancellationToken).ConfigureAwait(false);
            }
        }

        throw new TimeoutException($"Timed out connecting to Copilot CLI ACP TCP port {port}: {lastError?.Message}");
    }

    private static AcpInitializeResult ParseInitializeResult(JsonElement? resultEl)
    {
        var info = new AcpInitializeResult();
        if (resultEl is not { ValueKind: JsonValueKind.Object } obj)
        {
            return info;
        }

        if (obj.TryGetProperty("protocolVersion", out var pv) && pv.TryGetInt32(out var ver))
        {
            info.ProtocolVersion = ver;
        }

        if (obj.TryGetProperty("agentInfo", out var agentEl) && agentEl.ValueKind == JsonValueKind.Object)
        {
            if (agentEl.TryGetProperty("name", out var nEl) && !string.IsNullOrWhiteSpace(nEl.GetString()))
            {
                info.AgentName = nEl.GetString()!;
            }

            if (agentEl.TryGetProperty("version", out var vEl) && !string.IsNullOrWhiteSpace(vEl.GetString()))
            {
                info.AgentVersion = vEl.GetString()!;
            }
        }

        return info;
    }

    private static AcpNewSessionResult ParseNewSessionResult(JsonElement? resultEl)
    {
        var info = new AcpNewSessionResult();
        if (resultEl is not { ValueKind: JsonValueKind.Object } obj)
        {
            return info;
        }

        if (obj.TryGetProperty("sessionId", out var sidEl) && sidEl.ValueKind == JsonValueKind.String)
        {
            info.SessionId = sidEl.GetString() ?? string.Empty;
        }

        if (obj.TryGetProperty("models", out var modelsEl) && modelsEl.ValueKind == JsonValueKind.Object)
        {
            if (modelsEl.TryGetProperty("currentModelId", out var curEl) && curEl.ValueKind == JsonValueKind.String)
            {
                info.CurrentModel = curEl.GetString() ?? string.Empty;
            }

            if (modelsEl.TryGetProperty("availableModels", out var availEl) && availEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var m in availEl.EnumerateArray())
                {
                    if (m.ValueKind == JsonValueKind.Object &&
                        m.TryGetProperty("modelId", out var midEl) &&
                        !string.IsNullOrWhiteSpace(midEl.GetString()))
                    {
                        info.AvailableModels.Add(midEl.GetString()!);
                    }
                    else if (m.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(m.GetString()))
                    {
                        info.AvailableModels.Add(m.GetString()!);
                    }
                }
            }
        }

        return info;
    }

    private void EnsureRunning()
    {
        if (State != AcpEngineState.Running || _writer is null)
        {
            throw new InvalidOperationException("Copilot CLI ACP engine is not running.");
        }
    }

    private async Task StopInternalAsync()
    {
        var cts = _engineCts;
        _engineCts = null;
        if (cts is not null)
        {
            try
            {
                await cts.CancelAsync().ConfigureAwait(false);
            }
            catch
            {
                // Abaikan error cancel
            }
            cts.Dispose();
        }

        try
        {
            _writer?.Close();
        }
        catch
        {
            // Abaikan error penutupan stream
        }

        try
        {
            _tcpClient?.Dispose();
        }
        catch
        {
            // Abaikan
        }

        _writer = null;
        _reader = null;
        _tcpClient = null;

        var readLoop = _readLoopTask;
        var stderrLoop = _stderrLoopTask;

        var proc = _process;
        _process = null;
        _activeProcessId = null;
        if (proc is not null)
        {
            try
            {
                if (!proc.HasExited)
                {
                    using var waitCts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                    try
                    {
                        await proc.WaitForExitAsync(waitCts.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        proc.Kill(entireProcessTree: true);
                    }
                }
            }
            catch
            {
                try
                {
                    if (!proc.HasExited)
                    {
                        proc.Kill(entireProcessTree: true);
                    }
                }
                catch
                {
                    // Abaikan jika proses sudah berhenti
                }
            }
            finally
            {
                proc.Dispose();
            }
        }

        foreach (var loopTask in new[] { readLoop, stderrLoop })
        {
            if (loopTask is not null && !loopTask.IsCompleted)
            {
                try
                {
                    await loopTask.WaitAsync(TimeSpan.FromMilliseconds(800)).ConfigureAwait(false);
                }
                catch
                {
                    // Abaikan timeout saat loop reader berhenti
                }
            }
        }

        _readLoopTask = null;
        _stderrLoopTask = null;
        ServerInfo = null;
        FailAllPendingRequests("ACP engine stopped.");
    }

    private void FailAllPendingRequests(string reason)
    {
        foreach (var kv in _pendingRequests)
        {
            if (_pendingRequests.TryRemove(kv.Key, out var tcs))
            {
                tcs.TrySetException(new InvalidOperationException(reason));
            }
        }
    }

    private void SetState(AcpEngineState nextState, string? detail)
    {
        State = nextState;
        StateChanged?.Invoke(nextState, detail);
    }
}
