using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using StalkerGamma.Gui.Models;

namespace StalkerGamma.Gui.Services.Updates;

/// <summary>
/// Checks for GAMMA updates at most every 6 hours and for a new app release at most once a day,
/// starting shortly after the window opens and looking again every hour while the app stays open.
/// Silent: a failure is only written to the log file, and nothing is checked while the player
/// is running something or has turned automatic checks off in Settings.
/// </summary>
public sealed class BackgroundUpdateChecker : IStartupTask
{
    public static readonly TimeSpan StartDelay = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan GammaInterval = TimeSpan.FromHours(6);
    public static readonly TimeSpan AppInterval = TimeSpan.FromHours(24);
    public static readonly TimeSpan PollInterval = TimeSpan.FromHours(1);

    public BackgroundUpdateChecker(
        UpdateCheckCoordinator checks,
        UpdateStatusService status,
        GuiSettingsService guiSettings,
        SettingsService settings,
        InstallStateService installState,
        OperationRunner runner,
        AppUpdateService appUpdates,
        LogService log
    )
    {
        _checks = checks;
        _status = status;
        _guiSettings = guiSettings;
        _settings = settings;
        _installState = installState;
        _runner = runner;
        _appUpdates = appUpdates;
        _log = log;
    }

    public async Task RunAsync(CancellationToken ct)
    {
        await Task.Delay(StartDelay, ct);
        using var timer = new PeriodicTimer(PollInterval);
        do
        {
            await CheckGammaIfDueAsync();
            await CheckAppIfDueAsync(ct);
        } while (await timer.WaitForNextTickAsync(ct));
    }

    /// <summary>Whether a background GAMMA check should run now.</summary>
    internal static bool ShouldCheckGamma(
        DateTimeOffset? lastCheck,
        DateTimeOffset now,
        GuiSettings settings,
        bool hasProfile,
        bool isInstalled,
        bool isBusy
    ) => settings.CheckUpdatesOnStartup && hasProfile && isInstalled && !isBusy && IsDue(lastCheck, now, GammaInterval);

    /// <summary>Whether a background app release check should run now.</summary>
    internal static bool ShouldCheckApp(DateTimeOffset? lastCheck, DateTimeOffset now, GuiSettings settings) =>
        settings.CheckUpdatesOnStartup && IsDue(lastCheck, now, AppInterval);

    /// <summary>The release to tell the player about: newer than this build and not skipped by them.</summary>
    internal static AppUpdateInfo? ToAppUpdate(AppUpdateCheck check, string? dismissedVersion) =>
        check.UpdateAvailable && !SameVersion(check.LatestTag, dismissedVersion)
            ? new AppUpdateInfo(check.LatestTag.TrimStart('v', 'V'), check.ReleaseUrl)
            : null;

    // A last check in the future means the clock was changed; don't wait for it to come round.
    private static bool IsDue(DateTimeOffset? last, DateTimeOffset now, TimeSpan interval) =>
        last is not { } l || now - l >= interval || l > now;

    private static bool SameVersion(string tag, string? dismissed) =>
        !string.IsNullOrWhiteSpace(dismissed)
        && string.Equals(tag.Trim().TrimStart('v', 'V'), dismissed.Trim().TrimStart('v', 'V'), StringComparison.OrdinalIgnoreCase);

    private Task CheckGammaIfDueAsync() =>
        Dispatcher.UIThread.InvokeAsync(async () =>
        {
            var install = _installState.Current;
            if (
                ShouldCheckGamma(
                    _status.LastCheckedUtc,
                    DateTimeOffset.UtcNow,
                    _guiSettings.Current,
                    _settings.ActiveProfile is not null,
                    install.GammaInstalled,
                    _runner.IsBusy || _checks.IsChecking
                )
            )
            {
                await _checks.CheckAsync(quiet: true);
            }
        });

    private async Task CheckAppIfDueAsync(CancellationToken ct)
    {
        if (!ShouldCheckApp(_status.LastAppCheckUtc, DateTimeOffset.UtcNow, _guiSettings.Current))
        {
            return;
        }
        try
        {
            var check = await _appUpdates.CheckAsync(ct);
            var update = ToAppUpdate(check, _guiSettings.Current.DismissedAppVersion);
            await Dispatcher.UIThread.InvokeAsync(() => _status.ReportAppChecked(update));
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            _log.AppendFileOnly($"Background app update check failed: {e.Message}");
        }
    }

    private readonly UpdateCheckCoordinator _checks;
    private readonly UpdateStatusService _status;
    private readonly GuiSettingsService _guiSettings;
    private readonly SettingsService _settings;
    private readonly InstallStateService _installState;
    private readonly OperationRunner _runner;
    private readonly AppUpdateService _appUpdates;
    private readonly LogService _log;
}
