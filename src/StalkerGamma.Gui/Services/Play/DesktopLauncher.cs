using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace StalkerGamma.Gui.Services.Play;

/// <param name="Error">Why it didn't start, for the log; null when it started.</param>
public sealed record LaunchResult(bool Started, string? Error = null)
{
    public static readonly LaunchResult Ok = new(true);
}

/// <summary>Starts desktop programs (xdg-open, steam) that should outlive this app.</summary>
public interface IDesktopLauncher
{
    /// <summary>
    /// Starts <paramref name="program"/> and reports a failure that shows up within a few
    /// seconds: a missing program, or one that exits with an error (xdg-open with no handler).
    /// </summary>
    Task<LaunchResult> StartAsync(string program, IReadOnlyList<string> args, CancellationToken ct = default);
}

/// <summary>
/// Runs programs in their own session (setsid) from the home folder, so closing this app or
/// its terminal doesn't take the game down with it.
/// </summary>
public sealed class DesktopLauncher : IDesktopLauncher
{
    /// <summary>
    /// How long to watch for an early failure. A launcher still running after this counts as
    /// started: xdg-open can wait on steam for as long as Steam stays open.
    /// </summary>
    public static readonly TimeSpan FailureWindow = TimeSpan.FromSeconds(3);

    public async Task<LaunchResult> StartAsync(
        string program,
        IReadOnlyList<string> args,
        CancellationToken ct = default
    )
    {
        Process? process;
        try
        {
            // --wait passes the program's exit code through even when setsid has to fork.
            process = Process.Start(StartInfo("setsid", ["--wait", program, .. args]));
        }
        catch (Win32Exception)
        {
            try
            {
                process = Process.Start(StartInfo(program, args));
            }
            catch (Win32Exception e)
            {
                return new LaunchResult(false, $"{program}: {e.Message}");
            }
        }
        if (process is null)
        {
            return new LaunchResult(false, $"{program} did not start");
        }
        using (process)
        {
            using var watch = CancellationTokenSource.CreateLinkedTokenSource(ct);
            watch.CancelAfter(FailureWindow);
            try
            {
                await process.WaitForExitAsync(watch.Token);
            }
            catch (OperationCanceledException)
            {
                return LaunchResult.Ok;
            }
            return process.ExitCode == 0
                ? LaunchResult.Ok
                : new LaunchResult(false, $"{program} exited with code {process.ExitCode}");
        }
    }

    private static ProcessStartInfo StartInfo(string program, IEnumerable<string> args)
    {
        var psi = new ProcessStartInfo(program)
        {
            UseShellExecute = false,
            WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        };
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }
        return psi;
    }
}
