using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using StalkerGamma.Gui.Models;

namespace StalkerGamma.Gui.Services.Steam;

public enum StepState
{
    Pending,
    Running,
    Ok,
    Failed,

    /// <summary>Not needed this time, e.g. the shortcut was already up to date.</summary>
    Skipped,

    /// <summary>Done, but something needs the player's attention; the detail says what.</summary>
    Warning,
}

public sealed record SteamSetupContext(
    SteamInstallation Steam,
    CompatTool Tool,
    string AppName,
    string Mo2Exe,
    string LaunchOptions
)
{
    public string StartDir => Path.GetDirectoryName(Mo2Exe)!;

    /// <summary>Key of this install in <see cref="GuiSettings.Steam"/>.</summary>
    public string GammaKey => SteamIntegrationService.GammaKey(StartDir);

    /// <summary>The protontricks verbs to install.</summary>
    public IReadOnlyList<string> Components { get; init; } = ProtontricksService.Components(extras: true);

    /// <summary>Folders Flatpak protontricks must be allowed to read besides Steam's (Anomaly, GAMMA).</summary>
    public IReadOnlyList<string> AccessPaths { get; init; } = [];

    /// <summary>The launch preferences the options were built from, saved with the result.</summary>
    public SteamProfileChoice? Choice { get; init; }
}

/// <param name="UnsignedAppId">The shortcut's appid, as compatdata and CompatToolMapping use it.</param>
/// <param name="Warnings">What finished but needs the player's attention.</param>
public sealed record SteamSetupResult(long UnsignedAppId, IReadOnlyList<string> Warnings);

