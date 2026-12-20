using StalkerGamma.Gui.Services.Updates;

namespace StalkerGamma.Gui.Tests.Updates;

public sealed class GithubUrlTests
{
    [Theory]
    [InlineData("https://github.com/Grokitach/Stalker_GAMMA", "Grokitach", "Stalker_GAMMA")]
    [InlineData("https://github.com/Grokitach/Stalker_GAMMA.git", "Grokitach", "Stalker_GAMMA")]
    [InlineData("https://github.com/Grokitach/Stalker_GAMMA/", "Grokitach", "Stalker_GAMMA")]
    [InlineData("https://github.com/Grokitach/gamma_setup.GIT/", "Grokitach", "gamma_setup")]
    [InlineData("http://www.github.com/owner/repo", "owner", "repo")]
    [InlineData("  https://GitHub.com/owner/repo/tree/main  ", "owner", "repo")]
    public void ReadsOwnerAndRepo(string url, string owner, string repo)
    {
        Assert.True(UpdateCheckService.TryGetGithubOwnerAndRepo(url, out var o, out var r));
        Assert.Equal(owner, o);
        Assert.Equal(repo, r);
    }

    [Theory]
    [InlineData("https://gitlab.com/owner/repo")]
    [InlineData("https://github.com")]
    [InlineData("https://github.com/")]
    [InlineData("https://github.com/owner")]
    [InlineData("https://github.com/owner/.git")]
    [InlineData("git@github.com:owner/repo.git")]
    [InlineData("ftp://github.com/owner/repo")]
    [InlineData("not a url")]
    [InlineData("")]
    public void RejectsAnythingElse(string url)
    {
        Assert.False(UpdateCheckService.TryGetGithubOwnerAndRepo(url, out var owner, out var repo));
        Assert.Equal("", owner);
        Assert.Equal("", repo);
    }
}
