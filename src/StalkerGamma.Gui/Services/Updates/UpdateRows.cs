using System;
using System.Collections.Generic;
using System.Linq;
using Stalker.Gamma.Extensions;
using Stalker.Gamma.Models;

namespace StalkerGamma.Gui.Services.Updates;

/// <summary>How an item differs between the installed GAMMA and the latest one.</summary>
public enum UpdateChange
{
    Updated,
    New,
    Removed,
}

/// <summary>One line of the Updates table.</summary>
/// <param name="Installed">Archive name or short commit installed now; null for a new item.</param>
/// <param name="Available">Archive name or short commit an update brings; null for a removed item.</param>
/// <param name="Note">Why an item with the same archive name changed, or a repo's commit count.</param>
/// <param name="IsRepo">One of GAMMA's git repositories rather than a mod archive.</param>
public sealed record UpdateRow(
    UpdateChange Change,
    string Name,
    string? Installed,
    string? Available,
    string? Note,
    bool IsRepo
)
{
    public string StatusText =>
        Change switch
        {
            UpdateChange.Updated => "UPDATED",
            UpdateChange.New => "NEW",
            _ => "REMOVED",
        };

    public bool IsUpdated => Change == UpdateChange.Updated;

    public bool IsNew => Change == UpdateChange.New;

    public bool IsRemoved => Change == UpdateChange.Removed;

    public string InstalledText => Installed ?? "—";

    public string AvailableText => Available ?? "—";

    public bool HasNote => !string.IsNullOrEmpty(Note);
}

/// <summary>Counts of each kind of change, for the summary chips.</summary>
public sealed record UpdateCounts(int Updated, int New, int Removed)
{
    public static readonly UpdateCounts None = new(0, 0, 0);

    public int Total => Updated + New + Removed;
}

/// <summary>Turns the engine's list diff and the repo commits into table rows.</summary>
public static class UpdateRows
{
    /// <param name="commitCounts">Commits behind, by repo name, where GitHub told us.</param>
    public static IReadOnlyList<UpdateRow> Build(
        IEnumerable<ModPackMakerRecordDiff> addonDiffs,
        IEnumerable<RepoRevision> repos,
        IReadOnlyDictionary<string, int> commitCounts
    )
    {
        var rows = repos
            .Where(r => r.HasUpdate)
            .Select(r => new UpdateRow(
                UpdateChange.Updated,
                r.Name,
                ShortSha(r.InstalledSha!),
                ShortSha(r.RemoteSha!),
                commitCounts.TryGetValue(r.Name, out var count) ? Commits(count) : null,
                IsRepo: true
            ))
            .Concat(addonDiffs.Select(FromDiff));
        return
        [
            .. rows.OrderBy(r => r.Change)
                .ThenByDescending(r => r.IsRepo)
                .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase),
        ];
    }

    public static UpdateCounts Count(IEnumerable<UpdateRow> rows)
    {
        int updated = 0,
            added = 0,
            removed = 0;
        foreach (var row in rows)
        {
            switch (row.Change)
            {
                case UpdateChange.Updated:
                    updated++;
                    break;
                case UpdateChange.New:
                    added++;
                    break;
                default:
                    removed++;
                    break;
            }
        }
        return new UpdateCounts(updated, added, removed);
    }

    public static string Commits(int count) => count == 1 ? "1 commit" : $"{count} commits";

    public static string ShortSha(string sha) => sha.Length > 7 ? sha[..7] : sha;

    internal static UpdateRow FromDiff(ModPackMakerRecordDiff diff)
    {
        var record = diff.NewListRecord ?? diff.OldListRecord;
        var name = NonBlank(record?.AddonName) ?? NonBlank(record?.DlLink) ?? "Unnamed mod";
        var installed = NonBlank(diff.OldListRecord?.ZipName);
        var available = NonBlank(diff.NewListRecord?.ZipName);
        return diff.DiffType switch
        {
            DiffType.Added => new UpdateRow(UpdateChange.New, name, null, available, null, false),
            DiffType.Removed => new UpdateRow(UpdateChange.Removed, name, installed, null, null, false),
            _ => new UpdateRow(
                UpdateChange.Updated,
                name,
                installed,
                available,
                string.Equals(installed, available, StringComparison.OrdinalIgnoreCase)
                    ? DescribeSameName(diff.OldListRecord!, diff.NewListRecord!)
                    : null,
                false
            ),
        };
    }

    /// <summary>
    /// An updated mod whose archive kept its name changed in another way; say which, so the row
    /// doesn't read as "x.7z to x.7z" with no explanation.
    /// </summary>
    internal static string DescribeSameName(ModPackMakerRecord old, ModPackMakerRecord updated)
    {
        if (!string.Equals(old.Md5ModDb, updated.Md5ModDb, StringComparison.OrdinalIgnoreCase))
        {
            return "re-uploaded";
        }
        if (old.Instructions != updated.Instructions)
        {
            return "new install steps";
        }
        if (DiffModPackMakerLists.IsRenumbered(old, updated))
        {
            return "moved in the load order";
        }
        return "new patch";
    }

    private static string? NonBlank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
