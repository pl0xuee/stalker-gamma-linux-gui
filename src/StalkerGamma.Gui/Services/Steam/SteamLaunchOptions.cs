using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using StalkerGamma.Gui.Models;

namespace StalkerGamma.Gui.Services.Steam;

/// <summary>What the launch options can use on this machine.</summary>
public sealed record LaunchHost(bool HasAvx, bool HasGameMode, bool HasMangoHud)
{
    public static LaunchHost Detect() =>
        new(CpuHasAvx(), HostCommands.Find("gamemoderun") is not null, HostCommands.Find("mangohud") is not null);

    private static bool CpuHasAvx()
    {
        try
        {
            return File.ReadLines("/proc/cpuinfo")
                .FirstOrDefault(l => l.StartsWith("flags", StringComparison.Ordinal))
                ?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                .Contains("avx") ?? true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Every CPU from the last decade has AVX; assume it rather than slow everyone down.
            return true;
        }
    }
}

/// <param name="Text">The launch options for the shortcut.</param>
/// <param name="Mounts">Folders outside the home folder that Proton's container is told to show.</param>
/// <param name="SkippedPaths">Folders that can't be passed to the container because their path has a colon.</param>
public sealed record LaunchLine(string Text, IReadOnlyList<string> Mounts, IReadOnlyList<string> SkippedPaths);

/// <summary>Builds the Steam launch options for a GAMMA shortcut.</summary>
public static class SteamLaunchOptions
{
    /// <summary>
    /// Steam's Proton runs games in a container that only shows the home folder and Steam
    /// libraries, so GAMMA folders elsewhere (another drive) are listed in STEAM_COMPAT_MOUNTS,
    /// with symlinks resolved: a link in home to another drive needs its target shown too.
    /// GameMode and MangoHud wrap the command only when installed; "Go straight into the game"
    /// adds the moshortcut argument that makes Mod Organizer start Anomaly without its window.
    /// Extra options go after %command% unless they contain it.
    /// </summary>
    public static LaunchLine Build(IEnumerable<string> paths, string home, SteamProfileChoice choice, LaunchHost host)
    {
        var (mounts, skipped) = Mounts(paths, home);

        var env = new List<string>();
        if (mounts.Count > 0)
        {
            env.Add($"STEAM_COMPAT_MOUNTS={HostCommands.ShellQuote(string.Join(':', mounts))}");
        }
        if (choice.ProtonLog)
        {
            env.Add("PROTON_LOG=1");
        }

        var command = new List<string>();
        if (choice.GameMode && host.HasGameMode)
        {
            command.Add("gamemoderun");
        }
        if (choice.MangoHud && host.HasMangoHud)
        {
            command.Add("mangohud");
        }
        command.Add("%command%");
        if (choice.LaunchMode == SteamLaunchMode.StraightIn)
        {
            command.Add($"\"moshortcut://:{RendererTitle(choice.DxVariant, host.HasAvx)}\"");
        }

        var extra = choice.ExtraLaunchOptions?.Trim() ?? "";
        string text;
        if (extra.Contains("%command%", StringComparison.Ordinal))
        {
            text = Join([.. env, extra.Replace("%command%", string.Join(' ', command), StringComparison.Ordinal)]);
        }
        else
        {
            text = Join([.. env, .. command, extra]);
        }
        return new LaunchLine(text, mounts, skipped);
    }

    /// <summary>Mod Organizer's executable title for the renderer: Auto picks DX11, with AVX when the CPU has it.</summary>
    public static string RendererTitle(DxVariant variant, bool hasAvx) =>
        variant switch
        {
            DxVariant.Dx11Avx => "Anomaly (DX11-AVX)",
            DxVariant.Dx11 => "Anomaly (DX11)",
            DxVariant.Dx10Avx => "Anomaly (DX10-AVX)",
            DxVariant.Dx10 => "Anomaly (DX10)",
            _ => hasAvx ? "Anomaly (DX11-AVX)" : "Anomaly (DX11)",
        };

    internal static (List<string> Mounts, List<string> Skipped) Mounts(IEnumerable<string> paths, string home)
    {
        var homes = new[] { Normalize(home), RealPath(Normalize(home)) }.Distinct().ToList();
        var mounts = new List<string>();
        var skipped = new List<string>();
        foreach (var path in paths.Where(p => !string.IsNullOrWhiteSpace(p)).Select(Normalize))
        {
            foreach (var candidate in new[] { path, RealPath(path) }.Distinct())
            {
                if (homes.Any(h => IsInside(candidate, h)) || mounts.Contains(candidate))
                {
                    continue;
                }
                if (candidate.Contains(':'))
                {
                    if (!skipped.Contains(candidate))
                    {
                        skipped.Add(candidate);
                    }
                    continue;
                }
                mounts.Add(candidate);
            }
        }
        return (mounts, skipped);
    }

    /// <summary>
    /// <paramref name="path"/> with every symlink in it resolved, one component at a time, so a
    /// link anywhere along the way counts. Parts that don't exist yet are kept as written.
    /// </summary>
    internal static string RealPath(string path)
    {
        var result = "/";
        var parts = new Queue<string>(path.Split('/', StringSplitOptions.RemoveEmptyEntries));
        var hops = 0;
        while (parts.TryDequeue(out var part))
        {
            var next = Path.Join(result, part);
            FileSystemInfo? info = Directory.Exists(next) ? new DirectoryInfo(next) : File.Exists(next) ? new FileInfo(next) : null;
            string? target;
            try
            {
                target = info?.LinkTarget;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                target = null;
            }
            if (target is null || ++hops > 40)
            {
                result = next;
                continue;
            }
            // Resolve the link's target, then carry on with what was left after it.
            var resolved = Path.GetFullPath(target, result);
            var rest = parts.ToList();
            parts = new Queue<string>(resolved.Split('/', StringSplitOptions.RemoveEmptyEntries).Concat(rest));
            result = "/";
        }
        return result;
    }

    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    private static bool IsInside(string path, string folder) =>
        path == folder || path.StartsWith(folder.TrimEnd('/') + "/", StringComparison.Ordinal);

    private static string Join(IEnumerable<string> parts) => string.Join(' ', parts.Where(p => p.Length > 0));
}
