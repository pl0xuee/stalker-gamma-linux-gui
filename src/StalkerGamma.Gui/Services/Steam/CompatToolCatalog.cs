using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace StalkerGamma.Gui.Services.Steam;

/// <param name="InternalName">The name Steam's CompatToolMapping uses, e.g. "GE-Proton10-4" or "proton_9".</param>
/// <param name="IsValve">Valve's Proton, installed as a tool in a Steam library.</param>
public sealed record CompatTool(string InternalName, string DisplayName, string Directory, bool IsValve = false)
{
    public string ProtonBinary => Path.Join(Directory, "proton");

    public override string ToString() => DisplayName;
}

/// <summary>
/// Finds installed Proton builds: custom ones in compatibilitytools.d folders (GE-Proton,
/// proton-cachyos) and Valve's Proton in every Steam library. Ranked best first: newest
/// proton-cachyos, newest GE-Proton, Proton Experimental, numbered Valve Proton newest first,
/// then anything else.
/// </summary>
public partial class CompatToolCatalog
{
    public CompatToolCatalog()
        : this(null) { }

    /// <param name="extraRoots">
    /// compatibilitytools.d folders searched besides the Steam folder's own; null for the
    /// system-wide ones and $STEAM_EXTRA_COMPAT_TOOLS_PATHS.
    /// </param>
    public CompatToolCatalog(IEnumerable<string>? extraRoots) =>
        _extraRoots = extraRoots?.ToList() ?? DefaultRoots();

    public List<CompatTool> Scan(string? steamRoot)
    {
        var roots = new List<string>();
        if (steamRoot is not null)
        {
            roots.Add(Path.Join(steamRoot, "compatibilitytools.d"));
        }
        roots.AddRange(_extraRoots);

        var tools = roots.Distinct().SelectMany(ScanCustomRoot).ToList();
        if (steamRoot is not null)
        {
            tools.AddRange(LibraryFolders(steamRoot).SelectMany(ScanLibrary));
        }
        return tools
            .DistinctBy(t => t.InternalName)
            .OrderBy(Rank)
            .ThenByDescending(t => VersionKey(t.DisplayName + " " + t.InternalName), VersionComparer.Instance)
            .ToList();
    }

    public CompatTool? PickBest(List<CompatTool> tools) => tools.FirstOrDefault();

    /// <summary>
    /// Steam's internal name for a Valve Proton folder: "Proton - Experimental" is
    /// proton_experimental, "Proton Hotfix" proton_hotfix, and "Proton 6.3" proton_63, but a
    /// .0 release drops its minor ("Proton 9.0" is proton_9). Null for anything else.
    /// </summary>
    internal static string? ValveInternalName(string folderName)
    {
        if (folderName.Equals("Proton - Experimental", StringComparison.OrdinalIgnoreCase))
        {
            return "proton_experimental";
        }
        if (folderName.Equals("Proton Hotfix", StringComparison.OrdinalIgnoreCase))
        {
            return "proton_hotfix";
        }
        var m = ValveVersionRx().Match(folderName);
        if (!m.Success)
        {
            return null;
        }
        var minor = m.Groups["minor"].Value;
        return minor is "" or "0" ? $"proton_{m.Groups["major"].Value}" : $"proton_{m.Groups["major"].Value}{minor}";
    }

    private static List<string> DefaultRoots()
    {
        var home = HostCommands.Home();
        List<string> roots =
        [
            Path.Join(home, ".steam", "root", "compatibilitytools.d"),
            "/usr/share/steam/compatibilitytools.d",
            "/usr/local/share/steam/compatibilitytools.d",
        ];
        roots.AddRange(
            (Environment.GetEnvironmentVariable("STEAM_EXTRA_COMPAT_TOOLS_PATHS") ?? "").Split(
                ':',
                StringSplitOptions.RemoveEmptyEntries
            )
        );
        return roots;
    }

    private static IEnumerable<CompatTool> ScanCustomRoot(string root) =>
        SubDirectories(root).Select(ReadCustomTool).OfType<CompatTool>();

