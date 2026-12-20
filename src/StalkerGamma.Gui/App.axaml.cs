using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;
using Stalker.Gamma.Extensions;
using StalkerGamma.Gui.Services;
using StalkerGamma.Gui.ViewModels;
using StalkerGamma.Gui.Views;

namespace StalkerGamma.Gui;

public partial class App : Application
{
    public static IServiceProvider Services { get; private set; } = null!;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        Services = BuildServices();
        Services.GetRequiredService<SetupUtilitiesService>().Setup();

        // An exception escaping a button's async command lands here on the UI thread. Log it
        // and keep the app alive; killing a window mid-install loses far more than one click.
        var log = Services.GetRequiredService<LogService>();
        Avalonia.Threading.Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            log.Append($"Unexpected error: {e.Exception.Message}\n{e.Exception}");
            e.Handled = true;
        };

        log.AppendFileOnly(
            $"STALKER GAMMA GUI {AppUpdateService.CurrentVersion}, engine stalker-gamma-cli {EngineInfo.Version} ({EngineInfo.ShortCommit})"
        );

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow
            {
                DataContext = Services.GetRequiredService<MainViewModel>(),
            };
            window.Opened += (_, _) => StartBackgroundTasks(log);
            desktop.ShutdownRequested += (_, _) => _shutdown.Cancel();
            desktop.MainWindow = window;
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>Runs every <see cref="IStartupTask"/> once, each on its own task.</summary>
    private void StartBackgroundTasks(LogService log)
    {
        if (_startedTasks)
        {
            return;
        }
        _startedTasks = true;
        var ct = _shutdown.Token;
        foreach (var task in Services.GetServices<IStartupTask>())
        {
            _ = Task.Run(
                async () =>
                {
                    try
                    {
                        await task.RunAsync(ct);
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested)
                    {
                        // App closing.
                    }
                    catch (Exception e)
                    {
                        log.Append($"Background task {task.GetType().Name} stopped: {e.Message}");
                        log.AppendFileOnly(e.ToString());
                    }
                },
                CancellationToken.None
            );
        }
    }

    private readonly CancellationTokenSource _shutdown = new();
    private bool _startedTasks;

    private static ServiceProvider BuildServices() =>
        new ServiceCollection()
            .RegisterCoreGammaServices()
            .AddGuiHttpClient()
            .AddSingleton<GuiSettingsService>()
            .AddSingleton<SettingsService>()
            .AddSingleton<Mo2ProfileService>()
            .AddSingleton<SetupUtilitiesService>()
            .AddSingleton<IUtilitiesReady, UtilitiesReadyService>()
            .AddSingleton<OperationRunner>()
            .AddSingleton<LogService>()
            .AddSingleton<ResumeService>()
            .AddSingleton<ProgressTracker>()
            .AddSingleton<GammaOperations>()
            .AddSingleton<IDialogService, AvaloniaDialogService>()
            .AddSingleton<NavigationService>()
            .AddSingleton<AppAlertsService>()
            .AddSingleton<DiskInfoService>()
            .AddSingleton<InstallStateService>()
            .AddSingleton<UpdateStatusService>()
            .AddSingleton<IBackupService, Services.Maintenance.BackupService>()
            .AddSingleton<GameProcessService>()
            .AddSingleton<IStartupTask>(sp => sp.GetRequiredService<GameProcessService>())
            .AddSingleton<GetRemoteGitRepoCommit>()
            .AddSingleton<AnomalyService>()
            .AddSingleton<AppUpdateService>()
            .AddSingleton<UltrawideFixService>()
            .AddSingleton<Services.Steam.SteamLocator>()
            .AddSingleton<Services.Steam.CompatToolCatalog>()
            .AddSingleton<Services.Steam.ShortcutsVdfService>()
            .AddSingleton<Services.Steam.ConfigVdfService>()
            .AddSingleton<Services.Steam.SteamProcessService>()
            .AddSingleton<Services.Steam.ProtonPrefixService>()
            .AddSingleton<Services.Steam.ProtontricksService>()
            .AddSingleton<Services.Steam.SteamGridArtService>()
            .AddSingleton<Services.Steam.SteamIntegrationService>()
            .AddSingleton<Services.Steam.SteamPreflightService>()
            .AddSingleton<MainViewModel>()
            .AddSingleton<InstallViewModel>()
            .AddSingleton<UpdatesViewModel>()
            .AddSingleton<ModsViewModel>()
            .AddSingleton<Mo2ProfilesViewModel>()
            .AddSingleton<SettingsViewModel>()
            .AddSingleton<SteamSetupViewModel>()
            .BuildServiceProvider();
}
