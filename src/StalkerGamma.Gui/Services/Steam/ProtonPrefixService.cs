using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace StalkerGamma.Gui.Services.Steam;

/// <summary>
/// Creates the Proton prefix for a shortcut without launching anything through Steam
/// (Jackify automated_prefix_creation port): `proton run wineboot -u` with
/// STEAM_COMPAT_DATA_PATH, DISPLAY blanked so it runs invisibly.
/// </summary>
public class ProtonPrefixService(LogService log)
{
    public static readonly TimeSpan WinebootTimeout = TimeSpan.FromSeconds(180);

    public async Task CreateAsync(
        SteamInstallation steam,
        CompatTool tool,
        long unsignedAppId,
        CancellationToken ct = default
    )
    {
        var compatData = CompatDataDir(steam, unsignedAppId);
        var pfx = Path.Join(compatData, "pfx");
        if (PrefixExists(steam, unsignedAppId))
        {
            log.Append($"Proton prefix already exists at {pfx}");
            return;
        }
        Directory.CreateDirectory(compatData);

        log.Append($"Creating the Proton prefix with {tool.DisplayName}");
        var psi = ChildProcess.Command(tool.ProtonBinary, ["run", "wineboot", "-u"]);
        psi.Environment["STEAM_COMPAT_CLIENT_INSTALL_PATH"] = steam.Root;
        psi.Environment["STEAM_COMPAT_DATA_PATH"] = compatData;
        psi.Environment["WINEDEBUG"] = "-all";
        psi.Environment["DISPLAY"] = "";
        psi.Environment["WAYLAND_DISPLAY"] = "";
        try
        {
            await ChildProcess.RunAsync(psi, WinebootTimeout, ct);
        }
        catch (TimeoutException)
        {
            // wineboot sometimes hangs after the prefix is complete; the files decide.
            log.Append("wineboot is taking long; checking whether the prefix is there");
            await KillWineserverAsync(tool, pfx);
        }
        catch (OperationCanceledException)
        {
            await KillWineserverAsync(tool, pfx);
            throw;
        }

        // Success is the prefix existing, not wineboot's exit code.
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < deadline)
        {
            if (PrefixExists(steam, unsignedAppId))
            {
                log.Append($"Proton prefix created at {pfx}");
                return;
            }
            await Task.Delay(1000, ct);
        }
        throw new InvalidOperationException(
            $"Proton didn't create the prefix. Check that {tool.DisplayName} starts other games, or pick another Proton."
        );
    }

    public bool PrefixExists(SteamInstallation steam, long unsignedAppId) =>
        File.Exists(Path.Join(CompatDataDir(steam, unsignedAppId), "pfx", "system.reg"));

    /// <summary>steamapps/compatdata/&lt;appid&gt;: the prefix and Proton's own files for the shortcut.</summary>
    public static string CompatDataDir(SteamInstallation steam, long unsignedAppId) =>
        Path.Join(steam.CompatDataDir, unsignedAppId.ToString(CultureInfo.InvariantCulture));

    /// <summary>Deletes the shortcut's whole compatdata folder. Steam must not be running.</summary>
    public void Delete(SteamInstallation steam, long unsignedAppId)
    {
        var dir = CompatDataDir(steam, unsignedAppId);
        if (Directory.Exists(dir))
        {
            Directory.Delete(dir, recursive: true);
            log.Append($"Deleted the Proton prefix at {dir}");
        }
    }

    /// <summary>
    /// Stops the wine processes of one prefix with the Proton build's own wineserver. A bare
    /// `wineserver -k` would target ~/.wine and leave this prefix's processes running.
    /// </summary>
    public static async Task KillWineserverAsync(CompatTool tool, string prefix)
    {
        var wineserver = new[] { "files", "dist" }
            .Select(d => Path.Join(tool.Directory, d, "bin", "wineserver"))
            .FirstOrDefault(File.Exists);
        if (wineserver is null || !Directory.Exists(prefix))
        {
            return;
        }
        var psi = ChildProcess.Command(wineserver, ["-k"]);
        psi.Environment["WINEPREFIX"] = prefix;
        try
        {
            await ChildProcess.RunAsync(psi, TimeSpan.FromSeconds(15), CancellationToken.None);
        }
        catch (Exception e) when (e is TimeoutException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Best effort: nothing to stop, or wineserver itself is stuck.
        }
    }
}
