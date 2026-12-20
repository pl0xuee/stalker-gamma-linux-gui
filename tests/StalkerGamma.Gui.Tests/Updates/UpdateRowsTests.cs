using Stalker.Gamma.Extensions;
using Stalker.Gamma.Models;
using StalkerGamma.Gui.Services.Updates;

namespace StalkerGamma.Gui.Tests.Updates;

public sealed class UpdateRowsTests
{
    private static ModPackMakerRecord Mod(
        string name,
        string? zip = null,
        string md5 = "aa",
        string? instructions = null,
        string? patch = null,
        int counter = 0
    ) =>
        new()
        {
            DlLink = $"https://www.moddb.com/{name}",
            AddonName = name,
            ZipName = zip ?? $"{name}.7z",
            Md5ModDb = md5,
            Instructions = instructions,
            Patch = patch,
            Counter = counter,
        };

    private static readonly Dictionary<string, int> NoCounts = [];

    [Fact]
    public void Added_IsNew_WithOnlyTheAvailableArchive()
    {
        var row = UpdateRows.FromDiff(new ModPackMakerRecordDiff(DiffType.Added, null, Mod("Arsenal", "arsenal-2.7z")));

        Assert.Equal(UpdateChange.New, row.Change);
        Assert.Equal("Arsenal", row.Name);
        Assert.Null(row.Installed);
        Assert.Equal("arsenal-2.7z", row.Available);
        Assert.Equal("—", row.InstalledText);
        Assert.Equal("NEW", row.StatusText);
        Assert.True(row.IsNew);
        Assert.False(row.HasNote);
    }

    [Fact]
    public void Removed_KeepsTheInstalledArchive()
    {
        var row = UpdateRows.FromDiff(new ModPackMakerRecordDiff(DiffType.Removed, Mod("Old HUD", "hud.zip"), null));

        Assert.Equal(UpdateChange.Removed, row.Change);
        Assert.Equal("hud.zip", row.InstalledText);
        Assert.Equal("—", row.AvailableText);
        Assert.Equal("REMOVED", row.StatusText);
        Assert.True(row.IsRemoved);
    }

    [Fact]
    public void Modified_WithANewArchive_ShowsBothNamesAndNoNote()
    {
        var row = UpdateRows.FromDiff(
            new ModPackMakerRecordDiff(DiffType.Modified, Mod("Weather", "weather-1.zip"), Mod("Weather", "weather-2.zip"))
        );

        Assert.Equal(UpdateChange.Updated, row.Change);
        Assert.Equal("weather-1.zip", row.Installed);
        Assert.Equal("weather-2.zip", row.Available);
        Assert.Equal("UPDATED", row.StatusText);
        Assert.True(row.IsUpdated);
        Assert.Null(row.Note);
    }

    [Theory]
    [InlineData("bb", null, null, 0, 0, "re-uploaded")]
    [InlineData("aa", "new steps", null, 0, 0, "new install steps")]
    [InlineData("aa", null, null, 3, 4, "moved in the load order")]
    [InlineData("aa", null, "- someone", 0, 0, "new patch")]
    public void Modified_WithTheSameArchive_SaysWhatChanged(
        string newMd5,
        string? instructions,
        string? patch,
        int oldCounter,
        int newCounter,
        string expected
    )
    {
        var old = Mod("Guns", counter: oldCounter);
        var updated = Mod("Guns", md5: newMd5, instructions: instructions, patch: patch, counter: newCounter);

        var row = UpdateRows.FromDiff(new ModPackMakerRecordDiff(DiffType.Modified, old, updated));

        Assert.Equal(expected, row.Note);
        Assert.True(row.HasNote);
    }

    [Fact]
    public void Name_FallsBackToTheLinkThenAPlaceholder()
    {
        var linkOnly = new ModPackMakerRecord { DlLink = "https://example.com/mod.zip", AddonName = " " };
        var nothing = new ModPackMakerRecord { DlLink = "" };

        Assert.Equal(
            "https://example.com/mod.zip",
            UpdateRows.FromDiff(new ModPackMakerRecordDiff(DiffType.Added, null, linkOnly)).Name
        );
        Assert.Equal("Unnamed mod", UpdateRows.FromDiff(new ModPackMakerRecordDiff(DiffType.Added, null, nothing)).Name);
    }

