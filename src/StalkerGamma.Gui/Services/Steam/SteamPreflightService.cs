using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using StalkerGamma.Gui.Models;
using StalkerGamma.Gui.Utilities;

namespace StalkerGamma.Gui.Services.Steam;

/// <summary>What Steam setup needs, as found on this machine.</summary>
/// <param name="Steam">The native Steam install with the chosen account, or null when there is none.</param>
/// <param name="Tools">Proton builds found, best first.</param>
/// <param name="ProtontricksVersion">Null when protontricks isn't installed or its version is unknown.</param>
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

    public SteamDiscovery Discovery { get; init; } = SteamDiscovery.None;

    public ProtontricksInfo? Protontricks { get; init; }

    public DistroInfo Distro { get; init; } = new("linux", [], "Linux");

    /// <summary>The steam command or steam.sh exists, so Steam can be restarted.</summary>
    public bool CanStartSteam { get; init; }

    /// <summary>This app runs inside Steam, which setup would close along with it.</summary>
    public bool StartedBySteam { get; init; }

    /// <summary>Anomaly or Mod Organizer runs, and closing Steam would end it.</summary>
    public bool GameRunning { get; init; }

    /// <summary>The GAMMA install's shortcut, when it's in Steam.</summary>
    public ShortcutEntry? Shortcut { get; init; }

    /// <summary>The Proton Steam is set to use for <see cref="Shortcut"/>.</summary>
    public string? MappedTool { get; init; }

    public bool PrefixExists { get; init; }

    /// <summary>The ModOrganizer.exe exists.</summary>
    public bool Mo2Installed { get; init; }
}

