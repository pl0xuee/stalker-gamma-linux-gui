using System;
using System.Diagnostics;
using System.IO;
using Avalonia.Platform;

namespace StalkerGamma.Gui.Services.Shell;

/// <summary>A desktop notification's text.</summary>
public sealed record Notification(string Title, string Body);

/// <summary>
/// Tells the player when a long run finishes while they're in another window: an install takes
/// an hour or two, and nobody watches it. Uses notify-send, which every major Linux desktop
/// ships; without it nothing is sent.
/// </summary>
public sealed class NotificationService
{
    public const string AppName = "Stalker GAMMA";

    /// <summary>Runs shorter than this finish while the player is still looking.</summary>
    public static readonly TimeSpan MinDuration = TimeSpan.FromSeconds(60);

    public NotificationService(OperationRunner runner, GuiSettingsService guiSettings, LogService log)
        : this(runner, guiSettings, log, TimeProvider.System, FindOnPath, Launch) { }

    internal NotificationService(
        OperationRunner runner,
        GuiSettingsService guiSettings,
        LogService log,
        TimeProvider time,
        Func<string, string?> findOnPath,
        Action<ProcessStartInfo> launch
    )
    {
        _guiSettings = guiSettings;
        _log = log;
        _time = time;
        _findOnPath = findOnPath;
        _launch = launch;
        runner.Started += _ =>
        {
            _startedAt = time.GetUtcNow();
            _kind = runner.CurrentKind;
        };
        runner.Completed += OnCompleted;
    }

    /// <summary>Set by the window as it gains and loses focus.</summary>
    public bool IsWindowActive
    {
        get => _isWindowActive;
        set => _isWindowActive = value;
    }

    /// <summary>Whether a run of <paramref name="kind"/> that took <paramref name="elapsed"/> is worth a notification.</summary>
    public static bool ShouldNotify(OperationKind? kind, TimeSpan elapsed, bool windowActive, bool enabled) =>
        enabled
        && !windowActive
        && elapsed > MinDuration
        && kind
            is OperationKind.Install
                or OperationKind.Update
                or OperationKind.AnomalyInstall
                or OperationKind.Steam
                or OperationKind.Maintenance;

    /// <summary>What to tell the player about a finished run, worded by what it was and how it ended.</summary>
    public static Notification Describe(OperationKind? kind, string name, OperationResult result)
    {
        if (result.Summary is { } summary)
        {
            return new(summary.Title, summary.Body);
        }
        var outcome = result.Outcome;
        if (outcome == OperationOutcome.Failed)
        {
            var headline = ShellText.FailureHeadline(result).TrimEnd('.');
            return kind switch
            {
                OperationKind.Install => new("Install failed", $"{headline}. Open the app to fix it and resume."),
                OperationKind.Update => new("Update failed", $"{headline}. Open the app to fix it and resume."),
                OperationKind.AnomalyInstall => new("Anomaly install failed", $"{headline}. Open the app for what to do next."),
                OperationKind.Steam => new("Steam setup failed", $"{headline}. Open the app for what to do next."),
                _ => new($"{name} failed", $"{headline}. Open the app for what to do next."),
            };
        }
        if (outcome == OperationOutcome.Cancelled)
        {
            return kind switch
            {
                OperationKind.Install => new("Install stopped", "Open the app to resume. Nothing already downloaded is lost."),
                OperationKind.Update => new("Update stopped", "Open the app to resume."),
                OperationKind.AnomalyInstall => new("Anomaly install stopped", "Open the app to start it again."),
                OperationKind.Steam => new("Steam setup stopped", "Open the app to run it again."),
                _ => new($"{name} stopped", "Open the app to run it again."),
            };
        }
        return kind switch
        {
            OperationKind.Install => new("Install finished", "GAMMA is installed. Press Play to start."),
            OperationKind.Update => new("Update finished", "Updates applied. GAMMA is ready to play."),
            OperationKind.AnomalyInstall => new("Anomaly installed", "Open the app to continue."),
            OperationKind.Steam => new("Steam setup finished", "GAMMA is in your Steam library."),
            _ => new($"{name} finished", "Open the app to see the result."),
        };
    }

    /// <summary>notify-send's arguments, in order.</summary>
    public static string[] Arguments(Notification notification, string? iconPath) =>
        iconPath is null
            ? ["-a", AppName, notification.Title, notification.Body]
            : ["-a", AppName, "-i", iconPath, notification.Title, notification.Body];

    private void OnCompleted(string name, OperationResult result)
    {
        var elapsed = _time.GetUtcNow() - _startedAt;
        if (!ShouldNotify(_kind, elapsed, IsWindowActive, _guiSettings.Current.NotifyOnFinish))
        {
            return;
        }
        if (_findOnPath("notify-send") is not { } notifySend)
        {
            return;
        }
        var psi = new ProcessStartInfo(notifySend) { UseShellExecute = false };
        foreach (var argument in Arguments(Describe(_kind, name, result), IconPath()))
        {
            psi.ArgumentList.Add(argument);
        }
        try
        {
            _launch(psi);
        }
        catch (Exception e)
        {
            _log.AppendFileOnly($"Couldn't send a desktop notification: {e.Message}");
        }
    }

    /// <summary>The app icon as a file notify-send can read, written next to the log once.</summary>
    private string? IconPath()
    {
        if (_iconPath is not null)
        {
            return _iconPath.Length > 0 ? _iconPath : null;
        }
        _iconPath = "";
        try
        {
            var path = Path.Join(AppPaths.ConfigDir, "notification-icon.png");
            if (!File.Exists(path))
            {
                using var source = AssetLoader.Open(new Uri("avares://StalkerGamma.Gui/Assets/SteamGrid/icon.png"));
                using var target = File.Create(path);
                source.CopyTo(target);
            }
            _iconPath = path;
        }
        catch (Exception e)
        {
            _log.AppendFileOnly($"Couldn't write the notification icon: {e.Message}");
        }
        return _iconPath.Length > 0 ? _iconPath : null;
    }

    /// <summary>Full path of <paramref name="program"/> on $PATH, or null.</summary>
    internal static string? FindOnPath(string program)
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            if (dir.Length == 0)
            {
                continue;
            }
            var candidate = Path.Join(dir, program);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }
        return null;
    }

    private static void Launch(ProcessStartInfo psi)
    {
        // Not waited on: notify-send hands the message to the desktop and exits by itself.
        using var process = Process.Start(psi);
    }

    private readonly GuiSettingsService _guiSettings;
    private readonly LogService _log;
    private readonly TimeProvider _time;
    private readonly Func<string, string?> _findOnPath;
    private readonly Action<ProcessStartInfo> _launch;
    private volatile bool _isWindowActive = true;
    private DateTimeOffset _startedAt;
    private OperationKind? _kind;
    private string? _iconPath;
}
