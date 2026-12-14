using GCopilotUI.Core.Models;
using GCopilotUI.Core.Services.Abstractions;

namespace GCopilotUI.Core.Services;

// Menjalankan pemeriksaan kesiapan otomatis saat aplikasi pertama kali dibuka (CLI, Login/Auth, PowerShell)
public sealed class StartupPreflightService
{
    private readonly ICopilotBinaryService _binaryService;
    private readonly ICopilotAuthService _authService;
    private readonly LogService _logger;

    public StartupPreflightService(
        ICopilotBinaryService binaryService,
        ICopilotAuthService authService,
        LogService logger)
    {
        _binaryService = binaryService ?? throw new ArgumentNullException(nameof(binaryService));
        _authService = authService ?? throw new ArgumentNullException(nameof(authService));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<PreflightCheckResult> RunAsync(
        AppSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        _logger.Info("Preflight", "Running startup environment check (Copilot CLI, Authentication, PowerShell)...");

        try
        {
            var binaryStatus = await _binaryService.DetectAsync(settings.CustomCopilotPath, cancellationToken).ConfigureAwait(false);
            var authStatus = await _authService.CheckAuthStatusAsync(binaryStatus, settings, cancellationToken).ConfigureAwait(false);

            var items = new List<PreflightCheckItem>
            {
                BuildBinaryItem(binaryStatus),
                BuildAuthItem(binaryStatus, authStatus),
                BuildPowerShellItem(binaryStatus)
            };

            PreflightReadinessState readiness;
            string headline;
            string description;

            if (!binaryStatus.IsInstalled)
            {
                readiness = PreflightReadinessState.CliMissing;
                headline = "GitHub Copilot CLI Not Installed";
                description = "Install the portable GitHub Copilot CLI binary with one click or browse an existing copilot.exe.";
            }
            else if (!authStatus.IsAuthenticated)
            {
                readiness = PreflightReadinessState.AuthRequired;
                headline = "Sign In Required";
                description = "GitHub Copilot CLI is installed, but no active GitHub OAuth session, PAT, or BYOK provider was detected.";
            }
            else
            {
                readiness = PreflightReadinessState.Ready;
                headline = "Environment Ready";
                description = $"Copilot CLI {binaryStatus.Version} ({binaryStatus.SourceKind}) and {authStatus.AccountLabel} are ready.";
            }

            var result = new PreflightCheckResult
            {
                Readiness = readiness,
                CheckedAt = DateTimeOffset.UtcNow,
                BinaryStatus = binaryStatus,
                AuthStatus = authStatus,
                Items = items,
                Headline = headline,
                Description = description
            };

            _logger.Info("Preflight", $"Startup check completed: {readiness} - {description}");
            return result;
        }
        catch (Exception ex)
        {
            _logger.Error("Preflight", $"Startup check failed: {ex.Message}");
            return new PreflightCheckResult
            {
                Readiness = PreflightReadinessState.Error,
                CheckedAt = DateTimeOffset.UtcNow,
                Headline = "Startup Check Error",
                Description = ex.Message,
                Items =
                [
                    new PreflightCheckItem
                    {
                        Key = "preflight-error",
                        Title = "Environment Inspection",
                        Summary = ex.Message,
                        State = PreflightItemState.Error,
                        RecommendedAction = "Re-check Environment"
                    }
                ]
            };
        }
    }

    private static PreflightCheckItem BuildBinaryItem(BinaryStatusInfo binary)
    {
        if (binary.IsInstalled)
        {
            return new PreflightCheckItem
            {
                Key = "copilot-cli",
                Title = "GitHub Copilot CLI Binary",
                Summary = $"Installed ({binary.Version}) via {binary.SourceKind}",
                State = PreflightItemState.Ok
            };
        }

        return new PreflightCheckItem
        {
            Key = "copilot-cli",
            Title = "GitHub Copilot CLI Binary",
            Summary = "Not detected in portable data/bin or system PATH.",
            State = PreflightItemState.ActionRequired,
            RecommendedAction = "Install Portable CLI"
        };
    }

    private static PreflightCheckItem BuildAuthItem(BinaryStatusInfo binary, AuthStatusInfo auth)
    {
        if (auth.IsAuthenticated)
        {
            return new PreflightCheckItem
            {
                Key = "authentication",
                Title = "GitHub / Provider Authentication",
                Summary = $"{auth.AccountLabel} ({auth.ActiveMode})",
                State = PreflightItemState.Ok
            };
        }

        return new PreflightCheckItem
        {
            Key = "authentication",
            Title = "GitHub / Provider Authentication",
            Summary = binary.IsInstalled
                ? "Not signed in yet. Authenticate via Device Code, PAT, or BYOK."
                : "Sign in after installing GitHub Copilot CLI (or configure PAT/BYOK now).",
            State = PreflightItemState.ActionRequired,
            RecommendedAction = "Sign In"
        };
    }

    private static PreflightCheckItem BuildPowerShellItem(BinaryStatusInfo binary)
    {
        if (binary.HasPowerShell7)
        {
            return new PreflightCheckItem
            {
                Key = "powershell",
                Title = "PowerShell Runtime",
                Summary = $"PowerShell 7 detected ({binary.PowerShellVersion})",
                State = PreflightItemState.Ok
            };
        }

        return new PreflightCheckItem
        {
            Key = "powershell",
            Title = "PowerShell Runtime",
            Summary = "PowerShell 7 (pwsh) not found. Falling back to Windows PowerShell (optional upgrade).",
            State = PreflightItemState.Warning
        };
    }
}