/// <summary>
/// Steam setup as one reusable unit, shared by the Steam page and the one-click install:
/// close Steam, write the shortcut and its Proton choice, start Steam again, create the Proton
/// prefix and install the Windows components. Steam starts in the background while the prefix
/// is prepared. Step indices reported via <c>report(stepIndex, state, detail)</c> match
/// <see cref="StepNames"/>.
/// </summary>
public class SteamIntegrationService(
    ShortcutsVdfService shortcutsVdf,
    ConfigVdfService configVdf,
    SteamProcessService steamProcess,
    ProtonPrefixService prefixService,
    ProtontricksService protontricks,
    SteamGridArtService gridArt,
    GuiSettingsService guiSettings,
    LogService log
)
{
    /// <summary>Name of the Steam shortcut unless the player picks another.</summary>
    public const string DefaultAppName = "STALKER GAMMA";

    public const string AlreadyDone = "Already done";

    public static readonly string[] StepNames =
    [
        "Close Steam",
        "Add the shortcut and set Proton",
        "Start Steam again",
        "Create the Proton prefix",
        "Install Windows components",
    ];

    /// <summary>Steps of <see cref="RemoveAsync"/>.</summary>
    public static readonly string[] RemoveStepNames =
    [
        "Close Steam",
        "Remove the shortcut, Proton setting and artwork",
        "Delete the Proton prefix",
        "Start Steam again",
    ];

    /// <summary>Index in <see cref="StepNames"/> of the first step <see cref="RepairAsync"/> runs.</summary>
    public const int FirstRepairStep = 3;

    /// <summary>The key of a GAMMA folder in <see cref="GuiSettings.Steam"/>: its full path without a trailing slash.</summary>
    public static string GammaKey(string gammaPath) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(gammaPath));

    /// <summary>
    /// The shortcut when Steam already has it exactly as <paramref name="ctx"/> asks, Proton
    /// included; setup then doesn't need to restart Steam. Null otherwise.
    /// </summary>
    public ShortcutEntry? FindUpToDate(SteamSetupContext ctx)
    {
        try
        {
            var entry = shortcutsVdf.FindForGamma(ctx.Steam, ctx.StartDir, ctx.AppName);
            return entry is not null
                && entry.AppName == ctx.AppName
                && ShortcutsVdfService.NormalizeExe(entry.Exe) == ShortcutsVdfService.NormalizeExe(ctx.Mo2Exe)
                && ShortcutsVdfService.NormalizeExe(entry.StartDir) == ShortcutsVdfService.NormalizeExe(ctx.StartDir)
                && entry.LaunchOptions == ctx.LaunchOptions
                && configVdf.GetCompatTool(ctx.Steam, entry.UnsignedAppId) == ctx.Tool.InternalName
                ? entry
                : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }

    public async Task<SteamSetupResult> RunAsync(
        SteamSetupContext ctx,
        Action<int, StepState, string>? report = null,
        CancellationToken ct = default
    )
    {
        var warnings = new List<string>();
        long appId;
        if (FindUpToDate(ctx) is { } current)
        {
            appId = current.UnsignedAppId;
            for (var i = 0; i < FirstRepairStep; i++)
            {
                report?.Invoke(i, StepState.Skipped, AlreadyDone);
            }
            await PrepareAsync(ctx, appId, report, ct);
        }
        else
        {
            appId = await WriteWithSteamClosedAsync(ctx, report, ct);
            await StartSteamWhilePreparingAsync(ctx, appId, warnings, report, ct);
        }
        await SaveChoiceAsync(ctx);
        return new SteamSetupResult(appId, warnings);
    }

    /// <summary>
    /// Creates the prefix if it's missing and installs missing Windows components, leaving
    /// Steam running. Reports steps from <see cref="FirstRepairStep"/> on.
    /// </summary>
    public async Task RepairAsync(
        SteamSetupContext ctx,
        Action<int, StepState, string>? report = null,
        CancellationToken ct = default
    )
    {
        var entry =
            shortcutsVdf.FindForGamma(ctx.Steam, ctx.StartDir, ctx.AppName)
            ?? throw new InvalidOperationException("GAMMA isn't in Steam yet. Press Add to Steam first.");
        await PrepareAsync(ctx, entry.UnsignedAppId, report, ct);
    }

    /// <summary>
    /// Removes GAMMA's shortcut from Steam with its Proton setting and artwork, and optionally
    /// its Proton prefix. Steam is closed meanwhile and started again if it was running.
    /// Step indices match <see cref="RemoveStepNames"/>.
    /// </summary>
    public async Task RemoveAsync(
        SteamInstallation steam,
        string gammaPath,
        bool deletePrefix,
        Action<int, StepState, string>? report = null,
        CancellationToken ct = default
    )
    {
        var appName = guiSettings.Current.Steam.GetValueOrDefault(GammaKey(gammaPath))?.AppName;
        var found =
            shortcutsVdf.FindForGamma(steam, gammaPath, appName)
            ?? throw new InvalidOperationException("GAMMA isn't in Steam, so there's nothing to remove.");
        var mo2 = ShortcutsVdfService.NormalizeExe(Path.Join(gammaPath, "ModOrganizer.exe"));
        bool Ours(ShortcutEntry e) =>
            e.UnsignedAppId == found.UnsignedAppId || ShortcutsVdfService.NormalizeExe(e.Exe) == mo2;

        var wasRunning = steamProcess.AnyRunning();
        await Step(0, report, async () =>
        {
            await steamProcess.ShutdownAsync(steam.Root, ct);
            return wasRunning ? "" : "It wasn't running";
        });
        try
        {
            List<ShortcutEntry> removed = [];
            await Step(1, report, () =>
            {
                removed = shortcutsVdf.Remove(steam, Ours);
                var iconStillUsed = shortcutsVdf.Read(steam).Any(e => e.HasOwnTag);
                foreach (var entry in removed)
                {
                    configVdf.RemoveCompatTool(steam, entry.UnsignedAppId);
                    gridArt.Remove(steam, entry.UnsignedAppId, removeIcon: !iconStillUsed);
                }
                log.Append($"Removed '{found.AppName}' from Steam");
                return Task.FromResult(removed.Count > 1 ? $"Removed {removed.Count} shortcuts" : "");
            });
            if (deletePrefix)
            {
                await Step(2, report, async () =>
                {
                    await Task.Run(() => removed.ForEach(e => prefixService.Delete(steam, e.UnsignedAppId)), ct);
                    return "";
                });
            }
            else
            {
                report?.Invoke(2, StepState.Skipped, "Kept");
            }
        }
        catch when (wasRunning)
        {
            TryStart(steam);
            throw;
        }

        if (!wasRunning)
        {
            report?.Invoke(3, StepState.Skipped, "It wasn't running before");
            return;
        }
        report?.Invoke(3, StepState.Running, "");
        steamProcess.Start(steam.Root);
        var up = await steamProcess.WaitUntilUpAsync(SteamProcessService.StartTimeout, ct);
        report?.Invoke(3, up ? StepState.Ok : StepState.Warning, up ? "" : SteamDidNotComeBack);
    }

    /// <summary>Launch options for <paramref name="paths"/> with the player's <paramref name="choice"/>.</summary>
    internal static string BuildLaunchOptions(
        IEnumerable<string> paths,
        string home,
        SteamProfileChoice choice,
        LaunchHost? host = null
    ) => SteamLaunchOptions.Build(paths, home, choice, host ?? LaunchHost.Detect()).Text;

    private const string SteamDidNotComeBack = "Steam didn't come back. Start it yourself.";

    /// <summary>Steps 0 and 1. Steam is started again when writing fails, so the player isn't left without it.</summary>
    private async Task<long> WriteWithSteamClosedAsync(
        SteamSetupContext ctx,
        Action<int, StepState, string>? report,
        CancellationToken ct
    )
    {
        var wasRunning = steamProcess.AnyRunning();
        try
        {
            await Step(0, report, async () =>
            {
                await steamProcess.ShutdownAsync(ctx.Steam.Root, ct);
                return wasRunning ? "" : "It wasn't running";
            });
            long appId = 0;
            await Step(1, report, () =>
            {
                var shortcut = shortcutsVdf.Upsert(
                    ctx.Steam,
                    ctx.AppName,
                    ctx.Mo2Exe,
                    ctx.StartDir,
                    ctx.LaunchOptions,
                    gridArt.InstallIcon(ctx.Steam)
                );
                appId = shortcut.UnsignedAppId;
                configVdf.SetCompatTool(ctx.Steam, appId, ctx.Tool.InternalName);
                gridArt.InstallGridArt(ctx.Steam, appId);
                log.Append($"Shortcut '{ctx.AppName}' (app ID {appId}) runs with {ctx.Tool.InternalName}");
                return Task.FromResult($"'{ctx.AppName}' with {ctx.Tool.DisplayName}");
            });
            return appId;
        }
        catch when (wasRunning)
        {
            TryStart(ctx.Steam);
            throw;
        }
    }

    /// <summary>
    /// Step 2 alongside steps 3 and 4: Steam takes a minute to start and the prefix doesn't
    /// need it. Once up, checks that Steam kept the Proton choice; a Steam that doesn't come
    /// back is a warning, since everything it needs is written.
    /// </summary>
    private async Task StartSteamWhilePreparingAsync(
        SteamSetupContext ctx,
        long appId,
        List<string> warnings,
        Action<int, StepState, string>? report,
        CancellationToken ct
    )
    {
        report?.Invoke(2, StepState.Running, "Starting in the background");
        using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Task<bool> up;
        try
        {
            steamProcess.Start(ctx.Steam.Root);
            up = steamProcess.WaitUntilUpAsync(SteamProcessService.StartTimeout, waitCts.Token);
        }
        catch (InvalidOperationException e)
        {
            up = Task.FromResult(false);
            warnings.Add(e.Message);
        }

        try
        {
            await PrepareAsync(ctx, appId, report, ct);
        }
        catch
        {
            await waitCts.CancelAsync();
            await Observe(up);
            var started = steamProcess.AnyRunning();
            report?.Invoke(2, started ? StepState.Ok : StepState.Warning, started ? "" : SteamDidNotComeBack);
            throw;
        }

        if (!await up)
        {
            var message = warnings.LastOrDefault() ?? SteamDidNotComeBack;
            report?.Invoke(2, StepState.Warning, message);
            if (warnings.Count == 0)
            {
                warnings.Add(message);
            }
            return;
        }
        if (configVdf.GetCompatTool(ctx.Steam, appId) != ctx.Tool.InternalName)
        {
            var message =
                $"Steam didn't keep {ctx.Tool.DisplayName} for GAMMA. In Steam, open the shortcut's Properties, then Compatibility, and pick it there.";
            log.Append(message);
            report?.Invoke(2, StepState.Warning, message);
            warnings.Add(message);
            return;
        }
        report?.Invoke(2, StepState.Ok, "");
    }

    /// <summary>Steps 3 and 4.</summary>
    private async Task PrepareAsync(
        SteamSetupContext ctx,
        long appId,
        Action<int, StepState, string>? report,
        CancellationToken ct
    )
    {
        var hadPrefix = prefixService.PrefixExists(ctx.Steam, appId);
        await Step(3, report, async () =>
        {
            await prefixService.CreateAsync(ctx.Steam, ctx.Tool, appId, ct);
            return hadPrefix ? "Already there" : "";
        });
        await Step(4, report, async () =>
        {
            var pt =
                await protontricks.DetectAsync(ct: ct)
                ?? throw new MissingDependencyException("protontricks isn't installed. Install it, then press Repair prerequisites.");
            var missing = protontricks.MissingComponents(ctx.Steam, appId, ctx.Components);
            if (missing.Count == 0)
            {
                return AlreadyDone;
            }
            await protontricks.GrantAccessAsync(pt, [ctx.Steam.Root, .. ctx.AccessPaths], ct);
            await protontricks.InstallComponentsAsync(
                pt,
                ctx.Steam,
                ctx.Tool,
                appId,
                ctx.Components,
                detail => report?.Invoke(4, StepState.Running, detail),
                ct
            );
            return $"{ctx.Components.Count} of {ctx.Components.Count} installed";
        });
    }

    /// <summary>Remembers the name, Proton and account this install was set up with.</summary>
    private Task SaveChoiceAsync(SteamSetupContext ctx) =>
        Dispatcher.UIThread.InvokeAsync(async () =>
        {
            var steamChoices = guiSettings.Current.Steam;
            var choice = (ctx.Choice ?? steamChoices.GetValueOrDefault(ctx.GammaKey) ?? new SteamProfileChoice()) with
            {
                AppName = ctx.AppName,
                CompatToolInternalName = ctx.Tool.InternalName,
                SteamUserId = ctx.Steam.UserId,
            };
            steamChoices[ctx.GammaKey] = choice;
            try
            {
                await guiSettings.SaveAsync();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Setup itself worked; only the remembered choices are lost.
                log.Append($"Couldn't save the Steam choices: {e.Message}");
            }
        });

    private void TryStart(SteamInstallation steam)
    {
        try
        {
            steamProcess.Start(steam.Root);
        }
        catch (InvalidOperationException e)
        {
            log.Append(e.Message);
        }
    }

    private static async Task Observe(Task task)
    {
        try
        {
            await task;
        }
        catch (OperationCanceledException) { }
    }

    private static async Task Step(int index, Action<int, StepState, string>? report, Func<Task<string>> action)
    {
        report?.Invoke(index, StepState.Running, "");
        try
        {
            var detail = await action();
            report?.Invoke(index, StepState.Ok, detail);
        }
        catch (OperationCanceledException)
        {
            report?.Invoke(index, StepState.Failed, "Cancelled");
            throw;
        }
        catch (Exception e)
        {
            report?.Invoke(index, StepState.Failed, FirstLine(e.Message));
            throw;
        }
    }

    private static string FirstLine(string s) => s.Split('\n', 2)[0].Trim();
}
