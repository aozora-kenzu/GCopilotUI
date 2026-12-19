using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using GCopilotUI.Core.Models;
using GCopilotUI.Core.Services.Abstractions;

namespace GCopilotUI.Core.Services;

// Mengelola pemeriksaan status login Copilot CLI, GitHub OAuth Device Flow tanpa terminal, PAT & BYOK via DPAPI
public sealed partial class CopilotAuthService : ICopilotAuthService
{
    private static readonly JsonDocumentOptions JsoncReadOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private readonly PortableStorageService _storage;
    private readonly ISecretStore _secretStore;
    private readonly LogService _logger;

    public CopilotAuthService(
        PortableStorageService storage,
        ISecretStore secretStore,
        LogService logger)
    {
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _secretStore = secretStore ?? throw new ArgumentNullException(nameof(secretStore));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<AuthStatusInfo> CheckAuthStatusAsync(
        BinaryStatusInfo binaryStatus,
        AppSettings settings,
        CancellationToken cancellationToken = default)
    {
        var hasPat = _secretStore.HasSecret(DpapiSecretStore.GitHubPatKey);
        var hasByokKey = _secretStore.HasSecret(DpapiSecretStore.ByokApiKey);
        var byokReady = settings.Byok.Enabled &&
                        hasByokKey &&
                        !string.IsNullOrWhiteSpace(settings.Byok.BaseUrl);

        var oauthAccount = DetectPortableOAuthSession();

        // Jika belum ketemu di file lokal COPILOT_HOME dan biner ada, lakukan probe cepat non-interaktif
        if (string.IsNullOrWhiteSpace(oauthAccount) && binaryStatus.IsInstalled)
        {
            oauthAccount = await ProbeCliAuthStatusAsync(binaryStatus.ExecutablePath, cancellationToken).ConfigureAwait(false);
        }

        var hasOAuth = !string.IsNullOrWhiteSpace(oauthAccount);
        var envTokenPresent = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GH_TOKEN")) ||
                              !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GITHUB_TOKEN")) ||
                              !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("COPILOT_GITHUB_TOKEN"));

        var status = new AuthStatusInfo
        {
            HasStoredPat = hasPat,
            HasStoredByokKey = hasByokKey,
            HasOAuthSession = hasOAuth
        };

        // Evaluasi mode aktif menggunakan resolver tunggal yang konsisten dengan BuildChildEnvironmentVariables
        var effectiveMode = ResolveEffectiveAuthMode(settings, hasOAuth, hasPat, byokReady, envTokenPresent);

        switch (effectiveMode)
        {
            case AuthMode.ByokProvider:
                status.IsAuthenticated = true;
                status.ActiveMode = AuthMode.ByokProvider;
                status.AccountLabel = $"BYOK ({settings.Byok.ProviderType})";
                status.Detail = $"Using custom provider endpoint {settings.Byok.BaseUrl}.";
                return status;

            case AuthMode.FineGrainedPat when hasPat:
                status.IsAuthenticated = true;
                status.ActiveMode = AuthMode.FineGrainedPat;
                status.AccountLabel = "GitHub PAT (DPAPI)";
                status.Detail = "Encrypted Fine-Grained Personal Access Token is configured.";
                return status;

            case AuthMode.FineGrainedPat:
                status.IsAuthenticated = true;
                status.ActiveMode = AuthMode.FineGrainedPat;
                status.AccountLabel = "Environment Token";
                status.Detail = "GitHub token detected in process environment variables.";
                return status;

            case AuthMode.OAuthDeviceFlow:
                status.IsAuthenticated = true;
                status.ActiveMode = AuthMode.OAuthDeviceFlow;
                status.AccountLabel = oauthAccount!;
                status.Detail = "Authenticated via GitHub OAuth session in portable COPILOT_HOME.";
                return status;

            default:
                status.IsAuthenticated = false;
                status.ActiveMode = AuthMode.None;
                status.AccountLabel = "Not Signed In";
                status.Detail = "Sign in with GitHub Device Code, configure a Fine-Grained PAT, or enable a BYOK provider.";
                return status;
        }
    }

