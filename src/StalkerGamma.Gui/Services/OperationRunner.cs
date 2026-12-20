using System;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Stalker.Gamma.GammaInstallerServices;

namespace StalkerGamma.Gui.Services;

public enum OperationOutcome
{
    Succeeded,
    Cancelled,
    Failed,
}

/// <summary>What an operation is, so progress and alerts can be worded for it.</summary>
public enum OperationKind
{
    Install,
    Update,
    AnomalyInstall,
    Steam,
    Maintenance,
    UpdateCheck,
    Other,
}

/// <param name="Friendly">The failure explained for the player; null unless the outcome is Failed.</param>
/// <param name="Summary">How the shell words this run's end, when its kind alone would mislead.</param>
public sealed record OperationResult(
    OperationOutcome Outcome,
    Exception? Error = null,
    UserFacingError? Friendly = null,
    RunSummary? Summary = null
);

/// <summary>
/// The status bar line and desktop notification for a run that ended differently from what its
/// kind suggests, e.g. an install whose Steam setup didn't finish.
/// </summary>
/// <param name="Status">One line for the status bar; null for the usual "… finished".</param>
/// <param name="IsWarning">Show it as a warning rather than by the outcome.</param>
public sealed record RunSummary(string? Status, string Title, string Body, bool IsWarning);

/// <summary>
/// Runs one operation at a time (the engine's GammaProgress/StalkerGammaSettings singletons are
/// not safe for concurrent operations). Each run gets a fresh DI scope, which also disposes the
/// scoped GammaInstaller (HttpClient) afterwards. Observable so every page can grey out its
/// action buttons while a run is in flight.
/// </summary>
/// <remarks>
/// A quiet run (a background check) raises no Started/Completed events and doesn't set
/// <see cref="IsBusy"/>; when the player starts something it's cancelled and awaited first.
/// </remarks>
public class OperationRunner(
    IServiceProvider serviceProvider,
    SettingsService settingsService,
    LogService log,
    IUtilitiesReady utilitiesReady,
    GammaProgress gammaProgress
) : ObservableObject
{
    /// <summary>True while a non-quiet run is in flight.</summary>
    public bool IsBusy
    {
        get => _isBusy;
        private set => SetProperty(ref _isBusy, value);
    }

    /// <summary>Name of the running non-quiet operation.</summary>
    public string? CurrentOperation
    {
        get => _currentOperation;
        private set => SetProperty(ref _currentOperation, value);
    }

    /// <summary>Kind of the running non-quiet operation.</summary>
    public OperationKind? CurrentKind
    {
        get => _currentKind;
        private set => SetProperty(ref _currentKind, value);
    }

    /// <summary>Raised on the caller's thread when a non-quiet run starts.</summary>
    public event Action<string>? Started;

    /// <summary>Raised on the caller's thread when a non-quiet run ends.</summary>
    public event Action<string, OperationResult>? Completed;

    public async Task<OperationResult> RunAsync(
        string name,
        Func<IServiceProvider, CancellationToken, Task> work,
        OperationKind kind = OperationKind.Other,
        int? downloadThreadsOverride = null,
        bool usesEngine = true,
        bool quiet = false,
        bool useAnomalyMirror = false,
        bool useGitRepoMirror = false,
        Func<OperationResult, RunSummary?>? summarize = null
    )
    {
        var run = new Run(quiet);
        Run? preempted;
        lock (_gate)
        {
            if (_current is { } current && (quiet || !current.Quiet))
            {
                return new OperationResult(
                    OperationOutcome.Failed,
                    new InvalidOperationException(
                        $"Another operation is running: {(current.Quiet ? "a background check" : CurrentOperation)}"
                    )
                );
            }
            preempted = _current;
            _current = run;
        }

        if (!quiet)
        {
            CurrentOperation = name;
            CurrentKind = kind;
            IsBusy = true;
            Started?.Invoke(name);
            log.Append($"{name}: started");
        }
        OperationResult result;
        try
        {
            if (preempted is not null)
            {
                await preempted.CancelAndWaitAsync();
            }
            if (usesEngine)
            {
                gammaProgress.Reset();
                // Before the dependency check: whether curl is needed depends on the server URL.
                settingsService.ApplyActiveProfileToEngine(
                    downloadThreadsOverride,
                    useAnomalyMirror,
                    useGitRepoMirror
                );
                // Fail fast, not 30GB in: the CLI checks dependencies before every command.
                var (ready, reason) = utilitiesReady.Check();
                if (!ready)
                {
                    throw new MissingDependencyException(reason);
                }
            }
            using var scope = serviceProvider.CreateScope();
            var token = run.Cts.Token;
            await Task.Run(() => work(scope.ServiceProvider, token), token);
            result = new OperationResult(OperationOutcome.Succeeded);
            if (!quiet)
            {
                log.Append($"{name}: finished");
            }
        }
        catch (Exception) when (run.Cts.IsCancellationRequested)
        {
            // The engine wraps cancellation in its own exception types ("Error extracting
            // repo" with a canceled inner task), so go by the token, not the exception. An
            // OperationCanceledException without a cancel request (e.g. an HTTP timeout) is a
            // failure and falls through so its message is logged.
            result = new OperationResult(OperationOutcome.Cancelled);
            if (!quiet)
            {
                log.Append($"{name}: cancelled");
            }
        }
        catch (Exception e)
        {
            var friendly = FailureAdvisor.Describe(e);
            result = new OperationResult(OperationOutcome.Failed, e, friendly);
            if (!quiet)
            {
                log.Append($"{name} failed: {friendly.Title}. {friendly.Message}");
            }
            log.AppendFileOnly($"{name} failed: {e}");
        }
        finally
        {
            lock (_gate)
            {
                if (_current == run)
                {
                    _current = null;
                }
            }
            run.Finish();
            if (!quiet)
            {
                CurrentOperation = null;
                CurrentKind = null;
                IsBusy = false;
            }
        }
        if (summarize?.Invoke(result) is { } summary)
        {
            result = result with { Summary = summary };
        }
        if (!quiet)
        {
            Completed?.Invoke(name, result);
        }
        return result;
    }

    /// <summary>Cancels whatever is running, quiet or not.</summary>
    public void Cancel()
    {
        Run? current;
        lock (_gate)
        {
            current = _current;
        }
        current?.Cancel();
    }

    /// <summary>Completes when nothing is running.</summary>
    public async Task WhenIdle()
    {
        while (true)
        {
            Run? current;
            lock (_gate)
            {
                current = _current;
            }
            if (current is null)
            {
                return;
            }
            await current.Done;
        }
    }

    private sealed class Run(bool quiet)
    {
        private readonly TaskCompletionSource _done = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool Quiet { get; } = quiet;

        public CancellationTokenSource Cts { get; } = new();

        public Task Done => _done.Task;

        public void Cancel()
        {
            try
            {
                Cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Finished in the meantime.
            }
        }

        public Task CancelAndWaitAsync()
        {
            Cancel();
            return Done;
        }

        public void Finish()
        {
            _done.TrySetResult();
            Cts.Dispose();
        }
    }

    private readonly object _gate = new();
    private Run? _current;
    private bool _isBusy;
    private string? _currentOperation;
    private OperationKind? _currentKind;
}
