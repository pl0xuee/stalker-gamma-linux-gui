using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace StalkerGamma.Gui.Services.Steam;

public sealed record SteamShortcut(int SignedAppId, string AppName, string Exe, string StartDir)
{
    public long UnsignedAppId => SignedAppId < 0 ? SignedAppId + 4294967296L : SignedAppId;
}

/// <summary>A shortcut as Steam stores it, with the quotes around Exe and StartDir removed.</summary>
/// <param name="UnsignedAppId">The id compatdata folders and CompatToolMapping use.</param>
public sealed record ShortcutEntry(
    uint UnsignedAppId,
    string AppName,
    string Exe,
    string StartDir,
    string LaunchOptions
)
{
    /// <summary>Carries the tag this app writes on its shortcuts.</summary>
    public bool HasOwnTag { get; init; }
}

/// <summary>
/// Reads/writes Steam's binary shortcuts.vdf (Jackify NativeSteamService port).
/// AppIDs are random negative signed 32-bit ints; the unsigned form keys CompatToolMapping
/// and steamapps/compatdata.
/// </summary>
/// <remarks>
/// A GAMMA install's shortcut is found by, in order: this app's tag on a shortcut that starts
/// its ModOrganizer.exe; any shortcut that starts that ModOrganizer.exe; a shortcut with the
/// expected name, unless it starts another GAMMA install's ModOrganizer.exe that still exists.
/// The last rule finds a shortcut after GAMMA moved without taking over another profile's.
/// </remarks>
public class ShortcutsVdfService
{
    /// <summary>Tag this app writes on the shortcuts it creates.</summary>
    public const string OwnTag = "StalkerGammaGui";

    /// <summary>Returns (appName, exe) pairs of existing shortcuts.</summary>
    public List<SteamShortcut> List(SteamInstallation steam)
    {
        var path = steam.ShortcutsVdfPath;
        if (!File.Exists(path))
        {
            return [];
        }
        var root = BinaryVdf.Read(File.ReadAllBytes(path));
        return Entries(root)
            .Values.Select(e => new SteamShortcut(SignedId(e), Str(e, "AppName"), Str(e, "Exe"), Str(e, "StartDir")))
            .ToList();
    }

    /// <summary>
    /// The Steam shortcut that launches the GAMMA install in <paramref name="gammaPath"/>, or null.
    /// Throws IOException when shortcuts.vdf exists but can't be read.
    /// </summary>
    public ShortcutEntry? FindForGamma(SteamInstallation steam, string gammaPath) =>
        FindForGamma(steam, gammaPath, null);

    /// <summary>As <see cref="FindForGamma(SteamInstallation, string)"/>, falling back to <paramref name="appName"/>.</summary>
    public ShortcutEntry? FindForGamma(SteamInstallation steam, string gammaPath, string? appName)
    {
        var path = steam.ShortcutsVdfPath;
        if (!File.Exists(path))
        {
            return null;
        }
        var entries = Entries(BinaryVdf.Read(File.ReadAllBytes(path)));
        var key = Match(entries, Path.Join(gammaPath, "ModOrganizer.exe"), appName ?? SteamIntegrationService.DefaultAppName);
        return key is null ? null : ToEntry(entries[key]);
    }

    /// <summary>All shortcuts, as Steam stores them.</summary>
    public List<ShortcutEntry> Read(SteamInstallation steam)
    {
        var path = steam.ShortcutsVdfPath;
        return File.Exists(path) ? Entries(BinaryVdf.Read(File.ReadAllBytes(path))).Values.Select(ToEntry).ToList() : [];
    }

    /// <summary>
    /// Adds the shortcut for <paramref name="exePath"/>, or updates the one already there (see
    /// the class remarks), keeping its appid and the fields the user set: play time, artwork,
    /// collections. Steam must not be running while this is written.
    /// </summary>
    public SteamShortcut Upsert(
        SteamInstallation steam,
        string appName,
        string exePath,
        string startDir,
        string launchOptions,
        string? iconPath = null
    )
    {
        if (string.IsNullOrWhiteSpace(appName))
        {
            throw new ArgumentException("Enter a name for the Steam shortcut.", nameof(appName));
        }
        var path = steam.ShortcutsVdfPath;
        Dictionary<string, object> root;
        if (File.Exists(path))
        {
            root = BinaryVdf.Read(File.ReadAllBytes(path));
            SteamFileBackup.Rotate(path, "shortcuts");
        }
        else
        {
            root = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        }
        if (!(root.TryGetValue("shortcuts", out var s) && s is Dictionary<string, object> shortcuts))
        {
            shortcuts = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            root["shortcuts"] = shortcuts;
        }

        var existingKey = Match(Entries(root), exePath, appName);
        var entry =
            existingKey is not null
                ? (Dictionary<string, object>)shortcuts[existingKey]
                : new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
                {
                    ["ShortcutPath"] = "",
                    ["IsHidden"] = 0,
                    ["AllowDesktopConfig"] = 1,
                    ["AllowOverlay"] = 1,
                    ["OpenVR"] = 0,
                    ["Devkit"] = 0,
                    ["DevkitGameID"] = "",
                    ["DevkitOverrideAppID"] = 0,
                    ["LastPlayTime"] = 0,
                    ["IsInstalled"] = 1,
                    ["FlatpakAppID"] = "",
                };

        // Reuse any non-zero appid (some tools write positive ones) so re-runs keep pointing
        // at the same compatdata prefix and CompatToolMapping entry.
        var signedAppId = SignedId(entry) is var old and not 0 ? old : GenerateSignedAppId();
        entry["appid"] = signedAppId;
        entry["AppName"] = appName;
        entry["Exe"] = $"\"{exePath}\"";
        entry["StartDir"] = $"\"{startDir}\"";
        entry["LaunchOptions"] = launchOptions;
        // Only set the icon if we have one; don't clobber a user-set custom icon with "".
        if (!string.IsNullOrEmpty(iconPath))
        {
            entry["icon"] = iconPath;
        }
        else
        {
            entry.TryAdd("icon", "");
        }
        AddOwnTag(entry);

        var key = existingKey ?? NextKey(shortcuts.Keys).ToString(CultureInfo.InvariantCulture);
        shortcuts[key] = entry;

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        AtomicFile.WriteAllBytes(path, BinaryVdf.Write(root));
        return new SteamShortcut(signedAppId, appName, exePath, startDir);
    }

