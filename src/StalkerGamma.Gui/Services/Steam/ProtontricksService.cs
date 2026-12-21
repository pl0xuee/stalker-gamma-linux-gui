using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace StalkerGamma.Gui.Services.Steam;

public enum ProtontricksSource
{
    /// <summary>Installed with the system's package manager (or pipx).</summary>
    Native,
    Flatpak,
}

/// <summary>Why protontricks didn't install a component.</summary>
public enum ProtontricksProblem
{
    Unknown,
    ShortcutNotFound,
    ProtonNotFound,
    SteamNotFound,
    CouldNotStart,
    DiskFull,
    ChecksumMismatch,
    Download,
    TimedOut,

    /// <summary>protontricks itself crashed (a Python traceback) before winetricks ran.</summary>
    Crashed,

    /// <summary>protontricks crashed reading Steam's appinfo, which newer Steam clients changed.</summary>
    OutdatedForSteam,
}

internal static class ProtontricksProblemExtensions
{
    /// <summary>Problems with protontricks or the shortcut rather than with one download.</summary>
    public static bool AffectsEveryComponent(this ProtontricksProblem problem) =>
        problem
            is ProtontricksProblem.ShortcutNotFound
                or ProtontricksProblem.ProtonNotFound
                or ProtontricksProblem.SteamNotFound
                or ProtontricksProblem.CouldNotStart
                or ProtontricksProblem.DiskFull
                or ProtontricksProblem.Crashed
                or ProtontricksProblem.OutdatedForSteam;
}

/// <param name="Detail">protontricks' last output line, or what stopped it.</param>
internal sealed record ComponentFailure(string Verb, ProtontricksProblem Problem, string Detail);

/// <summary>The protontricks this machine has.</summary>
/// <param name="Executable">The protontricks program, or flatpak for the Flatpak version.</param>
/// <param name="Version">E.g. "1.12.1"; null when it couldn't be read.</param>
/// <param name="MissingTools">Programs native protontricks needs that aren't installed (winetricks, cabextract).</param>
public sealed record ProtontricksInfo(
    ProtontricksSource Source,
    string Executable,
    string? Version,
    IReadOnlyList<string> MissingTools
)
{
    public bool Ready => MissingTools.Count == 0;

    /// <summary>How to start it in a terminal.</summary>
    public string DisplayCommand =>
        Source == ProtontricksSource.Flatpak ? $"flatpak run {ProtontricksService.FlatpakAppId}" : "protontricks";
}

/// <summary>
/// Installs the Windows components GAMMA needs into a shortcut's Proton prefix with
/// protontricks (Jackify protontricks_prefix port). Works with protontricks from the system
/// or from Flathub. DXVK is left out because Proton ships its own.
/// </summary>
public partial class ProtontricksService(LogService log)
{
    public const string FlatpakAppId = "com.github.Matoking.protontricks";

    public static readonly TimeSpan AttemptTimeout = TimeSpan.FromMinutes(45);

    private const int AttemptsPerComponent = 2;

    /// <summary>Runs a child process; tests replace it with a fake protontricks.</summary>
    internal Func<ProcessStartInfo, TimeSpan, CancellationToken, Action<string>?, Task<ChildResult>> RunProcess { get; set; } =
        ChildProcess.RunAsync;

    /// <summary>What every GAMMA prefix gets, from the community Linux guide.</summary>
    public static readonly string[] BaseComponents =
    [
        "d3dcompiler_43",
        "d3dcompiler_47",
        "d3dx10",
        "d3dx11_43",
        "d3dx9",
        "vcrun2022",
    ];

    /// <summary>Extra compatibility components, on by default; quartz downloads about 1.4 GB once.</summary>
    public static readonly string[] ExtraComponents = ["dx8vb", "quartz"];

    public static IReadOnlyList<string> Components(bool extras) =>
        extras ? [.. BaseComponents, .. ExtraComponents] : BaseComponents;

    /// <summary>
    /// The protontricks to use: the one on PATH, else the Flatpak; null when there is neither.
    /// Cached; <paramref name="refresh"/> looks again.
    /// </summary>
    public async Task<ProtontricksInfo?> DetectAsync(bool refresh = false, CancellationToken ct = default)
    {
        await _detectLock.WaitAsync(ct);
        try
        {
            if (refresh || !_detected)
            {
                _info = await DetectCoreAsync(ct);
                _detected = true;
            }
            return _info;
        }
        finally
        {
            _detectLock.Release();
        }
    }