/// <summary>Checks Steam, Proton, protontricks and the GAMMA install before Steam setup.</summary>
public class SteamPreflightService(
    SteamLocator steamLocator,
    CompatToolCatalog compatToolCatalog,
    ProtontricksService protontricks,
    ShortcutsVdfService shortcutsVdf,
    ConfigVdfService configVdf,
    ProtonPrefixService prefixService,
    GameProcessService gameProcess,
    GuiSettingsService guiSettings
)
{
    public const string Mo2Missing = "Mod Organizer isn't installed yet. Install GAMMA first.";

    public const string GameRunningMessage = "Close the game first: restarting Steam would kill it.";

    public const string NoSteamCommand = "Can't find the steam command or steam.sh, so Steam can't be restarted.";

    /// <summary>Starts the problem reported when Steam's files can't be read.</summary>
    public const string ReadFailurePrefix = "Couldn't read";

    /// <summary>
    /// Everything Steam setup needs for <paramref name="p"/>, with the account saved for it.
    /// A missing ModOrganizer.exe is a problem; pass null to check only the machine.
    /// </summary>
    public Task<SteamPreflight> CheckAsync(CliProfile? p, CancellationToken ct) =>
        CheckAsync(p, p is null ? null : SavedChoice(p)?.SteamUserId, refreshProtontricks: false, ct);

    /// <summary>As <see cref="CheckAsync(CliProfile?, CancellationToken)"/>, for the Steam account <paramref name="userId"/>.</summary>
    public async Task<SteamPreflight> CheckAsync(
        CliProfile? p,
        string? userId,
        bool refreshProtontricks,
        CancellationToken ct
    )
    {
        var problems = new List<string>();
        var infos = new List<string>();

        var discovery = SteamDiscovery.None;
        List<CompatTool> tools = [];
        try
        {
            discovery = steamLocator.Discover();
            tools = compatToolCatalog.Scan(discovery.Root);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            problems.Add($"{ReadFailurePrefix} the Steam folder: {e.Message}");
        }
        var steam = discovery.Installation(userId);
        var canStart = discovery.Root is not null && SteamProcessService.FindSteamCommand(discovery.Root) is not null;
        if (discovery.Root is null)
        {
            problems.Add(
                discovery.FlatpakRoot is not null ? "Steam is installed as a Flatpak. Automatic setup needs the regular Steam package; use the manual steps below."
                : discovery.SnapRoot is not null ? "Steam is installed as a Snap. Automatic setup needs the regular Steam package; use the manual steps below."
                : "Steam isn't installed. Install it from your distribution's software center and sign in once."
            );
        }
        else if (steam is null)
        {
            problems.Add("Nobody has signed in to Steam on this computer yet. Sign in once, then check again.");
        }
        else
        {
            infos.Add($"Steam: {steam.Root} (account {steam.UserId})");
            if (!canStart)
            {
                problems.Add(NoSteamCommand);
            }
        }

        var pt = await protontricks.DetectAsync(refreshProtontricks, ct);
        if (pt is null)
        {
            problems.Add("protontricks isn't installed.");
        }
        else if (!pt.Ready)
        {
            problems.Add($"protontricks needs {string.Join(" and ", pt.MissingTools)}.");
        }
        else
        {
            infos.Add($"protontricks: {pt.Version ?? "installed"} ({pt.Source})");
        }

        if (compatToolCatalog.PickBest(tools) is { } best)
        {
            infos.Add($"Proton: {best.DisplayName}");
        }
        else if (discovery.Root is not null)
        {
            problems.Add("No Proton found. Install Proton from your Steam library or download GE-Proton.");
        }

        string? mo2Exe = null;
        var mo2Installed = false;
        if (p is null)
        {
            problems.Add(Strings.NoActiveProfile);
        }
        else
        {
            mo2Exe = Path.GetFullPath(new GammaLayout(p.Gamma).Mo2Exe);
            mo2Installed = File.Exists(mo2Exe);
            if (mo2Installed)
            {
                infos.Add($"Mod Organizer: {mo2Exe}");
            }
            else
            {
                problems.Add(Mo2Missing);
            }
        }

        var startedBySteam = SteamSession.StartedBySteam();
        if (startedBySteam)
        {
            problems.Add(SteamSession.StartedBySteamMessage);
        }
        var gameRunning = gameProcess.IsAnyRunning;
        if (gameRunning)
        {
            problems.Add(GameRunningMessage);
        }

        ShortcutEntry? shortcut = null;
        string? mappedTool = null;
        var prefixExists = false;
        if (steam is not null && mo2Exe is not null)
        {
            try
            {
                shortcut = shortcutsVdf.FindForGamma(steam, Path.GetDirectoryName(mo2Exe)!, SavedChoice(p!)?.AppName);
                if (shortcut is not null)
                {
                    mappedTool = configVdf.GetCompatTool(steam, shortcut.UnsignedAppId);
                    prefixExists = prefixService.PrefixExists(steam, shortcut.UnsignedAppId);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                problems.Add($"{ReadFailurePrefix} Steam's shortcuts: {e.Message}");
            }
        }

        return new SteamPreflight(steam, tools, pt?.Version, mo2Exe, problems, infos)
        {
            Discovery = discovery,
            Protontricks = pt,
            Distro = DistroInfo.Read(),
            CanStartSteam = canStart,
            StartedBySteam = startedBySteam,
            GameRunning = gameRunning,
            Shortcut = shortcut,
            MappedTool = mappedTool,
            PrefixExists = prefixExists,
            Mo2Installed = mo2Installed,
        };
    }

    /// <summary>
    /// The Proton to set up with: the one saved for this install if it's still there, else
    /// the one Steam already uses for the shortcut, else the best one found.
    /// </summary>
    public CompatTool? ChooseTool(SteamPreflight pf, string? savedTool) =>
        pf.Tools.FirstOrDefault(t => t.InternalName == savedTool)
        ?? pf.Tools.FirstOrDefault(t => t.InternalName == pf.MappedTool)
        ?? compatToolCatalog.PickBest([.. pf.Tools]);

    /// <summary>The setup run for <paramref name="p"/> with <paramref name="tool"/> under <paramref name="appName"/>.</summary>
    public SteamSetupContext ToContext(
        SteamPreflight pf,
        CompatTool tool,
        string appName,
        CliProfile p,
        SteamProfileChoice? choice = null,
        bool extraComponents = true,
        LaunchHost? host = null
    )
    {
        choice ??= SavedChoice(p) ?? new SteamProfileChoice();
        return new SteamSetupContext(
            pf.Steam ?? throw new ArgumentException("Steam wasn't found.", nameof(pf)),
            tool,
            appName,
            pf.Mo2Exe ?? Path.GetFullPath(new GammaLayout(p.Gamma).Mo2Exe),
            SteamIntegrationService.BuildLaunchOptions(LaunchPaths(p), HostCommands.Home(), choice, host)
        )
        {
            Components = ProtontricksService.Components(extraComponents),
            AccessPaths = LaunchPaths(p),
            Choice = choice,
        };
    }

    /// <summary>
    /// The setup run that ends a one-click install. Called before the install, so a missing
    /// ModOrganizer.exe isn't a problem here; the caller checks it once the install finishes.
    /// </summary>
    public async Task<(SteamSetupContext? Ctx, string Problem)> BuildContextForProfileAsync(
        CliProfile p,
        CancellationToken ct
    )
    {
        var choice = SavedChoice(p);
        var pf = await CheckAsync(p, choice?.SteamUserId, refreshProtontricks: false, ct);
        var blocking = pf.Problems.Where(problem => problem != Mo2Missing).ToList();
        var tool = ChooseTool(pf, choice?.CompatToolInternalName);
        if (blocking.Count > 0 || pf.Steam is null || tool is null)
        {
            return (null, blocking.FirstOrDefault() ?? "Steam setup can't run on this computer.");
        }
        var appName = string.IsNullOrWhiteSpace(choice?.AppName) ? SteamIntegrationService.DefaultAppName : choice.AppName;
        return (ToContext(pf, tool, appName, p, choice), "");
    }

    /// <summary>The folders GAMMA runs from: Anomaly and GAMMA itself.</summary>
    public static IReadOnlyList<string> LaunchPaths(CliProfile p) => [Path.GetFullPath(p.Anomaly), Path.GetFullPath(p.Gamma)];

    /// <summary>The Steam choices saved for <paramref name="p"/>'s GAMMA folder.</summary>
    public SteamProfileChoice? SavedChoice(CliProfile p) =>
        guiSettings.Current.Steam.GetValueOrDefault(SteamIntegrationService.GammaKey(p.Gamma));
}
