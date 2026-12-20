using System.Threading;
using System.Threading.Tasks;
using StalkerGamma.Gui.Services.Steam;

namespace StalkerGamma.Gui.Services.Play;

/// <summary>Starts GAMMA through its Steam shortcut, so Steam applies the shortcut's Proton and launch options.</summary>
public sealed class SteamLaunchService(IDesktopLauncher launcher, LogService log)
{
    /// <summary>
    /// The 64-bit game id Steam uses for a non-Steam shortcut in steam://rungameid links: the
    /// shortcut's app id in the high half and the "shortcut" type flag in the low half (as
    /// protontricks and Steam ROM Manager compute it).
    /// </summary>
    public static ulong GetGameId(uint unsignedAppId) => ((ulong)unsignedAppId << 32) | 0x02000000;

    public static string RunGameUri(uint unsignedAppId) => $"steam://rungameid/{GetGameId(unsignedAppId)}";

    /// <summary>
    /// Asks Steam to start <paramref name="shortcut"/>: through the desktop's steam:// handler,
    /// or by handing the link to the steam command when there is no handler.
    /// </summary>
    public async Task<bool> PlayAsync(ShortcutEntry shortcut, CancellationToken ct = default)
    {
        var uri = RunGameUri(shortcut.UnsignedAppId);
        log.Append($"Starting \"{shortcut.AppName}\" through Steam ({uri})");
        var viaHandler = await launcher.StartAsync("xdg-open", [uri], ct);
        if (viaHandler.Started)
        {
            return true;
        }
        log.AppendFileOnly($"xdg-open could not open {uri}: {viaHandler.Error}. Trying the steam command.");
        var viaSteam = await launcher.StartAsync("steam", [uri], ct);
        if (viaSteam.Started)
        {
            return true;
        }
        log.Append($"Steam did not start the game: {viaSteam.Error}");
        return false;
    }
}
