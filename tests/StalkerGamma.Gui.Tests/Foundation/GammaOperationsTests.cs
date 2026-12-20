using System.Net.Sockets;
using Stalker.Gamma.Models;
using StalkerGamma.Gui.Services;

namespace StalkerGamma.Gui.Tests.Foundation;

public class GammaOperationsTests
{
    private static readonly IReadOnlyList<TimeSpan> NoWait = [TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero];

    private static Exception Transient() => new IOException("reset", new SocketException((int)SocketError.ConnectionReset));

    private readonly List<string> _log = [];

    private Task Retry(
        Func<bool, Task> attempt,
        bool firstResume = false,
        IReadOnlyList<TimeSpan>? delays = null,
        CancellationToken? ct = null
    ) =>
        GammaOperations.RetryTransientAsync(
            attempt,
            firstResume,
            delays ?? NoWait,
            NetworkErrors.IsTransient,
            _log.Add,
            ct ?? TestContext.Current.CancellationToken
        );

    [Fact]
    public async Task Success_RunsOnce()
    {
        var calls = new List<bool>();

        await Retry(resume =>
        {
            calls.Add(resume);
            return Task.CompletedTask;
        });

        Assert.Equal([false], calls);
        Assert.Empty(_log);
    }

    [Fact]
    public async Task TransientFailures_AreRetriedWithResume()
    {
        var calls = new List<bool>();

        await Retry(resume =>
        {
            calls.Add(resume);
            return calls.Count < 3 ? Task.FromException(Transient()) : Task.CompletedTask;
        });

        Assert.Equal([false, true, true], calls);
        Assert.Contains(_log, l => l.Contains("attempt 2 of 4", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ResumeOnTheFirstAttempt_IsKept()
    {
        var calls = new List<bool>();

        await Retry(
            resume =>
            {
                calls.Add(resume);
                return Task.CompletedTask;
            },
            firstResume: true
        );

        Assert.Equal([true], calls);
    }

    [Fact]
    public async Task GivesUpAfterTheLastDelay()
    {
        var calls = 0;

        await Assert.ThrowsAsync<IOException>(() =>
            Retry(_ =>
            {
                calls++;
                return Task.FromException(Transient());
            }, delays: [TimeSpan.Zero, TimeSpan.Zero])
        );

        Assert.Equal(3, calls);
    }

    [Fact]
    public async Task NoDelays_MeansNoRetry()
    {
        var calls = 0;

        await Assert.ThrowsAsync<IOException>(() =>
            Retry(_ =>
            {
                calls++;
                return Task.FromException(Transient());
            }, delays: [])
        );

        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task ResumeMismatch_IsNotRetried()
    {
        var calls = 0;

        await Assert.ThrowsAsync<ResumeStateException>(() =>
            Retry(_ =>
            {
                calls++;
                return Task.FromException(new ResumeStateException("left by 'update apply'"));
            })
        );

        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task CancelDuringTheWait_ThrowsOperationCanceled()
    {
        using var cts = new CancellationTokenSource();
        var calls = 0;

        var run = Retry(
            _ =>
            {
                calls++;
                return Task.FromException(Transient());
            },
            delays: [TimeSpan.FromMinutes(10)],
            ct: cts.Token
        );
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task FailureAfterCancel_IsNotRetried()
    {
        using var cts = new CancellationTokenSource();
        var calls = 0;

        await Assert.ThrowsAsync<IOException>(() =>
            Retry(
                _ =>
                {
                    calls++;
                    cts.Cancel();
                    return Task.FromException(Transient());
                },
                ct: cts.Token
            )
        );

        Assert.Equal(1, calls);
    }
}
