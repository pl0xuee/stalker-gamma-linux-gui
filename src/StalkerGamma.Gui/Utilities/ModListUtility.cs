using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace StalkerGamma.Gui.Utilities;

/// <summary>
/// Vendored from stalker-gamma-cli/Utilities/ModListUtility.cs (MO2 modlist.txt parser). Write
/// through <see cref="Services.Mods.ModListWriter"/>, which keeps writes from overlapping and
/// refuses them while Mod Organizer is open.
/// </summary>
public static class ModListUtility
{
    public static async Task<List<ModListRecord>> GetModListAsync(string pathToModList)
    {
        if (!File.Exists(pathToModList))
        {
            throw new FileNotFoundException($"File {pathToModList} doesn't exist");
        }

        return (await File.ReadAllLinesAsync(pathToModList))
            .Select(x => x switch
            {
                ['+', .. var name] => new ModListRecord { Status = ModStatus.Enabled, Name = name },
                ['-', .. var name] => new ModListRecord { Status = ModStatus.Disabled, Name = name },
                // Everything else round-trips verbatim and keeps its position: MO2 markers other
                // than +/- (e.g. '*' unmanaged), the generated "# This file was..." header and
                // blank lines. Dropping them here would silently rewrite the user's file on every
                // checkbox toggle, since this list is what gets written back.
                _ => new ModListRecord { Status = ModStatus.Passthrough, Name = x, Raw = x },
            })
            .ToList();
    }

    /// <summary>
    /// Writes the records one per line, keeping the line endings the file already has (Mod
    /// Organizer writes CRLF; the GAMMA download uses LF).
    /// </summary>
    public static async Task SaveModListAsync(string pathToModList, IEnumerable<ModListRecord> mods)
    {
        var newline = UsesCrLf(pathToModList) ? "\r\n" : "\n";
        var lines = mods.Select(x => x.Status switch
        {
            ModStatus.Passthrough => x.Raw ?? x.Name,
            ModStatus.Enabled => $"+{x.Name}",
            _ => $"-{x.Name}",
        });
        await Services.AtomicFile.WriteAllTextAsync(
            pathToModList,
            string.Join(newline, lines) + newline
        );
    }

    private static bool UsesCrLf(string path)
    {
        if (!File.Exists(path))
        {
            return false;
        }
        using var reader = new StreamReader(path);
        var buffer = new char[4096];
        var read = reader.ReadBlock(buffer, 0, buffer.Length);
        var newline = System.Array.IndexOf(buffer, '\n', 0, read);
        return newline > 0 && buffer[newline - 1] == '\r';
    }
}

public enum ModStatus
{
    Enabled,
    Disabled,
    Passthrough,
}

public class ModListRecord
{
    public required ModStatus Status { get; set; }
    public required string Name { get; set; }
    public string? Raw { get; set; }
}
