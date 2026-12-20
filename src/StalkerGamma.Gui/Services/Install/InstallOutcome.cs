using System;
using System.Collections.Generic;
using StalkerGamma.Gui.Controls;
using StalkerGamma.Gui.Services.Shell;

namespace StalkerGamma.Gui.Services.Install;

/// <summary>What the Install page's main card shows.</summary>
public enum InstallHeroState
{
    /// <summary>Nothing installed yet: the install button and its location.</summary>
    Fresh,

    /// <summary>An install stopped part way: Resume with the options it started with.</summary>
    Resume,

    /// <summary>An install is running: live progress.</summary>
    Running,

    /// <summary>GAMMA is installed and nothing is left to resume.</summary>
    Installed,
}

/// <summary>Which part of an install run was going when it ended.</summary>
public enum InstallPhase
{
    /// <summary>Unpacking an offline archive into the cache.</summary>
    Archive,

    /// <summary>Downloading and installing Anomaly and the GAMMA mods.</summary>
    Install,

    /// <summary>Adding GAMMA to Steam, after the install itself finished.</summary>
    Steam,
}

/// <summary>Which button started the run.</summary>
public enum InstallAction
{
    /// <summary>Install GAMMA, optionally followed by Steam setup.</summary>
    Gamma,

    /// <summary>Download and unpack Anomaly only.</summary>
    AnomalyOnly,
}

public enum InstallOutcomeKind
{
    Installed,
    AnomalyInstalled,

    /// <summary>GAMMA is installed but adding it to Steam didn't finish.</summary>
    SteamIncomplete,
    Cancelled,
    Failed,
}

/// <summary>The result of an install run, worded for the page.</summary>
/// <param name="Detail">Technical detail behind "Show details", when there is any.</param>
/// <param name="FixInSettings">The fix is in Settings (ModDB blocked the download).</param>
/// <param name="FinishOnSteam">Offer to finish Steam setup on the Steam page.</param>
public sealed record InstallOutcome(
    InstallOutcomeKind Kind,
    CalloutSeverity Severity,
    string Title,
    string Message,
    string? Detail = null,
    bool FixInSettings = false,
    bool FinishOnSteam = false
);

/// <summary>Pure rules for the Install page's states and results.</summary>
public static class InstallFlow
{
    public const string SteamIncompleteTitle = "GAMMA is installed. Steam setup did not finish";

    /// <summary>One card per state, in priority order: a live run, then a resume, then what's installed.</summary>
    public static InstallHeroState SelectHero(bool installRunning, bool hasResume, bool gammaInstalled) =>
        installRunning ? InstallHeroState.Running
        : hasResume ? InstallHeroState.Resume
        : gammaInstalled ? InstallHeroState.Installed
        : InstallHeroState.Fresh;

