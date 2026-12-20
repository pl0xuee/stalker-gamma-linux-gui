using System;
using System.Collections.Generic;
using System.IO;
using Avalonia.Platform;

namespace StalkerGamma.Gui.Services.Steam;

/// <summary>
/// Installs the bundled shortcut artwork (Assets/SteamGrid, rendered by
/// scripts/gen-steam-grid.sh) into Steam's per-user grid directory so the GAMMA
/// entry gets library capsules, hero, logo and icon instead of gray placeholders.
/// </summary>
public class SteamGridArtService(LogService log)
{
    private const string AssetBase = "avares://StalkerGamma.Gui/Assets/SteamGrid/";
    private const string IconFile = "stalker-gamma-icon.png";

    /// <summary>
    /// Writes the shortcut icon to a name that doesn't depend on the appid and
    /// returns its path, for shortcuts.vdf's icon field. Never throws: art is
    /// cosmetic and must not fail the setup pipeline.
    /// </summary>
    public string? InstallIcon(SteamInstallation steam)
    {
        try
        {
            var path = Path.Join(GridDir(steam), IconFile);
            Copy("icon.png", path);
            return path;
        }
        catch (Exception e)
        {
            log.Append($"Could not write shortcut icon: {e.Message}");
            return null;
        }
    }

    /// <summary>Writes capsules/hero/logo keyed by the shortcut's unsigned appid.</summary>
    public void InstallGridArt(SteamInstallation steam, long unsignedAppId)
    {
        try
        {
            var grid = GridDir(steam);
            Copy("landscape.png", Path.Join(grid, $"{unsignedAppId}.png"));
            Copy("portrait.png", Path.Join(grid, $"{unsignedAppId}p.png"));
            Copy("hero.png", Path.Join(grid, $"{unsignedAppId}_hero.png"));
            Copy("logo.png", Path.Join(grid, $"{unsignedAppId}_logo.png"));
            log.Append($"Library artwork installed for appid {unsignedAppId}");
        }
        catch (Exception e)
        {
            log.Append($"Could not write library artwork: {e.Message}");
        }
    }

    /// <summary>
    /// Deletes the artwork for a removed shortcut, and the shared icon when no shortcut of
    /// this app is left to use it. Never throws.
    /// </summary>
    public void Remove(SteamInstallation steam, long unsignedAppId, bool removeIcon)
    {
        var grid = Path.Join(steam.UserConfigDir, "grid");
        List<string> files =
        [
            $"{unsignedAppId}.png",
            $"{unsignedAppId}p.png",
            $"{unsignedAppId}_hero.png",
            $"{unsignedAppId}_logo.png",
        ];
        if (removeIcon)
        {
            files.Add(IconFile);
        }
        foreach (var file in files)
        {
            try
            {
                File.Delete(Path.Join(grid, file));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                log.Append($"Could not delete {file} from Steam's artwork folder: {e.Message}");
            }
        }
    }

    private static string GridDir(SteamInstallation steam)
    {
        var dir = Path.Join(steam.UserConfigDir, "grid");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void Copy(string asset, string destination)
    {
        // Keep artwork the user chose for this shortcut.
        if (File.Exists(destination))
        {
            return;
        }
        using var source = AssetLoader.Open(new Uri(AssetBase + asset));
        using var dest = File.Create(destination);
        source.CopyTo(dest);
    }
}
