using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace StalkerGamma.Gui.Services.Steam;

/// <summary>
/// Closes and restarts native Steam. Asks Steam to quit with <c>steam -shutdown</c> first,
/// so it saves its files and closes cleanly, and only kills it when that doesn't work. Only
/// this user's processes are ever looked at or signalled.
/// </summary>
public class SteamProcessService(LogService log)
{
    public static readonly TimeSpan GracefulTimeout = TimeSpan.FromSeconds(20);
    public static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(180);

    /// <summary>How long steamwebhelper must stay up before Steam counts as started (Jackify uses 20 s).</summary>
    private static readonly TimeSpan StableFor = TimeSpan.FromSeconds(20);

    // Exact process-name matches (-x): a substring/cmdline match also hits steamcmd,
    // steamtinkerlaunch, Steam ROM Manager or `tail -f steamwebhelper.log`, and the SIGKILL
    // fallback would take those down too.
    public bool IsRunning() => Pgrep("steamwebhelper");

    /// <summary>
    /// The main client alone counts too: a Steam that is updating or whose webhelper crashed
    /// is still alive and will overwrite shortcuts.vdf/config.vdf when it saves or exits.
    /// </summary>
    public bool AnyRunning() => Pgrep("steamwebhelper") || Pgrep("steam");

    /// <summary>The steam command on PATH, else the Steam folder's steam.sh, or null when neither exists.</summary>
    public static string? FindSteamCommand(string steamRoot)
    {
        if (HostCommands.Find("steam") is { } onPath)
        {
            return onPath;
        }
        var script = Path.Join(steamRoot, "steam.sh");
        return HostCommands.IsExecutable(script) ? script : null;
    }

    public async Task ShutdownAsync(string steamRoot, CancellationToken ct = default)
    {
        if (!AnyRunning())
        {
            log.Append("Steam isn't running");
            return;
        }
        log.Append("Asking Steam to close");
        if (FindSteamCommand(steamRoot) is { } steam)
        {
            StartDetached(steam, "-shutdown");
            if (await WaitForExitAsync(GracefulTimeout, ct))
            {
                log.Append("Steam closed");
                return;
            }
        }

        log.Append("Steam didn't close by itself; stopping it");
        Signal(null);
        if (await WaitForExitAsync(TimeSpan.FromSeconds(10), ct))
        {
            log.Append("Steam stopped");
            return;
        }
        Signal("-KILL");
        if (!await WaitForExitAsync(TimeSpan.FromSeconds(5), ct))
        {
            // Writing the VDFs now would race the client, which overwrites them on exit.
            throw new InvalidOperationException("Steam didn't close. Quit it from its Steam menu, then try again.");
        }
        log.Append("Steam stopped");
    }

    /// <summary>
    /// Starts Steam detached, so it outlives this app, and returns without waiting for it.
    /// Throws when neither the steam command nor steam.sh exists.
    /// </summary>
    public void Start(string steamRoot)
    {
        var steam =
            FindSteamCommand(steamRoot)
            ?? throw new InvalidOperationException(
                "Can't find the steam command or steam.sh, so Steam can't be started. Start it yourself."
            );
        log.Append("Starting Steam");
        StartDetached(steam, "-foreground");
    }

    /// <summary>True once steamwebhelper has stayed up for a while; false when <paramref name="timeout"/> passes first.</summary>
    public async Task<bool> WaitUntilUpAsync(TimeSpan timeout, CancellationToken ct)
    {
        DateTime? upSince = null;
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            await Task.Delay(2000, ct);
            if (IsRunning())
            {
                upSince ??= DateTime.UtcNow;
                if (DateTime.UtcNow - upSince >= StableFor)
                {
                    log.Append("Steam is running");
                    return true;
                }
            }
            else
            {
                upSince = null;
            }
        }
        log.Append("Steam didn't finish starting in time");
        return false;
    }

    /// <summary>
    /// Waits until no Steam process is left. steamwebhelper exits first, but the main client
    /// lingers several seconds writing registry.vdf; a new Steam started in that window
    /// defers to the dying one and exits, leaving nothing running.
    /// </summary>
    private async Task<bool> WaitForExitAsync(TimeSpan timeout, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (AnyRunning())
        {
            if (DateTime.UtcNow >= deadline)
            {
                return false;
            }
            await Task.Delay(1000, ct);
        }
        return true;
    }

    /// <summary>
    /// Runs Steam in its own session with no pipes to this app and the home folder as working
    /// directory, so neither closing the app nor its working directory affects Steam.
    /// </summary>
    private static void StartDetached(string steam, string argument)
    {
        var psi = ChildProcess.Command(
            "/bin/sh",
            ["-c", "setsid \"$0\" \"$@\" >/dev/null 2>&1 </dev/null &", steam, argument]
        );
        psi.UseShellExecute = false;
        psi.WorkingDirectory = HostCommands.Home();
        using var shell = Process.Start(psi);
        shell?.WaitForExit(5000);
    }

    private static bool Pgrep(string name) => ChildProcess.Quick("pgrep", "-u", User, "-x", name) == 0;

    private static void Signal(string? signal)
    {
        foreach (var name in new[] { "steam", "steamwebhelper" })
        {
            if (signal is null)
            {
                ChildProcess.Quick("pkill", "-u", User, "-x", name);
            }
            else
            {
                ChildProcess.Quick("pkill", signal, "-u", User, "-x", name);
            }
        }
    }

    private static readonly string User = HostCommands.CurrentUser();
}
