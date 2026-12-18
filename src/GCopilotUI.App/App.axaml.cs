using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using GCopilotUI.App.ViewModels;
using GCopilotUI.App.Views;
using GCopilotUI.Core.Services;

namespace GCopilotUI.App;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var storage = new PortableStorageService();
            storage.EnsureDirectories();

            var secretStore = new DpapiSecretStore(storage);
            var logger = new LogService(storage);
            var binaryService = new CopilotBinaryService(storage, logger);
            var authService = new CopilotAuthService(storage, secretStore, logger);
            var preflightService = new StartupPreflightService(binaryService, authService, logger);
            var mcpConfigService = new McpConfigService(storage, logger);
            var acpClient = new AcpClientService(authService, mcpConfigService, logger);
            AppDomain.CurrentDomain.ProcessExit += (_, _) =>
            {
                acpClient.KillProcessImmediate();
                Program.ReleaseInstanceGuard();
            };
            var workspaceService = new WorkspaceService();
            var sessionStore = new SessionStoreService(storage);
            var updateService = new GitHubUpdateService();

            var mainVm = new MainWindowViewModel(
                storage,
                logger,
                binaryService,
                authService,
                preflightService,
                acpClient,
                workspaceService,
                mcpConfigService,
                sessionStore,
                updateService)
            {
                PrepareForRestart = Program.ReleaseInstanceGuard
            };

            var mainWindow = new MainWindow(mainVm, storage);
            desktop.MainWindow = mainWindow;
            desktop.ShutdownRequested += (_, _) => Program.ReleaseInstanceGuard();

            // Dengarkan sinyal aktivasi jika pengguna membuka instance kedua pada folder portable yang sama
            Program.InstanceGuard?.StartActivationListener(() => mainWindow.OnSecondInstanceActivated());
        }

        base.OnFrameworkInitializationCompleted();
    }
}