    [Fact]
    public void Build_ListsUpdatedReposWithShortShasAndCommitCounts()
    {
        RepoRevision[] repos =
        [
            new("Stalker_GAMMA", "https://github.com/Grokitach/Stalker_GAMMA", "main", "0123456789abcdef", "fedcba9876543210"),
            new("gamma_setup", "https://github.com/Grokitach/gamma_setup", "main", "abcdef1", "ABCDEF1"),
            new("gamma_large_files_v2", "https://github.com/Grokitach/gamma_large_files_v2", "main", null, "1111111"),
        ];

        var rows = UpdateRows.Build([], repos, new Dictionary<string, int> { ["Stalker_GAMMA"] = 12 });

        var row = Assert.Single(rows);
        Assert.Equal("Stalker_GAMMA", row.Name);
        Assert.Equal("0123456", row.Installed);
        Assert.Equal("fedcba9", row.Available);
        Assert.Equal("12 commits", row.Note);
        Assert.True(row.IsRepo);
    }

    [Fact]
    public void Build_SortsByChangeThenReposFirstThenName()
    {
        ModPackMakerRecordDiff[] diffs =
        [
            new(DiffType.Removed, Mod("zeta"), null),
            new(DiffType.Added, null, Mod("beta")),
            new(DiffType.Modified, Mod("Alpha", "a1.zip"), Mod("Alpha", "a2.zip")),
            new(DiffType.Added, null, Mod("Aardvark")),
        ];
        RepoRevision[] repos = [new("Stalker_GAMMA", "u", "main", "1111111", "2222222")];

        var rows = UpdateRows.Build(diffs, repos, NoCounts);

        Assert.Equal(["Stalker_GAMMA", "Alpha", "Aardvark", "beta", "zeta"], rows.Select(r => r.Name));
        Assert.Null(rows[0].Note);
    }

    [Fact]
    public void Count_TalliesEachKind()
    {
        ModPackMakerRecordDiff[] diffs =
        [
            new(DiffType.Removed, Mod("a"), null),
            new(DiffType.Added, null, Mod("b")),
            new(DiffType.Added, null, Mod("c")),
            new(DiffType.Modified, Mod("d", "d1"), Mod("d", "d2")),
        ];

        var counts = UpdateRows.Count(UpdateRows.Build(diffs, [], NoCounts));

        Assert.Equal(new UpdateCounts(1, 2, 1), counts);
        Assert.Equal(4, counts.Total);
        Assert.Equal(0, UpdateCounts.None.Total);
    }

    [Theory]
    [InlineData(1, "1 commit")]
    [InlineData(0, "0 commits")]
    [InlineData(37, "37 commits")]
    public void Commits_Pluralises(int count, string expected) => Assert.Equal(expected, UpdateRows.Commits(count));

    [Theory]
    [InlineData("0123456789", "0123456")]
    [InlineData("abc", "abc")]
    public void ShortSha_TakesSevenCharacters(string sha, string expected) =>
        Assert.Equal(expected, UpdateRows.ShortSha(sha));

    [Fact]
    public void RepoRevision_NeedsBothShasToCountAsChecked()
    {
        Assert.False(new RepoRevision("r", "u", "main", null, "a").WasChecked);
        Assert.False(new RepoRevision("r", "u", "main", "a", null).HasUpdate);
        Assert.False(new RepoRevision("r", "u", "main", "ABC", "abc").HasUpdate);
        Assert.True(new RepoRevision("r", "u", "main", "abc", "abd").HasUpdate);
    }

    [Fact]
    public void Result_ListsReposThatCouldNotBeChecked()
    {
        var result = new UpdateCheckResult(
            [],
            [new("Stalker_GAMMA", "u", "main", "a", "a"), new("gamma_setup", "u", "main", null, "b")],
            []
        );

        Assert.Equal(["gamma_setup"], result.UncheckedRepos);
    }
}
