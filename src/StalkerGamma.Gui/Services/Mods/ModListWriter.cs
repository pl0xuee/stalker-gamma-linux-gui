using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using StalkerGamma.Gui.Utilities;

namespace StalkerGamma.Gui.Services.Mods;

/// <summary>
/// The one way the app writes an MO2 modlist.txt. Writes to the same file never overlap, and
/// every write is refused while Mod Organizer is open (see <see cref="Mo2Guard"/>).
/// </summary>
public sealed class ModListWriter(Mo2Guard guard)
{
    /// <summary>Replaces the file with <paramref name="records"/>.</summary>
    /// <exception cref="Mo2RunningException">Mod Organizer is open.</exception>
    public Task SaveAsync(string path, IReadOnlyList<ModListRecord> records) =>
        EditAsync(path, static _ => true, records);

    /// <summary>
    /// Reads the file, lets <paramref name="edit"/> change the records, and writes them back when
    /// it returns true, all while holding the file's lock so no other write lands in between.
    /// </summary>
    /// <returns>Whether the file was written.</returns>
    /// <exception cref="Mo2RunningException">Mod Organizer is open.</exception>
    /// <exception cref="FileNotFoundException">There is no modlist.txt at <paramref name="path"/>.</exception>
    public Task<bool> EditAsync(string path, Func<List<ModListRecord>, bool> edit) =>
        EditAsync(path, edit, null);

    private async Task<bool> EditAsync(
        string path,
        Func<List<ModListRecord>, bool> edit,
        IReadOnlyList<ModListRecord>? replacement
    )
    {
        guard.ThrowIfRunning();
        var gate = _gates.GetOrAdd(Path.GetFullPath(path), _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync();
        try
        {
            // Mod Organizer may have opened while this write waited for the one before it.
            guard.ThrowIfRunning();
            var records = replacement is null
                ? await ModListUtility.GetModListAsync(path)
                : [.. replacement];
            if (!edit(records))
            {
                return false;
            }
            await ModListUtility.SaveModListAsync(path, records);
            return true;
        }
        finally
        {
            gate.Release();
        }
    }

    private readonly ConcurrentDictionary<string, SemaphoreSlim> _gates = new(StringComparer.Ordinal);
}