    /// <summary>
    /// Words the end of a run. A run that fails or stops while adding GAMMA to Steam still
    /// installed GAMMA, so it never says the install failed.
    /// </summary>
    /// <param name="phase">The phase that was running when the run ended.</param>
    /// <param name="canResume">A resume file was left behind.</param>
    /// <param name="steamAppName">The Steam shortcut's name when Steam setup ran to the end.</param>
    /// <param name="steamSkippedReason">Why Steam setup was asked for but couldn't run.</param>
    /// <param name="steamWarnings">What Steam setup finished but needs the player's attention for.</param>
    public static InstallOutcome Map(
        InstallAction action,
        InstallPhase phase,
        OperationResult result,
        bool canResume,
        string? steamAppName = null,
        string? steamSkippedReason = null,
        IReadOnlyList<string>? steamWarnings = null
    )
    {
        var friendly =
            result.Outcome == OperationOutcome.Failed
                ? result.Friendly ?? FailureAdvisor.Describe(result.Error ?? new InvalidOperationException("The run failed."))
                : null;

        if (result.Outcome == OperationOutcome.Succeeded)
        {
            if (action == InstallAction.AnomalyOnly)
            {
                return new(
                    InstallOutcomeKind.AnomalyInstalled,
                    CalloutSeverity.Success,
                    "Anomaly is installed",
                    "Anomaly was downloaded and unpacked. Install GAMMA on top of it to play."
                );
            }
            if (steamSkippedReason is not null)
            {
                return new(
                    InstallOutcomeKind.SteamIncomplete,
                    CalloutSeverity.Warning,
                    SteamIncompleteTitle,
                    $"{EndSentence(steamSkippedReason)} Finish it on the Steam page.",
                    FinishOnSteam: true
                );
            }
            var play = $"Press Play on the PLAY page, or start \"{steamAppName}\" from your Steam library.";
            if (steamAppName is not null && steamWarnings is { Count: > 0 })
            {
                return new(
                    InstallOutcomeKind.Installed,
                    CalloutSeverity.Warning,
                    "GAMMA is installed and in Steam",
                    $"{EndSentence(string.Join(" ", steamWarnings))} {play}"
                );
            }
            return steamAppName is not null
                ? new(InstallOutcomeKind.Installed, CalloutSeverity.Success, "GAMMA is installed and in Steam", play)
                : new(
                    InstallOutcomeKind.Installed,
                    CalloutSeverity.Success,
                    "GAMMA is installed",
                    "Add it to Steam on the Steam page to play it through Proton."
                );
        }

        if (phase == InstallPhase.Steam)
        {
            var reason = friendly is null ? "You cancelled it." : $"{EndSentence(friendly.Title)} {EndSentence(friendly.Message)}";
            return new(
                InstallOutcomeKind.SteamIncomplete,
                CalloutSeverity.Warning,
                SteamIncompleteTitle,
                $"{reason} Finish it on the Steam page.",
                friendly?.Detail,
                FinishOnSteam: true
            );
        }

        if (phase == InstallPhase.Archive)
        {
            return friendly is null
                ? new(
                    InstallOutcomeKind.Cancelled,
                    CalloutSeverity.Info,
                    "Unpacking stopped",
                    "Files already unpacked are kept and skipped when you start again."
                )
                : new(
                    InstallOutcomeKind.Failed,
                    CalloutSeverity.Danger,
                    "The offline archive couldn't be unpacked",
                    friendly.Message,
                    friendly.Detail
                );
        }

        var what = action == InstallAction.AnomalyOnly ? "Anomaly install" : "Install";
        if (friendly is null)
        {
            return canResume
                ? new(
                    InstallOutcomeKind.Cancelled,
                    CalloutSeverity.Info,
                    $"{what} paused",
                    "Everything finished so far is kept. Press Resume to continue where it stopped."
                )
                : new(
                    InstallOutcomeKind.Cancelled,
                    CalloutSeverity.Info,
                    $"{what} cancelled",
                    "Start it again when you're ready. Archives already downloaded are reused."
                );
        }

        // An unknown error's message is the raw error, not a fix to follow, so "Then" would mislead.
        var resumeHint = friendly.Kind == FailureKind.Unknown
            ? "Press Resume to try again from where it stopped."
            : "Then press Resume to continue where it stopped.";
        var message = canResume && friendly.CanResume
            ? $"{EndSentence(friendly.Message)} {resumeHint}"
            : friendly.Message;
        return new(
            InstallOutcomeKind.Failed,
            CalloutSeverity.Danger,
            friendly.Title,
            message,
            friendly.Detail,
            FixInSettings: friendly.Kind == FailureKind.Cloudflare
        );
    }

    /// <summary>
    /// How the status bar and the desktop notification word the run, when they'd otherwise say the
    /// install failed (its Steam setup did) or that Play is ready (GAMMA isn't in Steam).
    /// </summary>
    public static RunSummary? Summarize(
        InstallPhase phase,
        OperationResult result,
        string? steamAppName,
        string? steamSkippedReason
    )
    {
        if (result.Outcome == OperationOutcome.Succeeded)
        {
            return steamAppName is not null
                ? null
                : new(
                    steamSkippedReason is null ? null : SteamIncompleteTitle,
                    "Install finished",
                    "GAMMA is installed. Open the app to add it to Steam and play.",
                    IsWarning: steamSkippedReason is not null
                );
        }
        if (phase != InstallPhase.Steam)
        {
            return null;
        }
        return result.Outcome == OperationOutcome.Failed
            ? new(
                SteamIncompleteTitle,
                "Steam setup did not finish",
                $"GAMMA is installed. {EndSentence(ShellText.FailureHeadline(result))} Open the app to finish it on the Steam page.",
                IsWarning: true
            )
            : new(
                SteamIncompleteTitle,
                "Steam setup stopped",
                "GAMMA is installed. Open the app to finish it on the Steam page.",
                IsWarning: true
            );
    }

    private static string EndSentence(string s)
    {
        s = s.Trim();
        return s.Length == 0 || s.EndsWith('.') || s.EndsWith('?') ? s : s + ".";
    }
}
