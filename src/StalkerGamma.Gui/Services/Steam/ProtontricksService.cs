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
    /// Installs <paramref name="components"/> that the prefix doesn't have yet. Retries twice
    /// with whatever is still missing, stopping the prefix's wine processes in between.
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
        var pending = components.Except(ReadInstalled(pfx)).ToList();
        if (pending.Count == 0)
        {
            log.Append("All Windows components are already installed");
            return;
        }

        const int attempts = 3;
        for (var attempt = 1; attempt <= attempts; attempt++)
        {
            var batch = pending;
            log.Append(
                attempt == 1
                    ? $"Installing {string.Join(", ", batch)} with protontricks"
                    : $"Trying again ({attempt} of {attempts}): {string.Join(", ", batch)}"
            );
            progress?.Invoke(Describe(batch, null));

            string output;
            try
            {
                var psi = Invocation(pt, steam, ["--no-bwrap", Id(unsignedAppId), "-q", .. batch]);
                var result = await ChildProcess.RunAsync(
                    psi,
                    AttemptTimeout,
                    ct,
                    line => OnLine(line, batch, progress)
                );
                output = result.ExitCode == 0 ? "" : result.Output;
            }
            catch (TimeoutException e)
            {
                output = e.Message;
            }

            pending = components.Except(ReadInstalled(pfx)).ToList();
            if (pending.Count == 0)
            {
                log.Append("Windows components installed");
                return;
            }
            if (!string.IsNullOrWhiteSpace(output))
            {
                log.Append(LastLines(output, 8));
            }
            await ProtonPrefixService.KillWineserverAsync(tool, pfx);
        }
        throw new InvalidOperationException(
            $"protontricks couldn't install {JoinWords(pending)}. Check your internet connection, then press Repair prerequisites."
        );
    }

    /// <summary>Of <paramref name="components"/>, those the prefix doesn't have, in order.</summary>
    public IReadOnlyList<string> MissingComponents(SteamInstallation steam, long unsignedAppId, IReadOnlyList<string> components) =>
        MissingIn(PrefixDir(steam, unsignedAppId), components);

    /// <summary>Of <paramref name="components"/>, those winetricks hasn't recorded in the prefix <paramref name="pfx"/>.</summary>
    public static IReadOnlyList<string> MissingIn(string pfx, IReadOnlyList<string> components) =>
        components.Except(ReadInstalled(pfx)).ToList();

    /// <summary>The command a player can paste into a terminal to do what setup does.</summary>
    public static string ManualCommand(ProtontricksInfo? pt, long unsignedAppId, IEnumerable<string> components) =>
        $"{pt?.DisplayCommand ?? "protontricks"} --no-bwrap {Id(unsignedAppId)} -q {string.Join(' ', components)}";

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
    private static ProcessStartInfo Invocation(ProtontricksInfo pt, SteamInstallation steam, IEnumerable<string> args)
    {
        var env = new Dictionary<string, string>
        {
            ["STEAM_DIR"] = steam.Root,
            ["WINEDEBUG"] = "-all",
            ["WINETRICKS_SUPER_QUIET"] = "1",
        };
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

    private void OnLine(string line, IReadOnlyList<string> batch, Action<string>? progress)
    {
        var t = line.Trim();
        if (t.Length == 0)
        {
            return;
        }
        if (CallRx().Match(t) is { Success: true } call)
        {
            progress?.Invoke(Describe(batch, call.Groups["verb"].Value));
        }
        if (IsProgressLine(t))
        {
            log.Append($"  {t}");
        }
    }

    private static string Describe(IReadOnlyList<string> batch, string? verb)
    {
        if (verb is null || !batch.Contains(verb, StringComparer.OrdinalIgnoreCase))
        {
            return batch.Count == 1 ? $"Installing {batch[0]}" : $"Installing {batch.Count} components";
        }
        var index = batch.ToList().FindIndex(v => v.Equals(verb, StringComparison.OrdinalIgnoreCase)) + 1;
        return $"Installing {verb} ({index} of {batch.Count})";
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

    [GeneratedRegex(@"^Executing w_do_call (?<verb>\S+)")]
    private static partial Regex CallRx();
}