    public async Task<DeviceLoginResult> RunDeviceCodeLoginAsync(
        string copilotExecutablePath,
        Action<DeviceCodeInfo> onDeviceCodeReceived,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(copilotExecutablePath) || !File.Exists(copilotExecutablePath))
        {
            return new DeviceLoginResult
            {
                Success = false,
                Message = "Copilot CLI executable was not found."
            };
        }

        _storage.EnsureDirectories();
        _logger.Info("Auth", "Starting headless GitHub Copilot CLI Device Code login...");

        using var process = new Process
        {
            StartInfo = CreateCliStartInfo(copilotExecutablePath, "login --device-code")
        };

        process.StartInfo.Environment["COPILOT_HOME"] = _storage.CopilotHomeDirectory;
        process.StartInfo.Environment["COPILOT_AUTO_UPDATE"] = "false";
        process.StartInfo.Environment["NO_COLOR"] = "1";
        process.StartInfo.Environment["BROWSER"] = "none";

        var buffer = new StringBuilder();
        var codeDispatched = false;
        var sync = new object();

        void HandleChunk(string? line)
        {
            if (string.IsNullOrEmpty(line))
            {
                return;
            }

            var clean = StripAnsiCodes(line);
            _logger.Debug("Auth", clean);

            lock (sync)
            {
                buffer.AppendLine(clean);
                if (!codeDispatched && TryParseDeviceCode(buffer.ToString(), out var uri, out var code))
                {
                    codeDispatched = true;
                    onDeviceCodeReceived(new DeviceCodeInfo
                    {
                        VerificationUri = uri,
                        UserCode = code,
                        RawOutput = buffer.ToString()
                    });
                }
            }
        }

        process.OutputDataReceived += (_, e) => HandleChunk(e.Data);
        process.ErrorDataReceived += (_, e) => HandleChunk(e.Data);

        try
        {
            if (!process.Start())
            {
                return new DeviceLoginResult { Success = false, Message = "Failed to launch copilot login process." };
            }

            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            // Kirim newline sekali bila CLI meminta konfirmasi tekan Enter untuk device flow
            try
            {
                await process.StandardInput.WriteLineAsync().ConfigureAwait(false);
                await process.StandardInput.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                // Abaikan bila stdin sudah ditutup oleh child process
            }

            using var reg = cancellationToken.Register(() =>
            {
                try
                {
                    if (!process.HasExited)
                    {
                        process.Kill(entireProcessTree: true);
                    }
                }
                catch
                {
                    // Abaikan error saat kill pada pembatalan
                }
            });

            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);

            if (process.ExitCode == 0)
            {
                var account = DetectPortableOAuthSession();
                if (string.IsNullOrWhiteSpace(account))
                {
                    var match = LoggedInUserRegex().Match(buffer.ToString());
                    account = match.Success ? match.Groups[1].Value : "GitHub OAuth";
                }
                _logger.Info("Auth", $"GitHub Device Code login succeeded ({account}).");
                return new DeviceLoginResult
                {
                    Success = true,
                    AccountLabel = account,
                    Message = "Signed in to GitHub Copilot CLI successfully."
                };
            }

