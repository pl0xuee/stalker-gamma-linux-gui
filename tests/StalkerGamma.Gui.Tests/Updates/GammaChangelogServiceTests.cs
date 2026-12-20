using StalkerGamma.Gui.Services.Updates;

namespace StalkerGamma.Gui.Tests.Updates;

public sealed class GammaChangelogServiceTests
{
    [Fact]
    public void Parse_ListsCommitsNewestFirst()
    {
        var log = GammaChangelogService.Parse("Stalker_GAMMA", CompareFixture.Json);

        Assert.NotNull(log);
        Assert.Equal("Stalker_GAMMA", log.Repo);
        Assert.Equal(4, log.TotalCommits);
        Assert.Equal(
            ["Updated modlist", "No description", "Fix the HUD overlapping the compass", "Rebalanced ammo prices"],
            log.Commits.Select(c => c.Message)
        );
        Assert.Equal("https://github.com/Grokitach/Stalker_GAMMA/compare/1111111aaaa...main", log.CompareUrl);
        Assert.True(log.HasCompareUrl);
        Assert.Equal("4 commits", log.CountText);
    }

    [Fact]
    public void Parse_ReadsShaAndDate_PreferringTheCommitter()
    {
        var log = GammaChangelogService.Parse("Stalker_GAMMA", CompareFixture.Json)!;
        var oldest = log.Commits[^1];

        Assert.Equal("a1b2c3d", oldest.ShortSha);
        Assert.Equal(new DateTimeOffset(2026, 6, 1, 10, 0, 0, TimeSpan.Zero), oldest.Date);
        Assert.Equal(new DateTimeOffset(2026, 6, 3, 18, 0, 0, TimeSpan.Zero), log.Commits[^2].Date);
        Assert.Null(log.Commits[1].Date);
        Assert.Equal("", log.Commits[1].DateText);
    }

    [Fact]
    public void Parse_KeepsTheNewestWhenThereAreTooMany()
    {
        var log = GammaChangelogService.Parse("gamma_setup", CompareFixture.Json, maxCommits: 2)!;

        Assert.Equal(["Updated modlist", "No description"], log.Commits.Select(c => c.Message));
        Assert.Equal(4, log.TotalCommits);
        Assert.Equal("4 commits, newest 2 shown", log.CountText);
    }

    [Fact]
    public void Parse_TotalIsAtLeastWhatWasListed()
    {
        var log = GammaChangelogService.Parse(
            "r",
            """{"total_commits": 0, "commits": [{"sha": "abc", "commit": {"message": "x"}}]}"""
        )!;

        Assert.Equal(1, log.TotalCommits);
        Assert.False(log.HasCompareUrl);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{"message": "API rate limit exceeded"}""")]
    [InlineData("""{"commits": {}}""")]
    public void Parse_AnythingButACompare_IsNull(string json) => Assert.Null(GammaChangelogService.Parse("r", json));

    [Theory]
    [InlineData("Fix crash", "Fix crash")]
    [InlineData("\n\n  Fix crash  \nmore", "Fix crash")]
    [InlineData("Merge pull request #1 from a/b\n\nAdd new guns", "Add new guns")]
    [InlineData("Merge pull request #1 from a/b", "Merge pull request #1 from a/b")]
    [InlineData("Merge branch 'main'\n\nsomething", "Merge branch 'main'")]
    [InlineData("   ", "No description")]
    public void Headline(string message, string expected) =>
        Assert.Equal(expected, GammaChangelogService.Headline(message));
}
