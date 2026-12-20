using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using StalkerGamma.Gui.Models;
using StalkerGamma.Gui.Utilities;

namespace StalkerGamma.Gui.Services.Steam;

/// <summary>What Steam setup needs, as found on this machine.</summary>
/// <param name="Steam">The native Steam install, or null when there is none.</param>
/// <param name="Tools">Proton builds found, best first.</param>
/// <param name="ProtontricksVersion">Null when protontricks isn't installed.</param>
/// <param name="Mo2Exe">Full path of the profile's ModOrganizer.exe, or null without a profile.</param>
/// <param name="Problems">What blocks Steam setup, worded for the player; empty when it can run.</param>
/// <param name="Infos">What was found, one line each.</param>
public sealed record SteamPreflight(
    SteamInstallation? Steam,
    IReadOnlyList<CompatTool> Tools,
    string? ProtontricksVersion,
    string? Mo2Exe,
    IReadOnlyList<string> Problems,
    IReadOnlyList<string> Infos
)
{
    public bool Ok => Problems.Count == 0;
}

/// <summary>Checks Steam, Proton, protontricks and the GAMMA install before Steam setup.</summary>
public class SteamPreflightService(
    SteamLocator steamLocator,
    CompatToolCatalog compatToolCatalog,
    ProtontricksService protontricks
)
{
    public const string ProtontricksHint =
        "Install protontricks from your distro's package manager (pacman, apt or dnf), or run: pipx install protontricks";

    /// <summary>
    /// Everything Steam setup needs for <paramref name="p"/>. A missing ModOrganizer.exe is a
    /// problem; pass null to check only the machine.
    /// </summary>
    public async Task<SteamPreflight> CheckAsync(CliProfile? p, CancellationToken ct)
    {
        var problems = new List<string>();
        var infos = new List<string>();

        SteamInstallation? steam = null;
        List<CompatTool> tools = [];
        try
        {
            steam = steamLocator.Locate();
            tools = compatToolCatalog.Scan(steam?.Root);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            problems.Add($"Could not read the Steam folder: {e.Message}");
        }
        if (steam is null)
        {
            problems.Add("Steam isn't installed, or hasn't been signed in to yet. The Flatpak version of Steam isn't supported.");
        }
        else
        {
            infos.Add($"Steam: {steam.Root} (user {steam.UserId})");
        }

        var (ptOk, version) = await protontricks.IsAvailableAsync(ct);
        if (ptOk)
        {
            infos.Add($"protontricks: {version}");
        }
        else
        {
            problems.Add($"protontricks isn't installed. {ProtontricksHint}");
        }

        if (compatToolCatalog.PickBest(tools) is { } best)
        {
            infos.Add($"Proton: {best.DisplayName}");
        }
        else
        {
            problems.Add("No Proton found in Steam's compatibilitytools.d folder. Install proton-cachyos or GE-Proton.");
        }

        string? mo2Exe = null;
        if (p is null)
        {
            problems.Add(Strings.NoActiveProfile);
        }
        else
        {
            mo2Exe = Path.GetFullPath(new GammaLayout(p.Gamma).Mo2Exe);
            if (File.Exists(mo2Exe))
            {
                infos.Add($"Mod Organizer: {mo2Exe}");
            }
            else
            {
                problems.Add($"ModOrganizer.exe isn't at {mo2Exe}. Install GAMMA first.");
            }
        }

        return new SteamPreflight(steam, tools, ptOk ? version : null, mo2Exe, problems, infos);
    }

    /// <summary>The setup run for <paramref name="p"/> with <paramref name="tool"/> under <paramref name="appName"/>.</summary>
    public SteamSetupContext ToContext(SteamPreflight pf, CompatTool tool, string appName, CliProfile p) =>
        new(
            pf.Steam ?? throw new ArgumentException("Steam wasn't found.", nameof(pf)),
            tool,
            appName,
            pf.Mo2Exe ?? Path.GetFullPath(new GammaLayout(p.Gamma).Mo2Exe),
            SteamIntegrationService.BuildLaunchOptions([p.Anomaly, p.Gamma, p.Cache])
        );

    /// <summary>
    /// The setup run that ends a one-click install, using the best Proton found. Called before
    /// the install, so a missing ModOrganizer.exe isn't a problem here; the caller checks it
    /// once the install finishes.
    /// </summary>
    public async Task<(SteamSetupContext? Ctx, string Problem)> BuildContextForProfileAsync(
        CliProfile p,
        CancellationToken ct
    )
    {
        var pf = await CheckAsync(p, ct);
        var mo2Missing = pf.Mo2Exe is not null && !File.Exists(pf.Mo2Exe);
        var blocking = pf.Problems.Count - (mo2Missing ? 1 : 0);
        var tool = compatToolCatalog.PickBest([.. pf.Tools]);
        if (blocking > 0 || pf.Steam is null || tool is null)
        {
            return (null, pf.Problems[0]);
        }
        return (ToContext(pf, tool, SteamIntegrationService.DefaultAppName, p), "");
    }
}
