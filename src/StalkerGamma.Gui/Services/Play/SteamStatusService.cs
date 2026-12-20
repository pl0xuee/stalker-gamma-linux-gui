using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using StalkerGamma.Gui.Services.Steam;

namespace StalkerGamma.Gui.Services.Play;

/// <summary>Where GAMMA stands in Steam.</summary>
/// <param name="Steam">The Steam install and account the shortcut is looked up in; null when Steam wasn't found.</param>
/// <param name="Shortcut">GAMMA's shortcut in that account, or null when it hasn't been added.</param>
/// <param name="ProtonName">The Proton build Steam runs the shortcut with, by its display name; null when none is set.</param>
/// <param name="PrefixPath">The shortcut's Proton prefix (the pfx folder), or null when it hasn't been created.</param>
/// <param name="Problem">Why Steam's files couldn't be read, worded for the player.</param>
/// <param name="MissingComponents">Windows components the prefix still lacks; null when they weren't looked up.</param>
public sealed record SteamStatus(
    SteamInstallation? Steam,
    ShortcutEntry? Shortcut,
    string? ProtonName,
    string? PrefixPath,
    string? Problem = null,
    IReadOnlyList<string>? MissingComponents = null
)
{
    public static readonly SteamStatus NotFound = new(null, null, null, null);

    public bool SteamFound => Steam is not null;

    public bool HasShortcut => Shortcut is not null;

    public bool PrefixExists => PrefixPath is not null;
}

/// <summary>Reads GAMMA's Steam shortcut, its Proton choice and its prefix from Steam's files.</summary>
public sealed partial class SteamStatusService(
    SteamLocator locator,
    ShortcutsVdfService shortcuts,
    ConfigVdfService config,
    ProtonPrefixService prefixes,
    CompatToolCatalog catalog,
    GuiSettingsService guiSettings,
    LogService log
)
{
    /// <summary>
    /// The Steam account the player picked for the install in <paramref name="gamma"/> on the
    /// Steam page, or null for the one that signed in last. Call on the UI thread.
    /// </summary>
    public string? ChosenSteamUser(string gamma) =>
        guiSettings.Current.Steam.TryGetValue(Path.GetFullPath(gamma), out var choice) ? choice.SteamUserId : null;

    /// <summary>
    /// The Windows components the Steam page installs for the install in <paramref name="gamma"/>,
    /// with or without the extra ones as the player chose. Call on the UI thread.
    /// </summary>
    public IReadOnlyList<string> ChosenComponents(string gamma) =>
        ProtontricksService.Components(
            !guiSettings.Current.Steam.TryGetValue(Path.GetFullPath(gamma), out var choice) || choice.ExtraComponents
        );

    /// <summary>
    /// Reads Steam's files for the install in <paramref name="gamma"/>, and which of
    /// <paramref name="components"/> its prefix lacks; call off the UI thread.
    /// </summary>
    public SteamStatus Get(string gamma, string? steamUserId, IReadOnlyList<string>? components = null)
    {
        gamma = Path.GetFullPath(gamma);
        var steam = Locate(steamUserId);
        if (steam is null)
        {
            return SteamStatus.NotFound;
        }
        ShortcutEntry? shortcut;
        try
        {
            shortcut = shortcuts.FindForGamma(steam, gamma);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            log.AppendFileOnly($"Could not read {steam.ShortcutsVdfPath}: {e.Message}");
            return new SteamStatus(steam, null, null, null, "Steam's shortcut list couldn't be read.");
        }
        if (shortcut is null)
        {
            return new SteamStatus(steam, null, null, null);
        }
        string? tool = null;
        try
        {
            tool = config.GetCompatTool(steam, shortcut.UnsignedAppId);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            log.AppendFileOnly($"Could not read {steam.ConfigVdfPath}: {e.Message}");
        }
        var prefix = prefixes.PrefixExists(steam, shortcut.UnsignedAppId)
            ? Path.Join(steam.CompatDataDir, shortcut.UnsignedAppId.ToString(), "pfx")
            : null;
        return new SteamStatus(
            steam,
            shortcut,
            tool is null ? null : DisplayName(tool, steam),
            prefix,
            MissingComponents: prefix is not null && components is not null ? ProtontricksService.MissingIn(prefix, components) : null
        );
    }

    /// <summary>
    /// Steam's own name for a Valve Proton build ("proton_9" is "Proton 9.0"), or the internal
    /// name for anything else.
    /// </summary>
    internal static string ValveDisplayName(string internalName)
    {
        switch (internalName.ToLowerInvariant())
        {
            case "proton_experimental":
                return "Proton Experimental";
            case "proton_hotfix":
                return "Proton Hotfix";
        }
        var m = ValveVersionRx().Match(internalName);
        if (!m.Success)
        {
            return internalName;
        }
        // "proton_9" and "proton_10" are 9.0 and 10.0; older builds packed the minor version
        // in: "proton_63" is 6.3, "proton_513" is 5.13.
        var digits = m.Groups["v"].Value;
        var version = digits.Length == 1 || (digits.Length == 2 && digits[0] == '1')
            ? $"{digits}.0"
            : $"{digits[0]}.{digits[1..]}";
        return $"Proton {version}";
    }

    private string DisplayName(string internalName, SteamInstallation steam) =>
        catalog
            .Scan(steam.Root)
            .FirstOrDefault(t => string.Equals(t.InternalName, internalName, StringComparison.OrdinalIgnoreCase))
            ?.DisplayName
        ?? ValveDisplayName(internalName);

    private SteamInstallation? Locate(string? chosen)
    {
        var steam = locator.Locate();
        if (steam is null)
        {
            return null;
        }
        return
            chosen is not null
            && chosen != steam.UserId
            && Directory.Exists(Path.Join(steam.Root, "userdata", chosen))
            ? steam with { UserId = chosen }
            : steam;
    }

    [GeneratedRegex(@"^proton_(?<v>\d+)$", RegexOptions.IgnoreCase)]
    private static partial Regex ValveVersionRx();
}
