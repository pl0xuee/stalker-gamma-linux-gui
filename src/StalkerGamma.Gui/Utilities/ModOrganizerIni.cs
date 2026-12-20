using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace StalkerGamma.Gui.Utilities;

/// <summary>
/// Reads and edits the two ModOrganizer.ini keys the app cares about, in the format the engine
/// writes them (<c>selected_profile=@ByteArray(G.A.M.M.A)</c> and
/// <c>gamePath=@ByteArray(Z:\\home\\me\\anomaly)</c>). Line-based so the rest of the file, and
/// its line endings, are left exactly as MO2 wrote them.
/// </summary>
public static class ModOrganizerIni
{
    public const string FileName = "ModOrganizer.ini";

    private const string GeneralSection = "[General]";
    private const string SelectedProfileKey = "selected_profile";
    private const string GamePathKey = "gamePath";

    /// <summary>The selected MO2 profile, or null when the key is missing or empty.</summary>
    public static string? GetSelectedProfile(string text) => GetValue(text, SelectedProfileKey);

    /// <summary>Sets the selected profile, adding the key (and [General]) when missing.</summary>
    public static string SetSelectedProfile(string text, string name) =>
        SetValue(text, SelectedProfileKey, name);

    /// <summary>The game folder as stored, e.g. <c>Z:\\home\\me\\anomaly</c>.</summary>
    public static string? GetGamePath(string text) => GetValue(text, GamePathKey);

    /// <param name="windowsPath">Already in the stored form; see <see cref="ToWineZPath"/>.</param>
    public static string SetGamePath(string text, string windowsPath) =>
        SetValue(text, GamePathKey, windowsPath);

    /// <summary>
    /// The form the engine stores a Linux folder in under Wine: drive Z:, no trailing slash, and
    /// every "/" written as two backslashes (/home/me/anomaly becomes Z:\\home\\me\\anomaly).
    /// </summary>
    public static string ToWineZPath(string linuxPath) =>
        ("Z:" + Path.GetFullPath(linuxPath)).TrimEnd('/').Replace("/", @"\\");

    private static string? GetValue(string text, string key)
    {
        foreach (var (line, _) in Lines(text))
        {
            if (TryParseKey(line, key, out var value))
            {
                var unwrapped = Unwrap(value);
                return unwrapped.Length == 0 ? null : unwrapped;
            }
        }
        return null;
    }

    private static string SetValue(string text, string key, string value)
    {
        var entry = $"{key}=@ByteArray({value})";
        var lines = Lines(text).ToList();
        var existing = lines.FindIndex(l => TryParseKey(l.Line, key, out _));
        if (existing >= 0)
        {
            lines[existing] = (entry, lines[existing].Ending);
            return Join(lines);
        }
        var newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var general = lines.FindIndex(l =>
            l.Line.Trim().Equals(GeneralSection, StringComparison.OrdinalIgnoreCase)
        );
        if (general < 0)
        {
            return $"{GeneralSection}{newline}{entry}{newline}{text}";
        }
        if (lines[general].Ending.Length == 0)
        {
            lines[general] = (lines[general].Line, newline);
        }
        lines.Insert(general + 1, (entry, newline));
        return Join(lines);
    }

    private static string Join(List<(string Line, string Ending)> lines)
    {
        var sb = new StringBuilder();
        foreach (var (line, ending) in lines)
        {
            sb.Append(line).Append(ending);
        }
        return sb.ToString();
    }

    private static bool TryParseKey(string line, string key, out string value)
    {
        var trimmed = line.TrimStart();
        if (
            trimmed.Length > key.Length
            && trimmed.StartsWith(key, StringComparison.Ordinal)
            && trimmed[key.Length] == '='
        )
        {
            value = trimmed[(key.Length + 1)..].Trim();
            return true;
        }
        value = "";
        return false;
    }

    private static string Unwrap(string value) =>
        value.StartsWith("@ByteArray(", StringComparison.Ordinal) && value.EndsWith(')')
            ? value["@ByteArray(".Length..^1]
            : value;

    /// <summary>Splits into lines, keeping each line's own ending ("\r\n", "\n" or none).</summary>
    private static IEnumerable<(string Line, string Ending)> Lines(string text)
    {
        var start = 0;
        while (start < text.Length)
        {
            var nl = text.IndexOf('\n', start);
            if (nl < 0)
            {
                yield return (text[start..], "");
                yield break;
            }
            var hasCr = nl > start && text[nl - 1] == '\r';
            var end = hasCr ? nl - 1 : nl;
            yield return (text[start..end], hasCr ? "\r\n" : "\n");
            start = nl + 1;
        }
    }
}
