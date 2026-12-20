using System;
using System.Globalization;
using StalkerGamma.Gui.Controls;

namespace StalkerGamma.Gui.Services.Shell;

/// <summary>The words the shell shows around the pages: window title, status bar and lock banner.</summary>
public static class ShellText
{
    public const string AppTitle = "S.T.A.L.K.E.R. G.A.M.M.A.";

    public const string Ready = "Ready";

    /// <summary>The first non-blank line, trimmed: multi-line errors belong in the log, not one status row.</summary>
    public static string FirstLine(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return "";
        }
        foreach (var line in text.Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.Length > 0)
            {
                return trimmed;
            }
        }
        return "";
    }

    /// <summary>
    /// "42% · Downloading mods — S.T.A.L.K.E.R. G.A.M.M.A." while a run is in progress, so it
    /// shows in the taskbar; just the app name otherwise.
    /// </summary>
    public static string WindowTitle(bool busy, double? fraction, string? stage)
    {
        if (!busy)
        {
            return AppTitle;
        }
        var what = FirstLine(stage);
        var percent = fraction is { } f ? ProgressText.Percent(f) : null;
        return (percent, what.Length > 0) switch
        {
            (null, false) => AppTitle,
            (null, true) => $"{what} — {AppTitle}",
            (_, false) => $"{percent} — {AppTitle}",
            _ => $"{percent} · {what} — {AppTitle}",
        };
    }

    /// <summary>"42%", or empty while the share done isn't known.</summary>
    public static string StatusPercent(double? fraction) =>
        fraction is { } f ? ProgressText.Percent(f) : "";

    /// <summary>One line for the status bar after a run, worded from its outcome.</summary>
    public static string Completed(string name, OperationResult result) =>
        result.Summary?.Status
        ?? result.Outcome switch
        {
            OperationOutcome.Succeeded => $"{name} finished",
            OperationOutcome.Cancelled => $"{name} cancelled",
            _ => $"{name} failed: {FailureHeadline(result)}",
        };

    public static StatusState CompletedState(OperationResult result) =>
        result.Summary is { IsWarning: true } ? StatusState.Warning
        : result.Outcome switch
        {
            OperationOutcome.Succeeded => StatusState.Ok,
            OperationOutcome.Cancelled => StatusState.Skipped,
            _ => StatusState.Failed,
        };

    /// <summary>The player-facing headline of a failure, never a raw multi-line exception.</summary>
    public static string FailureHeadline(OperationResult result)
    {
        var headline = FirstLine(result.Friendly?.Title);
        if (headline.Length == 0)
        {
            headline = FirstLine(result.Error?.Message);
        }
        return headline.Length > 0 ? headline : "something went wrong";
    }

    /// <summary>
    /// Whether the page shows its own progress panel for this kind of run, so the status bar
    /// doesn't repeat the same bar right under it.
    /// </summary>
    public static bool PageShowsProgress(PageKey? page, OperationKind? kind) =>
        (page, kind) switch
        {
            (PageKey.Install, OperationKind.Install or OperationKind.AnomalyInstall) => true,
            (PageKey.Updates, OperationKind.Update) => true,
            (PageKey.Tools, OperationKind.Maintenance) => true,
            _ => false,
        };

    /// <summary>The banner over a page that's locked while something runs.</summary>
    public static string LockMessage(OperationKind? kind) =>
        kind switch
        {
            OperationKind.Install or OperationKind.AnomalyInstall =>
                "Locked while an install runs. Watch progress on Install or cancel from the status bar.",
            OperationKind.Update =>
                "Locked while an update runs. Watch progress on Updates or cancel from the status bar.",
            OperationKind.Steam =>
                "Locked while Steam is set up. Watch progress on Steam or cancel from the status bar.",
            OperationKind.Maintenance =>
                "Locked while a tool runs. Watch progress on Tools or cancel from the status bar.",
            OperationKind.UpdateCheck =>
                "Locked while GAMMA checks for updates. This takes a few seconds.",
            _ => "Locked while a task runs. Wait for it to finish or cancel from the status bar.",
        };

    /// <summary>The count on a rail item: empty for none, capped so it fits the badge.</summary>
    public static string? Badge(int count) =>
        count switch
        {
            <= 0 => null,
            > 99 => "99+",
            _ => count.ToString(CultureInfo.InvariantCulture),
        };

    /// <summary>The Updates rail item's tooltip in the narrow rail, where the count shows as a dot.</summary>
    public static string UpdatesNavTip(string name, int count) =>
        count switch
        {
            <= 0 => name,
            1 => $"{name} · 1 update available",
            _ => $"{name} · {count.ToString(CultureInfo.InvariantCulture)} updates available",
        };

    /// <summary>"v0.2.0" from "0.2.0" or "v0.2.0".</summary>
    public static string Version(string version) =>
        "v" + version.Trim().TrimStart('v', 'V');

    /// <summary>The close confirmation for a run of this kind.</summary>
    public static string CloseMessage(OperationKind? kind) =>
        kind switch
        {
            OperationKind.Install =>
                "Stop it and quit? Progress is saved and can be resumed from the Install page.",
            OperationKind.Update =>
                "Stop it and quit? Progress is saved and can be resumed from the Updates page.",
            OperationKind.AnomalyInstall =>
                "Stop it and quit? The Anomaly install starts over next time.",
            OperationKind.Steam =>
                "Stop it and quit? Steam is started again if it was closed for the setup.",
            _ => "Stop it and quit? It's stopped safely first, which can take a few seconds.",
        };
}
