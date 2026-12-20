using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using StalkerGamma.Gui.Models;
using StalkerGamma.Gui.Utilities;

namespace StalkerGamma.Gui.Services.Mods;

/// <summary>What the MO2 Profiles page shows about one profile folder.</summary>
/// <param name="Enabled">Mods switched on, or null when the profile has no readable modlist.txt.</param>
/// <param name="Total">Mods listed, separators and unmanaged lines left out.</param>
/// <param name="Modified">When modlist.txt (or the folder, without one) last changed, local time.</param>
public sealed record Mo2ProfileInfo(string Name, int? Enabled, int Total, DateTime Modified);

/// <summary>Reading, copying and guarding MO2 profile folders.</summary>
public static class Mo2ProfileFolders
{
    /// <summary>Characters Windows (and so Mod Organizer under Wine) can't put in a folder name.</summary>
    private static readonly char[] ForbiddenChars = ['/', '\\', ':', '*', '?', '"', '<', '>', '|'];

    public const string InUseReason =
        "Mod Organizer opens this profile. Use another one in Mod Organizer first.";

    public const string GammaTargetReason =
        "GAMMA updates install into this profile. Make another profile the update target first.";

    /// <summary>Profile folder names, hidden folders (such as an unfinished copy) left out.</summary>
    public static IReadOnlyList<string> Visible(IEnumerable<string> names) =>
        names.Where(n => !n.StartsWith('.')).ToList();

    public static Mo2ProfileInfo Describe(GammaLayout layout, string name)
    {
        var modList = layout.ModListPath(name);
        if (!File.Exists(modList))
        {
            return new Mo2ProfileInfo(name, null, 0, Directory.GetLastWriteTime(layout.ProfileDir(name)));
        }
        try
        {
            var mods = File.ReadAllLines(modList)
                .Where(l => l.Length > 0 && l[0] is '+' or '-' && !ModFolders.IsSeparator(l[1..]))
                .ToList();
            return new Mo2ProfileInfo(
                name,
                mods.Count(l => l[0] == '+'),
                mods.Count,
                File.GetLastWriteTime(modList)
            );
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new Mo2ProfileInfo(name, null, 0, Directory.GetLastWriteTime(layout.ProfileDir(name)));
        }
    }

    /// <summary>"591 of 745 on", or "No mod list".</summary>
    public static string ModsCaption(Mo2ProfileInfo info) =>
        info.Enabled is { } on ? $"{on} of {info.Total} on" : "No mod list";

    /// <summary>"Changed 19 Dec 2026".</summary>
    public static string ModifiedCaption(Mo2ProfileInfo info) =>
        "Changed " + info.Modified.ToString("d MMM yyyy", CultureInfo.InvariantCulture);

    /// <summary>
    /// Why a name can't be used for a new profile, or null when it can. An empty name returns
    /// null too: nothing to complain about yet, but nothing to create either.
    /// </summary>
    public static string? ValidateNewName(string name, IEnumerable<string> existing)
    {
        var trimmed = name.Trim();
        if (trimmed.Length == 0)
        {
            return null;
        }
        if (trimmed.IndexOfAny(ForbiddenChars) >= 0)
        {
            return "Leave out these characters: / \\ : * ? \" < > |";
        }
        if (trimmed.StartsWith('.') || trimmed.EndsWith('.'))
        {
            return "Names can't start or end with a dot.";
        }
        if (!CliProfile.IsValidMo2ProfileName(trimmed))
        {
            return "Leave out \"..\" and control characters.";
        }
        if (existing.Any(e => string.Equals(e, trimmed, StringComparison.OrdinalIgnoreCase)))
        {
            return "A profile with that name already exists.";
        }
        return null;
    }

    /// <summary>Why a profile can't be deleted, or null when it can.</summary>
    public static string? DeleteBlockedReason(bool inUse, bool gammaTarget) =>
        inUse ? InUseReason
        : gammaTarget ? GammaTargetReason
        : null;

    /// <summary>
    /// Copies the profile folder <paramref name="source"/> to <paramref name="target"/>. The copy
    /// goes into a hidden sibling folder first and is renamed into place only once complete, so a
    /// failure never leaves a half-copied profile for Mod Organizer to open.
    /// </summary>
    /// <exception cref="IOException">The target exists, or copying failed.</exception>
    public static async Task DuplicateAsync(string source, string target, CancellationToken ct = default)
    {
        if (Directory.Exists(target) || File.Exists(target))
        {
            throw new IOException($"{Path.GetFileName(target)} already exists.");
        }
        var parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(target))!;
        var temp = Path.Join(parent, $".{Path.GetFileName(target)}.copy-{Guid.NewGuid():N}");
        try
        {
            await Task.Run(() => CopyTree(source, temp, ct), ct);
            Directory.Move(temp, target);
        }
        catch
        {
            TryDelete(temp);
            throw;
        }
    }

    private static void CopyTree(string source, string target, CancellationToken ct)
    {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.EnumerateFiles(source))
        {
            ct.ThrowIfCancellationRequested();
            File.Copy(file, Path.Join(target, Path.GetFileName(file)));
        }
        foreach (var dir in Directory.EnumerateDirectories(source))
        {
            CopyTree(dir, Path.Join(target, Path.GetFileName(dir)), ct);
        }
    }

    private static void TryDelete(string dir)
    {
        try
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
