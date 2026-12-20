using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using StalkerGamma.Gui.Models;
using StalkerGamma.Gui.Utilities;

namespace StalkerGamma.Gui.Services;

/// <summary>
/// The MO2 side of profiles: which MO2 profiles a GAMMA folder has, which one ModOrganizer.ini
/// opens, and making a config profile's MO2 profile usable when it becomes active.
/// </summary>
public sealed class Mo2ProfileService(IHttpClientFactory httpClientFactory, LogService log)
{
    private static readonly TimeSpan ModListDownloadTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Mirror of the CLI's CliProfile.SetActiveAsync, minus the Active flag (SettingsService owns
    /// that). When GAMMA is installed, makes sure the profile's MO2 profile has a modlist.txt
    /// (downloading the default list if needed) and selects it in ModOrganizer.ini. Does nothing
    /// when GAMMA isn't installed yet.
    /// </summary>
    public async Task SetActiveProfileAsync(CliProfile p, CancellationToken ct)
    {
        var layout = new GammaLayout(p.Gamma);
        if (!File.Exists(layout.ModOrganizerIni))
        {
            return;
        }
        if (!CliProfile.IsValidMo2ProfileName(p.Mo2Profile))
        {
            throw new ArgumentException($"'{p.Mo2Profile}' isn't a valid MO2 profile name.");
        }
        ProfileUtility.ValidateProfileExists(p.Gamma);
        var modListPath = layout.ModListPath(p.Mo2Profile);
        // Keyed on modlist.txt, not the folder, and the folder is only created once the download
        // succeeded: an earlier offline attempt must not leave an empty profile that is never
        // repaired.
        if (!File.Exists(modListPath))
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(ModListDownloadTimeout);
            var modList = await httpClientFactory
                .CreateClient(GuiHttp.ClientName)
                .GetStringAsync(p.ModListUrl, timeout.Token);
            Directory.CreateDirectory(layout.ProfileDir(p.Mo2Profile));
            await AtomicFile.WriteAllTextAsync(modListPath, modList, ct);
            log.Append($"Created MO2 profile '{p.Mo2Profile}' from the default mod list");
        }
        if (ListProfiles(p.Gamma).Contains(p.Mo2Profile))
        {
            await SetSelectedProfileAsync(p.Gamma, p.Mo2Profile, ct);
        }
    }

    /// <summary>MO2 profile folder names, sorted; empty when GAMMA has no profiles folder.</summary>
    public IReadOnlyList<string> ListProfiles(string gamma)
    {
        var dir = new GammaLayout(gamma).ProfilesDir;
        if (!Directory.Exists(dir))
        {
            return [];
        }
        return new DirectoryInfo(dir)
            .GetDirectories()
            .Select(d => d.Name)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>The profile ModOrganizer.ini opens, or null when there's no ini or no entry.</summary>
    public string? GetSelectedProfile(string gamma)
    {
        var ini = new GammaLayout(gamma).ModOrganizerIni;
        return File.Exists(ini) ? ModOrganizerIni.GetSelectedProfile(File.ReadAllText(ini)) : null;
    }

    /// <exception cref="ArgumentException">The name isn't a usable folder name.</exception>
    /// <exception cref="FileNotFoundException">GAMMA has no ModOrganizer.ini.</exception>
    public async Task SetSelectedProfileAsync(string gamma, string name, CancellationToken ct)
    {
        if (!CliProfile.IsValidMo2ProfileName(name))
        {
            throw new ArgumentException($"'{name}' isn't a valid MO2 profile name.", nameof(name));
        }
        var ini = new GammaLayout(gamma).ModOrganizerIni;
        if (!File.Exists(ini))
        {
            throw new FileNotFoundException("ModOrganizer.ini wasn't found. Install GAMMA first.", ini);
        }
        var text = await File.ReadAllTextAsync(ini, ct);
        await AtomicFile.WriteAllTextAsync(ini, ModOrganizerIni.SetSelectedProfile(text, name), ct);
        log.Append($"MO2 will open the '{name}' profile");
    }
}