            return new DeviceLoginResult
            {
                Success = false,
                Message = $"Login process exited with code {process.ExitCode}. Check Live Logs for details."
            };
        }
        catch (OperationCanceledException)
        {
            _logger.Warning("Auth", "GitHub Device Code login was cancelled by user.");
            return new DeviceLoginResult
            {
                Success = false,
                Message = "Login cancelled."
            };
        }
        catch (Exception ex)
        {
            _logger.Error("Auth", $"Device Code login failed: {ex.Message}");
            return new DeviceLoginResult
            {
                Success = false,
                Message = $"Login failed: {ex.Message}"
            };
        }
    }

    public void SavePat(string token)
    {
        _secretStore.SetSecret(DpapiSecretStore.GitHubPatKey, token);
        _logger.Info("Auth", "Saved encrypted GitHub PAT to portable DPAPI secret store.");
    }

    public void ClearPat()
    {
        _secretStore.RemoveSecret(DpapiSecretStore.GitHubPatKey);
        _logger.Info("Auth", "Cleared stored GitHub PAT.");
    }

    public string? GetPat() => _secretStore.GetSecret(DpapiSecretStore.GitHubPatKey);

    public string? GetPortableOAuthAccount() => DetectPortableOAuthSession();

    public string? TryReadPortableOAuthToken()
    {
        var copilotHome = _storage.CopilotHomeDirectory;
        if (!Directory.Exists(copilotHome))
        {
            return null;
        }

        var activeAccount = DetectPortableOAuthSession();
        string? fallbackToken = null;

        foreach (var fileName in new[] { "hosts.json", "auth.json", "oauth.json" })
        {
            var path = Path.Combine(copilotHome, fileName);
            if (!File.Exists(path))
            {
                continue;
            }

            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8), JsoncReadOptions);
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                // Format per-host: { "github.com": { "oauth_token": "...", "user": "..." } }
                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    if (prop.Value.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    var token = ReadTokenField(prop.Value);
                    if (string.IsNullOrWhiteSpace(token))
                    {
                        continue;
                    }

                    var user = ExtractLoginName(prop.Value);
                    if (!string.IsNullOrWhiteSpace(activeAccount) &&
                        string.Equals(user, activeAccount, StringComparison.OrdinalIgnoreCase))
                    {
                        return token;
                    }

                    fallbackToken ??= token;
                }

                // Format datar: { "oauth_token": "...", "user": "..." }
                var flatToken = ReadTokenField(doc.RootElement);
                if (!string.IsNullOrWhiteSpace(flatToken))
                {
                    var flatUser = ExtractLoginName(doc.RootElement);
                    if (!string.IsNullOrWhiteSpace(activeAccount) &&
                        string.Equals(flatUser, activeAccount, StringComparison.OrdinalIgnoreCase))
                    {
                        return flatToken;
                    }

                    fallbackToken ??= flatToken;
                }
            }
            catch
            {
                // Abaikan file sesi yang tidak valid; token tidak pernah ditulis ke log
            }
        }

        return fallbackToken;
    }

    private static string? ReadTokenField(JsonElement element)
    {
        foreach (var key in new[] { "oauth_token", "access_token", "token" })
        {
            if (element.TryGetProperty(key, out var val) && val.ValueKind == JsonValueKind.String)
            {
                var text = val.GetString();
                if (!string.IsNullOrWhiteSpace(text))
                {
                    return text;
                }
            }
        }

        return null;
    }

    public void SaveByokApiKey(string apiKey)
    {
        _secretStore.SetSecret(DpapiSecretStore.ByokApiKey, apiKey);
        _logger.Info("Auth", "Saved encrypted BYOK provider API key to portable DPAPI secret store.");
    }

    public void ClearByokApiKey()
    {
        _secretStore.RemoveSecret(DpapiSecretStore.ByokApiKey);
        _logger.Info("Auth", "Cleared stored BYOK provider API key.");
    }

    public string? GetByokApiKey() => _secretStore.GetSecret(DpapiSecretStore.ByokApiKey);

    public async Task<bool> SignOutOAuthAsync(string? copilotExecutablePath, CancellationToken cancellationToken = default)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(copilotExecutablePath) && File.Exists(copilotExecutablePath))
            {
                using var process = new Process
                {
                    StartInfo = CreateCliStartInfo(copilotExecutablePath, "logout")
                };

                process.StartInfo.Environment["COPILOT_HOME"] = _storage.CopilotHomeDirectory;
                process.StartInfo.Environment["COPILOT_AUTO_UPDATE"] = "false";

                if (process.Start())
                {
                    process.StandardInput.Close();
                    using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    timeoutCts.CancelAfter(TimeSpan.FromSeconds(5));
                    try
                    {
                        await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        TryKillProcessTree(process);
                    }
                }
            }

            // Bersihkan file state sesi OAuth lokal di data/copilot-home jika masih ada
            var authFiles = new[] { "hosts.json", "auth.json", "oauth.json" };
            foreach (var fileName in authFiles)
            {
                var fullPath = Path.Combine(_storage.CopilotHomeDirectory, fileName);
                if (File.Exists(fullPath))
                {
                    File.Delete(fullPath);
                }
            }

            ClearOAuthEntriesFromConfigJson();

            _logger.Info("Auth", "Signed out from portable GitHub OAuth session.");
            return true;
        }
        catch (Exception ex)
        {
            _logger.Error("Auth", $"Failed to sign out OAuth session: {ex.Message}");
            return false;
        }
    }

    public Dictionary<string, string> BuildChildEnvironmentVariables(AppSettings settings)
    {
        _storage.EnsureDirectories();

        var env = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["COPILOT_HOME"] = _storage.CopilotHomeDirectory,
            ["COPILOT_AUTO_UPDATE"] = "false"
        };

        var pat = _secretStore.GetSecret(DpapiSecretStore.GitHubPatKey);
        var byokKey = _secretStore.GetSecret(DpapiSecretStore.ByokApiKey);
        var hasPat = !string.IsNullOrWhiteSpace(pat);
        var byokReady = settings.Byok.Enabled &&
                        !string.IsNullOrWhiteSpace(byokKey) &&
                        !string.IsNullOrWhiteSpace(settings.Byok.BaseUrl);
        var hasOAuth = !string.IsNullOrWhiteSpace(DetectPortableOAuthSession());

        var effectiveMode = ResolveEffectiveAuthMode(settings, hasOAuth, hasPat, byokReady, hasEnvToken: false);

        if (effectiveMode == AuthMode.ByokProvider)
        {
            if (!string.IsNullOrWhiteSpace(settings.Byok.ProviderType))
            {
                env["COPILOT_PROVIDER_TYPE"] = settings.Byok.ProviderType.Trim();
            }

            if (!string.IsNullOrWhiteSpace(settings.Byok.BaseUrl))
            {
                env["COPILOT_PROVIDER_BASE_URL"] = settings.Byok.BaseUrl.Trim();
            }

            if (!string.IsNullOrWhiteSpace(byokKey))
            {
                env["COPILOT_PROVIDER_API_KEY"] = byokKey;
            }

            if (!string.IsNullOrWhiteSpace(settings.Byok.WireApi))
            {
                env["COPILOT_PROVIDER_WIRE_API"] = settings.Byok.WireApi.Trim();
            }

            if (!string.IsNullOrWhiteSpace(settings.Byok.ModelName))
            {
                env["COPILOT_MODEL"] = settings.Byok.ModelName.Trim();
            }
        }
        else if (effectiveMode == AuthMode.FineGrainedPat && hasPat)
        {
            env["GH_TOKEN"] = pat!;
            env["COPILOT_GITHUB_TOKEN"] = pat!;
        }

        return env;
    }

    // Menentukan mode autentikasi efektif yang seragam antara preflight status dan injeksi environment ACP
    internal static AuthMode ResolveEffectiveAuthMode(
        AppSettings settings,
        bool hasOAuth,
        bool hasPat,
        bool byokReady,
        bool hasEnvToken)
    {
        if (settings.PreferredAuthMode == AuthMode.ByokProvider && byokReady)
        {
            return AuthMode.ByokProvider;
        }

        if (settings.PreferredAuthMode == AuthMode.FineGrainedPat && hasPat)
        {
            return AuthMode.FineGrainedPat;
        }

        if (settings.PreferredAuthMode == AuthMode.OAuthDeviceFlow && hasOAuth)
        {
            return AuthMode.OAuthDeviceFlow;
        }

        if (hasOAuth)
        {
            return AuthMode.OAuthDeviceFlow;
        }

        if (hasPat)
        {
            return AuthMode.FineGrainedPat;
        }

        if (byokReady)
        {
            return AuthMode.ByokProvider;
        }

        if (hasEnvToken)
        {
            return AuthMode.FineGrainedPat;
        }

        return AuthMode.None;
    }

    // Parsing URL verifikasi dan kode 8 karakter dari output `copilot login`
    internal static bool TryParseDeviceCode(string output, out string verificationUri, out string userCode)
    {
        verificationUri = string.Empty;
        userCode = string.Empty;

        if (string.IsNullOrWhiteSpace(output))
        {
            return false;
        }

        var clean = StripAnsiCodes(output);
        var codeMatch = DeviceCodeRegex().Match(clean);
        if (!codeMatch.Success)
        {
            return false;
        }

        userCode = codeMatch.Value.ToUpperInvariant();

        var urlMatch = DeviceUrlRegex().Match(clean);
        verificationUri = urlMatch.Success
            ? urlMatch.Value.TrimEnd('.', ',', ')')
            : "https://github.com/login/device";

        return true;
    }

    internal static string StripAnsiCodes(string input) =>
        string.IsNullOrEmpty(input) ? string.Empty : AnsiEscapeRegex().Replace(input, string.Empty);

    // Mendeteksi keberadaan sesi OAuth yang sudah tersimpan di data/copilot-home/
    internal string? DetectPortableOAuthSession()
    {
        var copilotHome = _storage.CopilotHomeDirectory;
        if (!Directory.Exists(copilotHome))
        {
            return null;
        }

        // Cek config.json milik Copilot CLI (mendukung komentar JSONC // serta format camelCase & snake_case)
        var configPath = Path.Combine(copilotHome, "config.json");
        if (File.Exists(configPath))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(configPath, Encoding.UTF8), JsoncReadOptions);
                var root = doc.RootElement;

                foreach (var lastUserKey in new[] { "lastLoggedInUser", "last_logged_in_user" })
                {
                    if (root.TryGetProperty(lastUserKey, out var lastUser))
                    {
                        var login = ExtractLoginName(lastUser);
                        if (!string.IsNullOrWhiteSpace(login))
                        {
                            return login;
                        }
                    }
                }

                foreach (var usersKey in new[] { "loggedInUsers", "logged_in_users" })
                {
                    if (root.TryGetProperty(usersKey, out var users) && users.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var item in users.EnumerateArray())
                        {
                            var login = ExtractLoginName(item);
                            if (!string.IsNullOrWhiteSpace(login))
                            {
                                return login;
                            }
                        }
                    }
                }
            }
            catch
            {
                // Abaikan bila format config.json belum lengkap
            }
        }

        // Cek hosts.json / auth.json jika digunakan oleh versi CLI tertentu
        foreach (var fileName in new[] { "hosts.json", "auth.json" })
        {
            var path = Path.Combine(copilotHome, fileName);
            if (!File.Exists(path))
            {
                continue;
            }

            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8), JsoncReadOptions);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    foreach (var prop in doc.RootElement.EnumerateObject())
                    {
                        if (prop.Value.ValueKind == JsonValueKind.Object &&
                            prop.Value.TryGetProperty("oauth_token", out var tok) &&
                            !string.IsNullOrWhiteSpace(tok.GetString()))
                        {
                            var user = prop.Value.TryGetProperty("user", out var uEl) ? uEl.GetString() : null;
                            return string.IsNullOrWhiteSpace(user) ? "GitHub OAuth" : user;
                        }
                    }
                }
            }
            catch
            {
                // Abaikan file non-JSON
            }
        }

        return null;
    }

    private static string? ExtractLoginName(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.String)
        {
            return element.GetString();
        }

        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var key in new[] { "login", "username", "user", "account" })
            {
                if (element.TryGetProperty(key, out var val) && val.ValueKind == JsonValueKind.String)
                {
                    var text = val.GetString();
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        return text;
                    }
                }
            }
        }

        return null;
    }

    private void ClearOAuthEntriesFromConfigJson()
    {
        var configPath = Path.Combine(_storage.CopilotHomeDirectory, "config.json");
        if (!File.Exists(configPath))
        {
            return;
        }

        try
        {
            var raw = File.ReadAllText(configPath, Encoding.UTF8);
            var node = JsonNode.Parse(raw, documentOptions: JsoncReadOptions) as JsonObject;
            if (node is null)
            {
                return;
            }

            var modified = false;
            modified |= node.Remove("lastLoggedInUser");
            modified |= node.Remove("loggedInUsers");
            modified |= node.Remove("last_logged_in_user");
            modified |= node.Remove("logged_in_users");

            if (modified)
            {
                PortableStorageService.WriteTextAtomic(configPath, node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            }
        }
        catch
        {
            // Abaikan bila config.json tidak valid
        }
    }

    private async Task<string?> ProbeCliAuthStatusAsync(string executablePath, CancellationToken cancellationToken)
    {
        Process? process = null;
        try
        {
            process = new Process
            {
                StartInfo = CreateCliStartInfo(executablePath, "auth status")
            };

            process.StartInfo.Environment["COPILOT_HOME"] = _storage.CopilotHomeDirectory;
            process.StartInfo.Environment["COPILOT_AUTO_UPDATE"] = "false";
            process.StartInfo.Environment["NO_COLOR"] = "1";

            if (!process.Start())
            {
                return null;
            }

            process.StandardInput.Close();

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(4));

            var outputTask = process.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            var errorTask = process.StandardError.ReadToEndAsync(timeoutCts.Token);
            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);

            var combined = StripAnsiCodes((await outputTask.ConfigureAwait(false)) + "\n" + (await errorTask.ConfigureAwait(false)));
            if (process.ExitCode == 0 &&
                !combined.Contains("not logged in", StringComparison.OrdinalIgnoreCase) &&
                !combined.Contains("unauthenticated", StringComparison.OrdinalIgnoreCase))
            {
                var userMatch = LoggedInUserRegex().Match(combined);
                if (userMatch.Success)
                {
                    return userMatch.Groups[1].Value;
                }

                if (combined.Contains("logged in", StringComparison.OrdinalIgnoreCase) ||
                    combined.Contains("authenticated", StringComparison.OrdinalIgnoreCase))
                {
                    return "GitHub OAuth";
                }
            }

            return null;
        }
        catch (OperationCanceledException)
        {
            TryKillProcessTree(process);
            return null;
        }
        catch
        {
            TryKillProcessTree(process);
            return null;
        }
        finally
        {
            process?.Dispose();
        }
    }

    private static ProcessStartInfo CreateCliStartInfo(string executablePath, string arguments)
    {
        var isBatch = executablePath.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) ||
                      executablePath.EndsWith(".bat", StringComparison.OrdinalIgnoreCase);

        var info = new ProcessStartInfo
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
            info.ArgumentList.Add("/d");
            info.ArgumentList.Add("/c");
            info.ArgumentList.Add(executablePath);
            foreach (var part in arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                info.ArgumentList.Add(part);
            }
        }
        else
        {
            info.Arguments = arguments;
        }

        return info;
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
            // Abaikan
        }
    }

    [GeneratedRegex(@"\b[A-Z0-9]{4}-[A-Z0-9]{4}\b", RegexOptions.Compiled)]
    private static partial Regex DeviceCodeRegex();

    [GeneratedRegex(@"https://github\.com/login/device[^\s]*", RegexOptions.Compiled | RegexOptions.IgnoreCase)]
    private static partial Regex DeviceUrlRegex();

    [GeneratedRegex(@"\x1B\[[0-?]*[ -/]*[@-~]", RegexOptions.Compiled)]
    private static partial Regex AnsiEscapeRegex();

    [GeneratedRegex(@"(?i)(?:(?:logged|signed)\s+in.*?\bas\s+|account\s*:\s*)([A-Za-z0-9-]+)", RegexOptions.Compiled)]
    private static partial Regex LoggedInUserRegex();
}