    /// <summary>
    /// Deletes every shortcut <paramref name="predicate"/> matches and renumbers the rest 0..n-1
    /// in their order, as Steam does. Returns what was removed; the file is only rewritten
    /// (after a backup) when that isn't empty. Steam must not be running.
    /// </summary>
    public List<ShortcutEntry> Remove(SteamInstallation steam, Func<ShortcutEntry, bool> predicate)
    {
        var path = steam.ShortcutsVdfPath;
        if (!File.Exists(path))
        {
            return [];
        }
        var root = BinaryVdf.Read(File.ReadAllBytes(path));
        var entries = Entries(root);
        var removed = new List<ShortcutEntry>();
        var kept = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, raw) in entries.OrderBy(kv => int.TryParse(kv.Key, out var n) ? n : int.MaxValue))
        {
            var entry = ToEntry(raw);
            if (predicate(entry))
            {
                removed.Add(entry);
            }
            else
            {
                kept[kept.Count.ToString(CultureInfo.InvariantCulture)] = raw;
            }
        }
        if (removed.Count == 0)
        {
            return removed;
        }
        SteamFileBackup.Rotate(path, "shortcuts");
        root["shortcuts"] = kept;
        AtomicFile.WriteAllBytes(path, BinaryVdf.Write(root));
        return removed;
    }

    /// <summary>
    /// <paramref name="exe"/> as an absolute, normalized path without quotes, for comparing
    /// what Steam stored with what this app would write.
    /// </summary>
    public static string NormalizeExe(string exe)
    {
        var trimmed = exe.Trim().Trim('"');
        if (!Path.IsPathFullyQualified(trimmed))
        {
            return trimmed;
        }
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(trimmed));
    }

    /// <summary>The key of the shortcut for <paramref name="exePath"/>, by the rules in the class remarks.</summary>
    private static string? Match(Dictionary<string, Dictionary<string, object>> entries, string exePath, string appName)
    {
        var exe = NormalizeExe(exePath);
        var withExe = entries.Where(kv => NormalizeExe(Str(kv.Value, "Exe")) == exe).ToList();
        if (withExe.FirstOrDefault(kv => HasTag(kv.Value)) is { Key: { } tagged })
        {
            return tagged;
        }
        if (withExe.FirstOrDefault() is { Key: { } sameExe })
        {
            return sameExe;
        }
        return entries
            .FirstOrDefault(kv =>
                string.Equals(Str(kv.Value, "AppName"), appName, StringComparison.OrdinalIgnoreCase)
                && !StartsOtherInstall(NormalizeExe(Str(kv.Value, "Exe")))
            )
            .Key;
    }

    private static bool StartsOtherInstall(string exe) =>
        Path.GetFileName(exe).Equals("ModOrganizer.exe", StringComparison.OrdinalIgnoreCase) && File.Exists(exe);

    private static Dictionary<string, Dictionary<string, object>> Entries(Dictionary<string, object> root) =>
        root.TryGetValue("shortcuts", out var s) && s is Dictionary<string, object> map
            ? map.Where(kv => kv.Value is Dictionary<string, object>)
                .ToDictionary(kv => kv.Key, kv => (Dictionary<string, object>)kv.Value)
            : [];

    private static ShortcutEntry ToEntry(Dictionary<string, object> e) =>
        new(
            unchecked((uint)SignedId(e)),
            Str(e, "AppName"),
            Str(e, "Exe"),
            Str(e, "StartDir"),
            // Not unquoted: launch options can legitimately start or end with a quote.
            e.TryGetValue("LaunchOptions", out var lo) && lo is string options ? options : ""
        )
        {
            HasOwnTag = HasTag(e),
        };

    private static bool HasTag(Dictionary<string, object> entry) =>
        entry.TryGetValue("tags", out var t)
        && t is Dictionary<string, object> tags
        && tags.Values.OfType<string>().Contains(OwnTag, StringComparer.Ordinal);

    private static void AddOwnTag(Dictionary<string, object> entry)
    {
        if (entry.TryGetValue("tags", out var t) && t is Dictionary<string, object> tags)
        {
            if (!tags.Values.OfType<string>().Contains(OwnTag, StringComparer.Ordinal))
            {
                tags[NextKey(tags.Keys).ToString(CultureInfo.InvariantCulture)] = OwnTag;
            }
            return;
        }
        entry["tags"] = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase) { ["0"] = OwnTag };
    }

    private static int NextKey(IEnumerable<string> keys) =>
        keys.Select(k => int.TryParse(k, out var n) ? n : -1).DefaultIfEmpty(-1).Max() + 1;

    private static int SignedId(Dictionary<string, object> e) =>
        e.TryGetValue("appid", out var id) && id is int i ? i : 0;

    private static string Str(Dictionary<string, object> d, string key) =>
        d.TryGetValue(key, out var v) && v is string s ? s.Trim('"') : "";

    private static int GenerateSignedAppId() => -RandomNumberGenerator.GetInt32(100_000_000, 1_000_000_000);
}