    /// <summary>
    /// The custom Proton build in <paramref name="toolDir"/>, named as its
    /// compatibilitytool.vdf names it; null when the folder isn't one.
    /// </summary>
    internal static CompatTool? ReadCustomTool(string toolDir)
    {
        var vdf = Path.Join(toolDir, "compatibilitytool.vdf");
        if (!File.Exists(vdf) || !File.Exists(Path.Join(toolDir, "proton")))
        {
            return null;
        }
        Dictionary<string, object>? tools;
        try
        {
            tools = TextVdf.Map(TextVdf.Parse(File.ReadAllText(vdf)), "compatibilitytools", "compat_tools");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
        // The first key inside compat_tools is the name CompatToolMapping uses.
        return tools?.FirstOrDefault() is { Key: { } name, Value: Dictionary<string, object> tool }
            ? new CompatTool(name, TextVdf.Str(tool, "display_name") ?? name, toolDir)
            : null;
    }

    private static IEnumerable<CompatTool> ScanLibrary(string library)
    {
        foreach (var dir in SubDirectories(Path.Join(library, "steamapps", "common")))
        {
            var folder = Path.GetFileName(dir);
            if (
                ValveInternalName(folder) is { } name
                && File.Exists(Path.Join(dir, "proton"))
                && File.Exists(Path.Join(dir, "toolmanifest.vdf"))
            )
            {
                yield return new CompatTool(name, folder, dir, IsValve: true);
            }
        }
    }

    /// <summary>The Steam folder and every library listed in its libraryfolders.vdf.</summary>
    internal static IEnumerable<string> LibraryFolders(string steamRoot)
    {
        var libraries = new List<string> { steamRoot };
        try
        {
            var vdf = TextVdf.Parse(File.ReadAllText(Path.Join(steamRoot, "steamapps", "libraryfolders.vdf")));
            if (TextVdf.Map(vdf, "libraryfolders") is { } folders)
            {
                libraries.AddRange(
                    folders.Values.OfType<Dictionary<string, object>>().Select(f => TextVdf.Str(f, "path")).OfType<string>()
                );
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // No other libraries known; the Steam folder's own still counts.
        }
        return libraries.Select(p => Path.TrimEndingDirectorySeparator(p)).Distinct();
    }

    /// <summary>The folders in <paramref name="dir"/>; none when it's missing or unreadable.</summary>
    internal static string[] SubDirectories(string dir)
    {
        try
        {
            return System.IO.Directory.Exists(dir) ? System.IO.Directory.GetDirectories(dir) : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return []; // e.g. a root-owned 0700 folder under /usr/share, or an unmounted library
        }
    }

    private static int Rank(CompatTool t) =>
        t.InternalName.Contains("cachyos", StringComparison.OrdinalIgnoreCase) ? 0
        : t.InternalName.StartsWith("GE-Proton", StringComparison.OrdinalIgnoreCase)
            || t.InternalName.Contains("-GE-", StringComparison.OrdinalIgnoreCase)
            ? 1
        : t is { IsValve: true, InternalName: "proton_experimental" } ? 2
        : t.IsValve && ValveVersionRx().IsMatch(t.DisplayName) ? 3
        : 4;

    // long, and clamp on overflow: a date-stamped build (GE-Proton-20250101120000) exceeds
    // int range and would otherwise throw OverflowException, crashing the Steam page.
    private static long[] VersionKey(string s) =>
        NumberRx()
            .Matches(s)
            .Select(m => long.TryParse(m.Value, out var n) ? n : long.MaxValue)
            .ToArray();

    private sealed class VersionComparer : IComparer<long[]>
    {
        public static readonly VersionComparer Instance = new();

        public int Compare(long[]? x, long[]? y)
        {
            x ??= [];
            y ??= [];
            for (var i = 0; i < Math.Max(x.Length, y.Length); i++)
            {
                var xi = i < x.Length ? x[i] : 0;
                var yi = i < y.Length ? y[i] : 0;
                if (xi != yi)
                {
                    return xi.CompareTo(yi);
                }
            }
            return 0;
        }
    }

    private readonly List<string> _extraRoots;

    [GeneratedRegex(@"^Proton (?<major>\d+)(?:\.(?<minor>\d+))?$", RegexOptions.IgnoreCase)]
    private static partial Regex ValveVersionRx();

    [GeneratedRegex(@"\d+")]
    private static partial Regex NumberRx();
}
