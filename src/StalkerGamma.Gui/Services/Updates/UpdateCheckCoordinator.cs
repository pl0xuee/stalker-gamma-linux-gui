using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;

namespace StalkerGamma.Gui.Services.Updates;

/// <summary>
/// Runs GAMMA update checks for the Updates page and the background checker, and keeps what the
/// last one found this session. Reports every result to <see cref="UpdateStatusService"/>, which
/// saves it. Use on the UI thread.
/// </summary>
public sealed partial class UpdateCheckCoordinator(
    OperationRunner runner,
    SettingsService settings,
    UpdateCheckService checks,
    UpdateStatusService status
) : ObservableObject
{
    /// <summary>The last successful check this session; null before one, or after a failure or an apply.</summary>
    [ObservableProperty]
    public partial UpdateCheckResult? Result { get; private set; }

    /// <summary>Why the last check failed, for the page; null after a success.</summary>
    [ObservableProperty]
    public partial UserFacingError? Failure { get; private set; }

    /// <summary>The player cancelled the last check.</summary>
    [ObservableProperty]
    public partial bool WasCancelled { get; private set; }

    /// <summary>A check (quiet or not) is running.</summary>
    [ObservableProperty]
    public partial bool IsChecking { get; private set; }

    /// <summary>
    /// Checks the active profile. A quiet check is the background kind: it doesn't lock the app,
    /// stays out of the log pane, and gives way to anything the player starts.
    /// </summary>
    public async Task<OperationOutcome> CheckAsync(bool quiet)
    {
        if (settings.ActiveProfile is not { } p || (quiet && runner.IsBusy))
        {
            return OperationOutcome.Cancelled;
        }
        var run = ++_generation;
        IsChecking = true;
        if (!quiet)
        {
            status.ReportGammaCheckStarted();
        }
        UpdateCheckResult? found = null;
        var result = await runner.RunAsync(
            "Update check",
            async (sp, ct) => found = await checks.CheckAsync(sp, p, ct),
            OperationKind.UpdateCheck,
            quiet: quiet
        );
        // A newer check started meanwhile (the player pressed Check during a background one).
        if (run != _generation)
        {
            return result.Outcome;
        }
        // Without an explanation the runner refused to start: something else got there first.
        if (quiet && result is { Outcome: OperationOutcome.Failed, Friendly: null })
        {
            IsChecking = false;
            return OperationOutcome.Cancelled;
        }
        IsChecking = false;
        // A background check fails silently: the runner wrote it to the log file, what the last
        // check found stays on show, and the hourly poll tries again.
        if (quiet && result.Outcome == OperationOutcome.Failed)
        {
            return result.Outcome;
        }
        WasCancelled = false;
        switch (result.Outcome)
        {
            case OperationOutcome.Succeeded:
                Failure = null;
                Result = found ?? UpdateCheckResult.Empty;
                status.ReportGammaChecked(Result.Rows.Count);
                break;
            case OperationOutcome.Failed:
                Result = null;
                Failure = DescribeFailure(
                    result.Friendly ?? FailureAdvisor.Describe(result.Error ?? new InvalidOperationException("The check failed."))
                );
                status.ReportGammaCheckFailed($"{Failure.Title}. {Failure.Message}");
                break;
            case OperationOutcome.Cancelled when !quiet:
                Failure = null;
                WasCancelled = true;
                status.ReportGammaCheckFailed(CancelledMessage);
                break;
        }
        return result.Outcome;
    }

    /// <summary>The updates were installed, so the last list no longer applies.</summary>
    public void ClearAfterApply()
    {
        Result = null;
        Failure = null;
        WasCancelled = false;
        status.ReportUpdatesApplied();
    }

    /// <summary>
    /// <see cref="FailureAdvisor"/> words its advice for an install or update run ("a download was
    /// interrupted… press Resume"). A check downloads nothing and has nothing to resume.
    /// </summary>
    internal static UserFacingError DescribeFailure(UserFacingError e) =>
        e.Kind switch
        {
            FailureKind.Network or FailureKind.Dns => e with
            {
                Title = "GAMMA's update servers couldn't be reached",
                Message = "Check your connection, then try again.",
                CanResume = false,
            },
            FailureKind.Cloudflare => e with
            {
                Message = "ModDB wants to confirm a real browser is asking. Add a browser session in Settings > Network, then try again.",
                CanResume = false,
            },
            _ => e with { Message = e.Message.Replace(" press Resume", " try again", StringComparison.Ordinal), CanResume = false },
        };

    public const string CancelledMessage = "The check was cancelled before it finished.";

    private int _generation;
}
