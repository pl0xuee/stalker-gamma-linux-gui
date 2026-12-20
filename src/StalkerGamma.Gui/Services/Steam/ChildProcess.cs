using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace StalkerGamma.Gui.Services.Steam;

/// <param name="Output">The last lines of stdout and stderr, interleaved as they arrived.</param>
public sealed record ChildResult(int ExitCode, string StdOut, string Output);

/// <summary>
/// Runs a helper program (pgrep, protontricks, proton) to completion with a timeout. Both pipes
/// are read as lines and the readers are always awaited, also after a kill, so no read is left
/// running against a disposed process.
/// </summary>
public static class ChildProcess
{
    private const int KeptLines = 400;

    /// <summary>How long to keep reading after exit: wine daemons can inherit the pipes and hold them open.</summary>
    private static readonly TimeSpan DrainTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Throws TimeoutException when <paramref name="timeout"/> passes and OperationCanceledException
    /// when <paramref name="ct"/> is cancelled; the process tree is killed in both cases.
    /// </summary>
    public static async Task<ChildResult> RunAsync(
        ProcessStartInfo psi,
        TimeSpan timeout,
        CancellationToken ct,
        Action<string>? onLine = null
    )
    {
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        psi.UseShellExecute = false;

        using var p =
            Process.Start(psi) ?? throw new InvalidOperationException($"Couldn't start {psi.FileName}");
        var stdout = new Queue<string>();
        var all = new Queue<string>();
        using var readCts = new CancellationTokenSource();
        var pumps = Task.WhenAll(Pump(p.StandardOutput, stdout), Pump(p.StandardError, null));

        using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        waitCts.CancelAfter(timeout);
        var timedOut = false;
        try
        {
            await p.WaitForExitAsync(waitCts.Token);
        }
        catch (OperationCanceledException)
        {
            timedOut = !ct.IsCancellationRequested;
            try
            {
                p.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // Exited in the meantime.
            }
        }

        try
        {
            await pumps.WaitAsync(DrainTimeout, CancellationToken.None);
        }
        catch (TimeoutException)
        {
            // A wine daemon still holds the pipes. Pump swallows its own errors, so a read that
            // ignores the cancellation can be left behind without an unobserved exception.
            await readCts.CancelAsync();
            await Task.WhenAny(pumps, Task.Delay(DrainTimeout, CancellationToken.None));
        }

        ct.ThrowIfCancellationRequested();
        if (timedOut)
        {
            throw new TimeoutException($"{Path.GetFileName(psi.FileName)} didn't finish within {Describe(timeout)}");
        }
        lock (all)
        {
            return new ChildResult(p.ExitCode, string.Join('\n', stdout), string.Join('\n', all));
        }

        async Task Pump(StreamReader reader, Queue<string>? own)
        {
            try
            {
                while (await reader.ReadLineAsync(readCts.Token) is { } line)
                {
                    lock (all)
                    {
                        Keep(all, line);
                        if (own is not null)
                        {
                            Keep(own, line);
                        }
                    }
                    onLine?.Invoke(line);
                }
            }
            catch (Exception e) when (e is OperationCanceledException or IOException or ObjectDisposedException)
            {
                // Abandoned after the drain timeout, or the pipe broke when the process was killed.
            }
        }
    }

    private static void Keep(Queue<string> lines, string line)
    {
        lines.Enqueue(line);
        if (lines.Count > KeptLines)
        {
            lines.Dequeue();
        }
    }

    private static string Describe(TimeSpan t) =>
        t.TotalMinutes >= 1 ? $"{t.TotalMinutes:0} min" : $"{t.TotalSeconds:0} s";

    /// <summary>A start info with <paramref name="args"/> passed as separate arguments, never through a shell.</summary>
    public static ProcessStartInfo Command(string file, IEnumerable<string> args)
    {
        var psi = new ProcessStartInfo { FileName = file };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }
        return psi;
    }

    /// <summary>Exit code of a quick command, or -1 when it couldn't be started or took over 10 s.</summary>
    public static int Quick(string file, params string[] args)
    {
        try
        {
            var psi = Command(file, args);
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.UseShellExecute = false;
            using var p = Process.Start(psi);
            if (p is null)
            {
                return -1;
            }
            var drain = Task.WhenAll(p.StandardOutput.ReadToEndAsync(), p.StandardError.ReadToEndAsync());
            var exited = p.WaitForExit(10_000);
            if (!exited)
            {
                p.Kill(entireProcessTree: true);
            }
            try
            {
                drain.Wait(DrainTimeout);
            }
            catch (AggregateException)
            {
                // The pipe broke when the process was killed.
            }
            return exited ? p.ExitCode : -1;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return -1;
        }
    }
}
