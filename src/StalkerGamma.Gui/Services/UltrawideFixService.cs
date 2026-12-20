using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using StalkerGamma.Gui.Services.Mods;
using StalkerGamma.Gui.Utilities;

namespace StalkerGamma.Gui.Services;

/// <param name="Ok">False when nothing could be set up; <paramref name="Message"/> says why.</param>
/// <param name="Warning">Set when it worked but something still needs the player's attention.</param>
public sealed record UltrawideFixResult(bool Ok, string Message, string? Warning = null);

/// <summary>
/// Un-stretches the in-game UI on ultrawide monitors.
///
/// GAMMA already downloads everything needed; it just ships it switched off in modlist.txt:
///   449- Dynamic Aspect Ratio Tweaks (DART, bellyillish): HUD, 3D PDA, minimap, map markers
///   258- 2D Scopes 21-9 Resolution Patch (Kuez): scope reticles, one per aspect ratio
///   259- 2D Scopes 16-10 Resolution Patch (Kuez)
///   260- 2D Scopes 32-9 Resolution Patch (Kuez)
/// So the fix is a modlist edit, not a download: enable DART plus the scope patch that matches
/// the monitor, and make sure the other scope patches are off (they are mutually exclusive).
/// Everything is reversible from the Mods page.
/// </summary>
public class UltrawideFixService(LogService log, ModListWriter writer)
{
    /// <summary>Aspect ratios GAMMA ships a 2D-scope patch for, widest first.</summary>
    public static readonly IReadOnlyList<string> AspectRatios = ["21:9", "32:9", "16:10"];

    /// <exception cref="Mo2RunningException">Mod Organizer is open.</exception>
    public async Task<UltrawideFixResult> ApplyAsync(string gamma, string mo2Profile, string aspectRatio)
    {
        var modListPath = new GammaLayout(gamma).ModListPath(mo2Profile);
        if (!File.Exists(modListPath))
        {
            return new UltrawideFixResult(false, "This profile has no mod list yet. Install GAMMA first.");
        }

        Plan? plan = null;
        await writer.EditAsync(
            modListPath,
            mods =>
            {
                plan = Apply(mods, aspectRatio);
                return plan.Changed;
            }
        );
        if (plan is null || plan.Dart is null)
        {
            return new UltrawideFixResult(
                false,
                "This mod list has no Dynamic Aspect Ratio Tweaks. Update GAMMA, then try again."
            );
        }

        foreach (var name in plan.Enabled)
        {
            log.Append($"Ultrawide fix: turned on '{name}'");
        }
        foreach (var name in plan.TurnedOff)
        {
            log.Append($"Ultrawide fix: turned off '{name}' (conflicts with {aspectRatio})");
        }

        var missing = plan
            .Enabled.Concat(plan.AlreadyOn)
            .Where(name => ModFolders.ResolveModDir(gamma, name) is not { } dir || !Directory.Exists(dir))
            .ToList();
        foreach (var name in missing)
        {
            log.Append($"Ultrawide fix: '{name}' has no folder in the mods folder yet");
        }

        var message = plan.Changed
            ? $"Set up for {aspectRatio}: turned on {Mods(plan.Enabled.Count)}"
                + plan.TurnedOff.Count switch
                {
                    0 => "",
                    1 => " and turned off the scope patch for another screen shape",
                    var n => $" and turned off {n} scope patches for other screen shapes",
                }
                + ". Start the game and fine-tune it in the Mod Configuration Menu under DART."
            : $"Already set up for {aspectRatio}. Restart the game if it's running.";

        var warnings = new List<string>();
        if (!plan.HasScopePatch)
        {
            warnings.Add($"This mod list has no 2D-scope patch for {aspectRatio}, so only the HUD is fixed.");
        }
        if (missing.Count > 0)
        {
            warnings.Add(
                $"{Mods(missing.Count)} {(missing.Count == 1 ? "isn't" : "aren't")} downloaded yet. Run an update from the Updates page to get {(missing.Count == 1 ? "it" : "them")}."
            );
        }
        return new UltrawideFixResult(true, message, warnings.Count > 0 ? string.Join(" ", warnings) : null);
    }

    internal sealed record Plan(
        ModListRecord? Dart,
        List<string> Enabled,
        List<string> AlreadyOn,
        List<string> TurnedOff,
        bool HasScopePatch
    )
    {
        public bool Changed => Enabled.Count > 0 || TurnedOff.Count > 0;
    }

    /// <summary>Switches the records over in place and reports what changed.</summary>
    internal static Plan Apply(List<ModListRecord> mods, string aspectRatio)
    {
        var dart = mods.FirstOrDefault(m => m.Status != ModStatus.Passthrough && Matches(m.Name, DartMarker));
        var plan = new Plan(dart, [], [], [], false);
        if (dart is null)
        {
            return plan;
        }

        var wantedScopeToken = ScopeToken(aspectRatio);
        var hasScopePatch = false;
        Enable(dart);
        foreach (var patch in mods.Where(m => m.Status != ModStatus.Passthrough && IsScopeAspectPatch(m.Name)))
        {
            if (Matches(patch.Name, wantedScopeToken))
            {
                hasScopePatch = true;
                Enable(patch);
            }
            else if (patch.Status == ModStatus.Enabled)
            {
                // Only one 2D-scope resolution patch may be active at a time.
                patch.Status = ModStatus.Disabled;
                plan.TurnedOff.Add(patch.Name);
            }
        }
        return plan with { HasScopePatch = hasScopePatch };

        void Enable(ModListRecord mod)
        {
            if (mod.Status == ModStatus.Enabled)
            {
                plan.AlreadyOn.Add(mod.Name);
                return;
            }
            mod.Status = ModStatus.Enabled;
            plan.Enabled.Add(mod.Name);
        }
    }

    private static string Mods(int count) => count == 1 ? "1 mod" : $"{count} mods";

    /// <summary>GAMMA renumbers entries between releases, so match on the descriptive text.</summary>
    private const string DartMarker = "Dynamic Aspect Ratio Tweaks";

    /// <summary>
    /// Only the per-aspect-ratio reticle patches ("2D Scopes 21-9 Resolution Patch - Kuez"),
    /// never the scope mods themselves: "100- BAS Scopes Extravaganza 2d scopes" is enabled by
    /// default and switching it off would leave the player with no 2D scopes at all.
    /// </summary>
    private static bool IsScopeAspectPatch(string name) =>
        Matches(name, "Resolution Patch") && ScopeTokens.Any(t => Matches(name, t));

    private static readonly string[] ScopeTokens = ["21-9", "32-9", "16-10"];

    private static string ScopeToken(string aspectRatio) =>
        aspectRatio switch
        {
            "32:9" => "32-9",
            "16:10" => "16-10",
            _ => "21-9",
        };

    private static bool Matches(string name, string marker) =>
        name.Contains(marker, StringComparison.OrdinalIgnoreCase);
}
