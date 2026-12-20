using System;
using System.IO;
using System.Text.RegularExpressions;

namespace StalkerGamma.Gui.Services.Steam;

/// <summary>
/// Sets the compatibility tool for an app by editing config/config.vdf as raw text
/// (Jackify NativeSteamService.set_proton_version port — text editing preserves Steam's
/// formatting). Key path: InstallConfigStore→Software→Valve→Steam→CompatToolMapping.
/// </summary>
public class ConfigVdfService
{
    public void SetCompatTool(SteamInstallation steam, long unsignedAppId, string toolName)
    {
        var path = steam.ConfigVdfPath;
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"Steam config.vdf not found at {path}");
        }
        var text = File.ReadAllText(path);
        SteamFileBackup.Rotate(path, "config");

        var entry =
            $"\t\t\t\t\t\"{unsignedAppId}\"\n"
            + "\t\t\t\t\t{\n"
            + $"\t\t\t\t\t\t\"name\"\t\t\"{toolName}\"\n"
            + "\t\t\t\t\t\t\"config\"\t\t\"\"\n"
            + "\t\t\t\t\t\t\"priority\"\t\t\"250\"\n"
            + "\t\t\t\t\t}\n";

        if (FindMappingBlock(text) is (int open, int close))
        {
            // Drop any existing block for this appid first (idempotent re-runs / tool changes).
            // Only inside CompatToolMapping: the same number can key unrelated blocks elsewhere.
            var inner = EntryRx(unsignedAppId).Replace(text[(open + 1)..close], "");
            // The entry brings its own line break; without trimming, every run would leave
            // one more blank line between the brace and the first entry.
            text = text[..(open + 1)] + "\n" + entry + inner.TrimStart('\r', '\n') + text[close..];
        }
        else
        {
            // No CompatToolMapping yet — create it inside the "Steam" block.
            var steamIdx = text.IndexOf("\"Steam\"", StringComparison.OrdinalIgnoreCase);
            if (steamIdx < 0)
            {
                throw new InvalidDataException("No \"Steam\" block found in config.vdf");
            }
            var braceIdx = text.IndexOf('{', steamIdx);
            if (braceIdx < 0)
            {
                throw new InvalidDataException("Malformed \"Steam\" block in config.vdf");
            }
            var block =
                "\n\t\t\t\t\"CompatToolMapping\"\n\t\t\t\t{\n" + entry + "\t\t\t\t}\n";
            text = text.Insert(braceIdx + 1, block);
        }

        AtomicFile.WriteAllText(path, text);
    }

    /// <summary>
    /// Removes the compatibility tool setting for an appid. Returns false (and leaves the file
    /// untouched) when there was none.
    /// </summary>
    public bool RemoveCompatTool(SteamInstallation steam, long unsignedAppId)
    {
        var path = steam.ConfigVdfPath;
        if (!File.Exists(path))
        {
            return false;
        }
        var text = File.ReadAllText(path);
        if (FindMappingBlock(text) is not (int open, int close))
        {
            return false;
        }
        var inner = text[(open + 1)..close];
        var without = EntryRx(unsignedAppId).Replace(inner, "");
        if (without == inner)
        {
            return false;
        }
        SteamFileBackup.Rotate(path, "config");
        AtomicFile.WriteAllText(path, text[..(open + 1)] + without + text[close..]);
        return true;
    }

    /// <summary>Reads back the tool name mapped for an appid, for post-restart verification.</summary>
    public string? GetCompatTool(SteamInstallation steam, long unsignedAppId)
    {
        if (!File.Exists(steam.ConfigVdfPath))
        {
            return null;
        }
        var text = File.ReadAllText(steam.ConfigVdfPath);
        if (FindMappingBlock(text) is not (int open, int close))
        {
            return null;
        }
        var m = Regex.Match(
            text[(open + 1)..close],
            $"\"{unsignedAppId}\"\\s*\\{{[^{{}}]*\"name\"\\s+\"(?<name>[^\"]+)\"",
            RegexOptions.Singleline
        );
        return m.Success ? m.Groups["name"].Value : null;
    }

    /// <summary>
    /// Index of the opening and matching closing brace of the CompatToolMapping block, or null
    /// if there is none. VDF keys are case-insensitive; real config.vdf files vary in casing.
    /// </summary>
    private static (int Open, int Close)? FindMappingBlock(string text)
    {
        var mappingIdx = text.IndexOf("\"CompatToolMapping\"", StringComparison.OrdinalIgnoreCase);
        if (mappingIdx < 0)
        {
            return null;
        }
        var open = text.IndexOf('{', mappingIdx);
        if (open < 0)
        {
            throw new InvalidDataException("Malformed CompatToolMapping block in config.vdf");
        }
        var depth = 0;
        var inString = false;
        for (var i = open; i < text.Length; i++)
        {
            var c = text[i];
            if (inString)
            {
                if (c == '\\')
                {
                    i++;
                }
                else if (c == '"')
                {
                    inString = false;
                }
            }
            else if (c == '"')
            {
                inString = true;
            }
            else if (c == '{')
            {
                depth++;
            }
            else if (c == '}' && --depth == 0)
            {
                return (open, i);
            }
        }
        throw new InvalidDataException("Unterminated CompatToolMapping block in config.vdf");
    }

    /// <summary>One app's block inside CompatToolMapping, with its indentation and line break.</summary>
    private static Regex EntryRx(long unsignedAppId) =>
        new($"[ \\t]*\"{unsignedAppId}\"\\s*\\{{[^{{}}]*\\}}\\r?\\n?");
}
