using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using StalkerGamma.Gui.Utilities;

namespace StalkerGamma.Gui.Services.Mods;

/// <summary>Where a modlist entry's files live in &lt;gamma&gt;/mods, shared by every MO2 profile.</summary>
public static class ModFolders
{
    public const string SeparatorSuffix = "_separator";

    public static bool IsSeparator(string name) =>
        name.EndsWith(SeparatorSuffix, StringComparison.Ordinal);

    /// <summary>
    /// The folder holding <paramref name="name"/>'s files, or null when the name can't safely
    /// name one: empty, a separator (it has no folder), or anything that would point outside
    /// &lt;gamma&gt;/mods or at the mods folder itself. Hand-edited lists can hold all of these,
    /// and deleting the result is recursive.
    /// </summary>
    public static string? ResolveModDir(string gamma, string name)
    {
        if (
            string.IsNullOrWhiteSpace(name)
            || IsSeparator(name)
            || name.Contains('/')
            || name.Contains('\\')
            || name.Contains("..", StringComparison.Ordinal)
        )
        {
            return null;
        }
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(new GammaLayout(gamma).ModsDir));
        var dir = Path.GetFullPath(Path.Join(root, name));
        return dir.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal) ? dir : null;
    }

    /// <summary>
    /// The MO2 profiles other than <paramref name="except"/> whose modlist.txt lists
    /// <paramref name="name"/>, enabled or not. Profiles without a readable list are skipped.
    /// </summary>
    public static IReadOnlyList<string> ProfilesListing(
        string gamma,
        IEnumerable<string> profiles,
        string name,
        string? except
    )
    {
        var layout = new GammaLayout(gamma);
        var listing = new List<string>();
        foreach (var profile in profiles.Where(p => !string.Equals(p, except, StringComparison.Ordinal)))
        {
            try
            {
                var path = layout.ModListPath(profile);
                if (File.Exists(path) && File.ReadLines(path).Any(line => Lists(line, name)))
                {
                    listing.Add(profile);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // A profile we can't read can't be told apart from one without the mod.
            }
        }
        return listing;
    }

    /// <summary><paramref name="path"/> with the home folder written as ~, for messages.</summary>
    public static string DisplayPath(string path)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (home.Length > 1 && (path == home || path.StartsWith(home + "/", StringComparison.Ordinal)))
        {
            return "~" + path[home.Length..];
        }
        return path;
    }

    private static bool Lists(string line, string name) =>
        line.Length == name.Length + 1
        && line[0] is '+' or '-'
        && line.AsSpan(1).SequenceEqual(name);
}
