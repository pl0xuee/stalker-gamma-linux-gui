using System;
using System.IO;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;

namespace StalkerGamma.Gui.Services;

public enum UpdateCheckOutcome
{
    Never,
    UpToDate,
    UpdatesAvailable,
    Failed,
}

/// <summary>A newer release of this app.</summary>
public sealed record AppUpdateInfo(string Version, string ReleaseUrl);

/// <summary>
/// What the last GAMMA and app update checks found, for badges and the home page. Checks report
/// here; results are kept in gui-settings.json so they survive a restart. Call on the UI thread.
/// </summary>
public sealed partial class UpdateStatusService : ObservableObject
{
    public UpdateStatusService(GuiSettingsService guiSettings, LogService log)
        : this(guiSettings, log, TimeProvider.System) { }

    internal UpdateStatusService(GuiSettingsService guiSettings, LogService log, TimeProvider time)
    {
        _guiSettings = guiSettings;
        _log = log;
        _time = time;
        var saved = guiSettings.Current;
        LastCheckedUtc = saved.LastGammaCheckUtc;
        LastAppCheckUtc = saved.LastAppCheckUtc;
        PendingCount = saved.LastGammaPendingCount ?? 0;
        LastOutcome = saved.LastGammaCheckUtc is null ? UpdateCheckOutcome.Never
            : PendingCount > 0 ? UpdateCheckOutcome.UpdatesAvailable
            : UpdateCheckOutcome.UpToDate;
        // Until the next app check, which can be a day away, keep showing what the last one found.
        if (
            saved is { AvailableAppVersion: { } version, AvailableAppReleaseUrl: { } url }
            && AppUpdateService.IsNewer(version, AppUpdateService.CurrentVersion)
        )
        {
            AppUpdate = new AppUpdateInfo(version, url);
        }
    }

    /// <summary>When GAMMA was last checked for updates.</summary>
    [ObservableProperty]
    public partial DateTimeOffset? LastCheckedUtc { get; private set; }

    /// <summary>GAMMA updates found by the last check and not applied since.</summary>
    [ObservableProperty]
    public partial int PendingCount { get; private set; }

    [ObservableProperty]
    public partial UpdateCheckOutcome LastOutcome { get; private set; }

    /// <summary>Why the last check failed, worded for the player.</summary>
    [ObservableProperty]
    public partial string? LastError { get; private set; }

    [ObservableProperty]
    public partial bool IsChecking { get; private set; }

    [ObservableProperty]
    public partial DateTimeOffset? LastAppCheckUtc { get; private set; }

    /// <summary>A newer app release, or null when this is the latest (or it hasn't been checked).</summary>
    [ObservableProperty]
    public partial AppUpdateInfo? AppUpdate { get; private set; }

    /// <summary>Raised after any report.</summary>
    public event Action? Changed;

    public void ReportGammaCheckStarted()
    {
        IsChecking = true;
        Changed?.Invoke();
    }

    public void ReportGammaChecked(int pendingCount)
    {
        IsChecking = false;
        LastCheckedUtc = _time.GetUtcNow();
        PendingCount = pendingCount;
        LastError = null;
        LastOutcome = pendingCount > 0 ? UpdateCheckOutcome.UpdatesAvailable : UpdateCheckOutcome.UpToDate;
        Persist();
    }

    public void ReportGammaCheckFailed(string error)
    {
        IsChecking = false;
        LastError = error;
        LastOutcome = UpdateCheckOutcome.Failed;
        Changed?.Invoke();
    }

    /// <summary>Updates were applied: nothing is pending until the next check.</summary>
    public void ReportUpdatesApplied()
    {
        PendingCount = 0;
        LastError = null;
        LastOutcome = UpdateCheckOutcome.UpToDate;
        Persist();
    }

    /// <summary><paramref name="update"/> is null when this app is up to date.</summary>
    public void ReportAppChecked(AppUpdateInfo? update)
    {
        LastAppCheckUtc = _time.GetUtcNow();
        AppUpdate = update;
        Persist();
    }

    private void Persist()
    {
        var saved = _guiSettings.Current;
        saved.LastGammaCheckUtc = LastCheckedUtc;
        saved.LastGammaPendingCount = LastCheckedUtc is null ? null : PendingCount;
        saved.LastAppCheckUtc = LastAppCheckUtc;
        saved.AvailableAppVersion = AppUpdate?.Version;
        saved.AvailableAppReleaseUrl = AppUpdate?.ReleaseUrl;
        Changed?.Invoke();
        _ = SaveAsync();
    }

    private async Task SaveAsync()
    {
        try
        {
            await _guiSettings.SaveAsync();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _log.Append($"Could not save the update check result: {e.Message}");
        }
    }

    private readonly GuiSettingsService _guiSettings;
    private readonly LogService _log;
    private readonly TimeProvider _time;
}