    /// <summary>
    /// Lets the Flatpak version read Steam's and GAMMA's folders. Flatpak apps only see the
    /// folders they were granted, and protontricks fails with "Steam installation not found"
    /// or missing prefixes otherwise. Run once per set of folders.
    /// </summary>
    public async Task GrantAccessAsync(ProtontricksInfo pt, IEnumerable<string> paths, CancellationToken ct)
    {
        if (pt.Source != ProtontricksSource.Flatpak)
        {
            return;
        }
        var folders = paths
            .Select(p => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p)))
            // flatpak reads "path:ro" style suffixes, so a colon in a path can't be passed.
            .Where(p => !p.Contains(':'))
            .Distinct()
            .ToList();
        var key = string.Join('\n', folders);
        if (folders.Count == 0 || _granted.Contains(key))
        {
            return;
        }
        List<string> args = ["override", "--user", .. folders.Select(f => $"--filesystem={f}"), FlatpakAppId];
        log.Append($"Letting Flatpak protontricks read {string.Join(", ", folders.Select(f => HostCommands.Tilde(f)))}");
        var result = await ChildProcess.RunAsync(ChildProcess.Command(pt.Executable, args), TimeSpan.FromSeconds(30), ct);
        if (result.ExitCode != 0)
        {
            log.Append($"flatpak override failed: {LastLines(result.Output, 3)}");
            return;
        }
        _granted.Add(key);
    }

    /// <summary>
    /// Installs <paramref name="components"/> that the prefix doesn't have yet, one protontricks
    /// run per component. winetricks stops at the first verb that fails, so a single bad download
    /// in one long run would leave every later component uninstalled. Each component gets a
    /// second try after the prefix's wine processes are stopped; the rest still install when one
    /// fails, and the error names what went wrong.
    /// </summary>
    public async Task InstallComponentsAsync(
        ProtontricksInfo pt,
        SteamInstallation steam,
        CompatTool tool,
        long unsignedAppId,
        IReadOnlyList<string> components,
        Action<string>? progress,
        CancellationToken ct
    )
    {
        var pfx = PrefixDir(steam, unsignedAppId);
        var pending = MissingIn(pfx, components);
        if (pending.Count == 0)
        {
            log.Append("All Windows components are already installed");
            return;
        }

        // Naming the Proton outright keeps protontricks from working it out from Steam's
        // appinfo cache, which crashes protontricks older than 1.15.1 on current Steam clients.
        string? protonName = ProtontricksName(tool);
        log.Append($"Installing {string.Join(", ", pending)} with protontricks and {protonName}, one at a time");
        var failures = new List<ComponentFailure>();
        for (var i = 0; i < pending.Count; i++)
        {
            var verb = pending[i];
            ComponentFailure? failure = null;
            for (var attempt = 1; attempt <= AttemptsPerComponent; attempt++)
            {
                ct.ThrowIfCancellationRequested();
                progress?.Invoke($"Installing {verb} ({i + 1} of {pending.Count})");
                if (attempt > 1)
                {
                    log.Append($"Trying {verb} again");
                }

                failure = await InstallOneAsync(pt, steam, unsignedAppId, pfx, verb, protonName, ct);
                if (failure is null)
                {
                    log.Append($"Installed {verb}");
                    break;
                }
                log.Append($"{verb} didn't install: {failure.Detail}");
                await ProtonPrefixService.KillWineserverAsync(tool, pfx);
                if (failure.Problem == ProtontricksProblem.ProtonNotFound && protonName is not null)
                {
                    // protontricks lists Protons under its own names; if it doesn't know this one
                    // by ours, let it find the Proton Steam has set for the shortcut instead.
                    log.Append($"protontricks doesn't list {protonName}; letting it find the Proton Steam has set");
                    protonName = null;
                    attempt--;
                    continue;
                }
                if (failure.Problem.AffectsEveryComponent())
                {
                    // protontricks itself can't run for this shortcut; every other component would
                    // fail the same way, so say why now instead of after many slow attempts.
                    throw new InvalidOperationException(FailureMessage([failure], tool));
                }
            }
            if (failure is not null)
            {
                failures.Add(failure);
            }
        }

        if (failures.Count == 0)
        {
            log.Append("Windows components installed");
            return;
        }
        var installed = pending.Count - failures.Count;
        if (installed > 0)
        {
            log.Append($"Installed {installed} of {pending.Count} components");
        }
        throw new InvalidOperationException(FailureMessage(failures, tool));
    }

    /// <summary>One protontricks run for <paramref name="verb"/>; null when winetricks recorded it.</summary>
    private async Task<ComponentFailure?> InstallOneAsync(
        ProtontricksInfo pt,
        SteamInstallation steam,
        long unsignedAppId,
        string pfx,
        string verb,
        string? protonName,
        CancellationToken ct
    )
    {
        string output;
        try
        {
            var psi = Invocation(pt, steam, protonName, ["--no-bwrap", Id(unsignedAppId), "-q", verb]);
            var result = await RunProcess(psi, AttemptTimeout, ct, OnLine);
            output = result.Output;
        }
        catch (TimeoutException)
        {
            return new ComponentFailure(verb, ProtontricksProblem.TimedOut, $"stopped after {AttemptTimeout.TotalMinutes:0} minutes");
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            return new ComponentFailure(verb, ProtontricksProblem.CouldNotStart, e.Message);
        }

        if (ReadInstalled(pfx).Contains(verb))
        {
            return null;
        }
        var detail = LastLines(output, 1);
        if (detail.Length > 0)
        {
            log.Append(LastLines(output, 12));
        }
        return new ComponentFailure(verb, Classify(output), detail.Length == 0 ? "protontricks gave no output" : detail);
    }

    /// <summary>What a failed protontricks run most likely ran into, read from its output.</summary>
    internal static ProtontricksProblem Classify(string output)
    {
        bool Has(string text) => output.Contains(text, StringComparison.OrdinalIgnoreCase);

        if (Has("app ID could not be found") || Has("Steam app with the given app ID"))
        {
            return ProtontricksProblem.ShortcutNotFound;
        }
        if (Has("Proton installation could not be found"))
        {
            return ProtontricksProblem.ProtonNotFound;
        }
        if (Has("Steam installation") && Has("not found"))
        {
            return ProtontricksProblem.SteamNotFound;
        }
        if (Has("No space left on device"))
        {
            return ProtontricksProblem.DiskFull;
        }
        if (Has("Traceback (most recent call last)"))
        {
            return Has("appinfo") ? ProtontricksProblem.OutdatedForSteam : ProtontricksProblem.Crashed;
        }
        if (Has("sha256sum mismatch") || Has("checksum mismatch"))
        {
            return ProtontricksProblem.ChecksumMismatch;
        }
        if (
            Has("Could not resolve host")
            || Has("Temporary failure in name resolution")
            || Has("Failed to download")
            || Has("download failed")
            || Has("Connection timed out")
            || Has("Network is unreachable")
            || Has("curl: (")
        )
        {
            return ProtontricksProblem.Download;
        }
        return ProtontricksProblem.Unknown;
    }

    /// <summary>The player-facing error for components that didn't install.</summary>
    internal static string FailureMessage(IReadOnlyList<ComponentFailure> failures, CompatTool tool)
    {
        var verbs = JoinWords(failures.Select(f => f.Verb).ToList());
        var first = failures[0];
        // When the components failed in different ways, the first reason is the one to fix first.
        return first.Problem switch
        {
            ProtontricksProblem.ShortcutNotFound =>
                "protontricks can't find the GAMMA shortcut. Start Steam once and close it again so the shortcut is registered, then press Repair prerequisites.",
            ProtontricksProblem.ProtonNotFound =>
                $"protontricks can't find {tool.DisplayName}, the Proton GAMMA is set to use. Update protontricks, or pick another Proton on this page and press Update Steam setup.",
            ProtontricksProblem.SteamNotFound =>
                "protontricks can't find your Steam folder. If you use the Flatpak protontricks, press Repair prerequisites once more so it's given access.",
            ProtontricksProblem.CouldNotStart => $"protontricks couldn't be started: {first.Detail}",
            ProtontricksProblem.DiskFull =>
                $"Couldn't install {verbs}: the disk is full. Free up some space, then press Repair prerequisites.",
            ProtontricksProblem.ChecksumMismatch =>
                $"Couldn't install {verbs}: a download didn't match the checksum winetricks expects, which usually means winetricks is out of date. Update winetricks (or protontricks), then press Repair prerequisites.",
            ProtontricksProblem.Download =>
                $"Couldn't download {verbs}. Check your internet connection, then press Repair prerequisites.",
            ProtontricksProblem.OutdatedForSteam =>
                "Your protontricks is too old for the current Steam client and crashes reading Steam's app list. Update protontricks to 1.15.2 or newer, then press Repair prerequisites.",
            ProtontricksProblem.Crashed =>
                $"protontricks crashed before it could install anything: \"{first.Detail}\". Updating protontricks usually fixes this; the full output is in the log.",
            ProtontricksProblem.TimedOut =>
                $"Installing {verbs} took longer than {AttemptTimeout.TotalMinutes:0} minutes and was stopped. Press Repair prerequisites to try again.",
            _ => $"protontricks couldn't install {verbs}. Its last message was \"{first.Detail}\". The full output is in the log.",
        };
    }

    /// <summary>Of <paramref name="components"/>, those the prefix doesn't have, in order.</summary>
    public IReadOnlyList<string> MissingComponents(SteamInstallation steam, long unsignedAppId, IReadOnlyList<string> components) =>
        MissingIn(PrefixDir(steam, unsignedAppId), components);

    /// <summary>Of <paramref name="components"/>, those winetricks hasn't recorded in the prefix <paramref name="pfx"/>.</summary>
    public static IReadOnlyList<string> MissingIn(string pfx, IReadOnlyList<string> components) =>
        components.Except(ReadInstalled(pfx)).ToList();

    /// <summary>The command a player can paste into a terminal to do what setup does.</summary>
    public static string ManualCommand(
        ProtontricksInfo? pt,
        long unsignedAppId,
        IEnumerable<string> components,
        CompatTool? tool = null
    )
    {
        var tail = $"--no-bwrap {Id(unsignedAppId)} -q {string.Join(' ', components)}";
        if (tool is null)
        {
            return $"{pt?.DisplayCommand ?? "protontricks"} {tail}";
        }
        var name = ProtontricksName(tool);
        return pt?.Source == ProtontricksSource.Flatpak
            ? $"flatpak run {HostCommands.ShellQuote($"--env=PROTON_VERSION={name}")} {FlatpakAppId} {tail}"
            : $"PROTON_VERSION={HostCommands.ShellQuote(name)} protontricks {tail}";
    }

    /// <summary>
    /// The name protontricks lists <paramref name="tool"/> under, for $PROTON_VERSION: a custom
    /// build's compatibilitytool.vdf key, or the "name" in a Valve Proton's appmanifest.
    /// </summary>
    internal static string ProtontricksName(CompatTool tool)
    {
        if (!tool.IsValve)
        {
            return tool.InternalName;
        }
        var dir = Path.TrimEndingDirectorySeparator(tool.Directory);
        var folder = Path.GetFileName(dir);
        var steamapps = Path.GetDirectoryName(Path.GetDirectoryName(dir));
        if (steamapps is null || !Directory.Exists(steamapps))
        {
            return folder;
        }
        foreach (var acf in Directory.EnumerateFiles(steamapps, "appmanifest_*.acf"))
        {
            try
            {
                var state = TextVdf.Map(TextVdf.Parse(File.ReadAllText(acf)), "AppState");
                if (
                    state is not null
                    && string.Equals(TextVdf.Str(state, "installdir"), folder, StringComparison.Ordinal)
                    && TextVdf.Str(state, "name") is { Length: > 0 } name
                )
                {
                    return name;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { }
        }
        return folder;
    }

    /// <summary>
    /// Verbs winetricks recorded as installed. Whole lines only: "d3dx9" must not be satisfied
    /// by "d3dx9_43".
    /// </summary>
    internal static HashSet<string> ParseInstalled(string winetricksLog) =>
        winetricksLog
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(l => !l.StartsWith('#') && !l.Contains(' '))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>"protontricks (1.12.1)" becomes "1.12.1".</summary>
    internal static string? ParseVersion(string output)
    {
        var m = VersionRx().Match(output);
        return m.Success ? m.Groups["v"].Value : null;
    }

    private static HashSet<string> ReadInstalled(string pfx)
    {
        try
        {
            return ParseInstalled(File.ReadAllText(Path.Join(pfx, "winetricks.log")));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private async Task<ProtontricksInfo?> DetectCoreAsync(CancellationToken ct)
    {
        if (HostCommands.Find("protontricks") is { } native)
        {
            string? version = null;
            try
            {
                var result = await ChildProcess.RunAsync(ChildProcess.Command(native, ["-V"]), TimeSpan.FromSeconds(20), ct);
                version = ParseVersion(result.Output);
            }
            catch (Exception e) when (e is TimeoutException or Win32Exception or InvalidOperationException)
            {
                log.AppendFileOnly($"protontricks -V failed: {e.Message}");
            }
            var missing = new[] { "winetricks", "cabextract" }.Where(t => HostCommands.Find(t) is null).ToList();
            return new ProtontricksInfo(ProtontricksSource.Native, native, version, missing);
        }

        if (HostCommands.Find("flatpak") is { } flatpak)
        {
            try
            {
                var info = await ChildProcess.RunAsync(
                    ChildProcess.Command(flatpak, ["info", FlatpakAppId]),
                    TimeSpan.FromSeconds(20),
                    ct
                );
                if (info.ExitCode == 0)
                {
                    var version = FlatpakVersionRx().Match(info.StdOut) is { Success: true } m ? m.Groups["v"].Value : null;
                    return new ProtontricksInfo(ProtontricksSource.Flatpak, flatpak, version, []);
                }
            }
            catch (Exception e) when (e is TimeoutException or Win32Exception or InvalidOperationException)
            {
                log.AppendFileOnly($"flatpak info failed: {e.Message}");
            }
        }
        return null;
    }

    /// <summary>
    /// The process for one protontricks run. STEAM_DIR names the Steam folder outright, so
    /// protontricks can't pick a different install (e.g. a leftover Flatpak Steam).
    /// </summary>
    private static ProcessStartInfo Invocation(
        ProtontricksInfo pt,
        SteamInstallation steam,
        string? protonName,
        IEnumerable<string> args
    )
    {
        var env = new Dictionary<string, string>
        {
            ["STEAM_DIR"] = steam.Root,
            ["WINEDEBUG"] = "-all",
            ["WINETRICKS_SUPER_QUIET"] = "1",
        };
        if (protonName is not null)
        {
            env["PROTON_VERSION"] = protonName;
        }
        if (pt.Source == ProtontricksSource.Native)
        {
            var psi = ChildProcess.Command(pt.Executable, args);
            foreach (var (k, v) in env)
            {
                psi.Environment[k] = v;
            }
            return psi;
        }
        return ChildProcess.Command(
            pt.Executable,
            ["run", .. env.Select(kv => $"--env={kv.Key}={kv.Value}"), FlatpakAppId, .. args]
        );
    }

    private void OnLine(string line)
    {
        var t = line.Trim();
        if (t.Length > 0 && IsProgressLine(t))
        {
            log.Append($"  {t}");
        }
    }

    /// <summary>Winetricks lines worth surfacing: per-verb execution, downloads, problems.</summary>
    private static bool IsProgressLine(string t) =>
        t.StartsWith("Executing w_do_call", StringComparison.OrdinalIgnoreCase)
        || t.StartsWith("Downloading", StringComparison.OrdinalIgnoreCase)
        || t.Contains("error", StringComparison.OrdinalIgnoreCase)
        || t.StartsWith("warning:", StringComparison.OrdinalIgnoreCase);

    private static string PrefixDir(SteamInstallation steam, long unsignedAppId) =>
        Path.Join(ProtonPrefixService.CompatDataDir(steam, unsignedAppId), "pfx");

    private static string Id(long unsignedAppId) => unsignedAppId.ToString(CultureInfo.InvariantCulture);

    private static string JoinWords(IReadOnlyList<string> items) =>
        items.Count == 1 ? items[0] : $"{string.Join(", ", items.Take(items.Count - 1))} and {items[^1]}";

    private static string LastLines(string s, int lines) =>
        string.Join('\n', s.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).TakeLast(lines));

    private readonly SemaphoreSlim _detectLock = new(1, 1);
    private readonly HashSet<string> _granted = [];
    private ProtontricksInfo? _info;
    private bool _detected;

    [GeneratedRegex(@"\((?<v>\d[^)\s]*)\)")]
    private static partial Regex VersionRx();

    [GeneratedRegex(@"^\s*Version:\s*(?<v>\S+)", RegexOptions.Multiline)]
    private static partial Regex FlatpakVersionRx();

}
