using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace StalkerGamma.Gui.Services.Steam;

public sealed record SteamInstallation(string Root, string UserId)
{
    public string UserConfigDir => Path.Join(Root, "userdata", UserId, "config");
    public string ShortcutsVdfPath => Path.Join(UserConfigDir, "shortcuts.vdf");
    public string ConfigVdfPath => Path.Join(Root, "config", "config.vdf");
    public string CompatDataDir => Path.Join(Root, "steamapps", "compatdata");
}

/// <summary>A Steam account that has signed in on this machine.</summary>
/// <param name="Id3">The userdata folder name (steamid64 minus 76561197960265728).</param>
/// <param name="Timestamp">When it last signed in, in Unix seconds.</param>
public sealed record SteamUser(string Id3, string? PersonaName, string? AccountName, bool MostRecent, long Timestamp)
{
    public string DisplayName => PersonaName ?? AccountName ?? Id3;

    public override string ToString() => DisplayName;
}

/// <summary>What Steam installs this machine has.</summary>
/// <param name="Root">The native Steam folder, or null when there is none.</param>
/// <param name="Users">Accounts with a userdata folder, newest sign-in first.</param>
/// <param name="DefaultUserId">
/// The account protontricks works with: the newest sign-in (highest Timestamp in
/// loginusers.vdf). protontricks only reads that account's shortcuts.vdf.
/// </param>
/// <param name="MostRecentUserId">The account Steam flags MostRecent (the one it signs in to next).</param>
/// <param name="FlatpakRoot">Flatpak Steam's folder, when installed.</param>
/// <param name="SnapRoot">Snap Steam's folder, when installed.</param>
public sealed record SteamDiscovery(
    string? Root,
    IReadOnlyList<SteamUser> Users,
    string? DefaultUserId,
    string? MostRecentUserId,
    string? FlatpakRoot,
    string? SnapRoot
)
{
    public static readonly SteamDiscovery None = new(null, [], null, null, null, null);

    /// <summary>The install for <paramref name="userId"/> when it has signed in here, else the default account.</summary>
    public SteamInstallation? Installation(string? userId = null)
    {
        if (Root is null)
        {
            return null;
        }
        var id = Users.Any(u => u.Id3 == userId) ? userId : DefaultUserId;
        return id is null ? null : new SteamInstallation(Root, id);
    }

    public SteamUser? User(string? id3) => Users.FirstOrDefault(u => u.Id3 == id3);
}

/// <summary>
/// Finds Steam's folder and its signed-in accounts. Native Steam is what setup automates;
/// Flatpak and Snap Steam are found so the page can say so and offer the manual steps.
/// </summary>
public class SteamLocator
{
    private const long SteamId64Base = 76561197960265728L;

    public SteamLocator()
        : this(null) { }

    /// <param name="home">The home folder to look in; null for the current user's.</param>
    public SteamLocator(string? home) => _home = home ?? HostCommands.Home();

    /// <summary>Native Steam with its default account, or null.</summary>
    public SteamInstallation? Locate() => Discover().Installation();

    /// <summary>Native Steam with <paramref name="preferredUserId"/> when that account exists, or null.</summary>
    public SteamInstallation? Locate(string? preferredUserId) => Discover().Installation(preferredUserId);

    public SteamDiscovery Discover()
    {
        var root = CandidateRoots().Select(Resolve).FirstOrDefault(IsSteamRoot);
        var flatpak = FlatpakRoots().FirstOrDefault(Directory.Exists);
        var snap = Path.Join(_home, "snap", "steam", "common", ".local", "share", "Steam");
        var snapRoot = Directory.Exists(snap) ? snap : null;
        if (root is null)
        {
            return SteamDiscovery.None with { FlatpakRoot = flatpak, SnapRoot = snapRoot };
        }
        var users = ReadUsers(root);
        return new SteamDiscovery(
            root,
            users,
            users.FirstOrDefault()?.Id3,
            users.FirstOrDefault(u => u.MostRecent)?.Id3,
            flatpak,
            snapRoot
        );
    }

    /// <summary>
    /// Accounts from loginusers.vdf that have a userdata folder, newest sign-in first. Without
    /// a readable loginusers.vdf, the numbered userdata folders, newest first.
    /// </summary>
    internal static List<SteamUser> ReadUsers(string root)
    {
        var userdata = Path.Join(root, "userdata");
        var users = new List<SteamUser>();
        try
        {
            var text = File.ReadAllText(Path.Join(root, "config", "loginusers.vdf"));
            var map = TextVdf.Map(TextVdf.Parse(text), "users") ?? [];
            foreach (var (key, value) in map)
            {
                if (value is not Dictionary<string, object> entry || !long.TryParse(key, out var id64) || id64 <= SteamId64Base)
                {
                    continue;
                }
                var id3 = (id64 - SteamId64Base).ToString(CultureInfo.InvariantCulture);
                if (!Directory.Exists(Path.Join(userdata, id3)))
                {
                    continue;
                }
                users.Add(
                    new SteamUser(
                        id3,
                        NonEmpty(TextVdf.Str(entry, "PersonaName")),
                        NonEmpty(TextVdf.Str(entry, "AccountName")),
                        TextVdf.Str(entry, "MostRecent") == "1",
                        long.TryParse(TextVdf.Str(entry, "Timestamp"), out var ts) ? ts : 0
                    )
                );
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // Unreadable or damaged: fall back to the userdata folders below.
        }

        if (users.Count == 0)
        {
            try
            {
                users.AddRange(
                    new DirectoryInfo(userdata)
                        .GetDirectories()
                        .Where(d => long.TryParse(d.Name, out var n) && n > 0)
                        .Select(d => new SteamUser(
                            d.Name,
                            null,
                            null,
                            false,
                            new DateTimeOffset(d.LastWriteTimeUtc).ToUnixTimeSeconds()
                        ))
                );
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return users.OrderByDescending(u => u.Timestamp).ToList();
    }

    private IEnumerable<string> CandidateRoots()
    {
        yield return Path.Join(_home, ".steam", "steam");
        yield return Path.Join(_home, ".local", "share", "Steam");
        yield return Path.Join(_home, ".steam", "root");
        yield return Path.Join(_home, ".steam", "debian-installation");
    }

    private IEnumerable<string> FlatpakRoots()
    {
        var app = Path.Join(_home, ".var", "app", "com.valvesoftware.Steam");
        yield return Path.Join(app, ".local", "share", "Steam");
        yield return Path.Join(app, "data", "Steam");
    }

    /// <summary>A folder protontricks accepts as STEAM_DIR: it has steamapps and Steam's own runtime files.</summary>
    private static bool IsSteamRoot(string? path) =>
        path is not null
        && Directory.Exists(Path.Join(path, "steamapps"))
        && (Directory.Exists(Path.Join(path, "ubuntu12_32")) || Directory.Exists(Path.Join(path, "config")));

    private static string? Resolve(string path)
    {
        try
        {
            if (!Directory.Exists(path))
            {
                return null;
            }
            var target = new DirectoryInfo(path).ResolveLinkTarget(true);
            return target?.FullName ?? Path.GetFullPath(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string? NonEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

    private readonly string _home;
}
