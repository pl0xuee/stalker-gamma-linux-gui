using LibGit2Sharp;
using Microsoft.Extensions.DependencyInjection;
using Stalker.Gamma.GammaInstallerServices;
using Stalker.Gamma.Models;
using StalkerGamma.Gui.Models;
using StalkerGamma.Gui.Services;

namespace StalkerGamma.Gui.Tests.Foundation;

public sealed class InstallStateServiceTests : IDisposable
{
    private sealed class ReadyUtilities : IUtilitiesReady
    {
        public (bool IsReady, string Reason) Check() => (true, "");
    }

    private readonly TempDir _dir = new();
    private readonly SettingsService _settings;
    private readonly OperationRunner _runner;
    private readonly InstallStateService _state;
    private readonly CliProfile _profile;

    public InstallStateServiceTests()
    {
        var log = new LogService(_dir.Join("gui.log"));
        var gui = new GuiSettingsService(log, _dir.Join("gui-settings.json"));
        _settings = new SettingsService(new StalkerGammaSettings(), gui, log, _dir.Join("settings.json"), _ => null);
        _runner = new OperationRunner(
            new ServiceCollection().BuildServiceProvider(),
            _settings,
            log,
            new ReadyUtilities(),
            new GammaProgress()
        );
        _state = new InstallStateService(_settings, _runner, new ResumeService(log), log);
        _profile = _settings.CreateDefaultProfile(_dir.Join("games"), makeActive: true);
    }

    public void Dispose() => _dir.Dispose();

    private string GammaFile(params string[] segments) => Path.Join([_profile.Gamma, .. segments]);

    private static void Touch(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "");
    }

    [Fact]
    public void WithoutAProfile_IsNoProfile()
    {
        Assert.Same(InstallState.NoProfile, _state.Get(null));
    }

    [Fact]
    public void EmptyFolders_HaveNothingInstalled()
    {
        var state = _state.Get(_profile);

        Assert.Equal(new InstallState(true, false, false, null, null, false), state);
    }

    [Theory]
    [InlineData("AnomalyDX11AVX.exe")]
    [InlineData("AnomalyDX11.exe")]
    public void FindsGammaAndAnomaly(string anomalyExe)
    {
        Touch(GammaFile("ModOrganizer.exe"));
        Touch(Path.Join(_profile.Anomaly, "bin", anomalyExe));

        var state = _state.Get(_profile);

        Assert.True(state.GammaInstalled);
        Assert.True(state.AnomalyInstalled);
    }

    [Fact]
    public void AResumeFile_CanBeResumed()
    {
        Directory.CreateDirectory(_profile.Gamma);
        new ResumeState { Command = ResumeService.FullInstallCommand }.Write(ResumeState.GetPath(_profile.Gamma));

        Assert.True(_state.Get(_profile).HasResume);
    }

    [Fact]
    public void ReadsTheInstalledCommitFromTheDownloadedRepo()
    {
        var repoPath = GammaFile("downloads", "Stalker_GAMMA.git");
        Repository.Init(repoPath);
        string sha;
        using (var repo = new Repository(repoPath))
        {
            File.WriteAllText(Path.Join(repoPath, "readme.txt"), "zone");
            Commands.Stage(repo, "readme.txt");
            var when = new DateTimeOffset(2026, 3, 4, 5, 6, 7, TimeSpan.Zero);
            var signature = new Signature("Stalker", "stalker@example.com", when);
            var commit = repo.Commit("First", signature, signature);
            repo.Refs.Add("refs/remotes/origin/main", commit.Id);
            sha = commit.Sha;
        }

        var state = _state.Get(_profile);

        Assert.Equal(sha[..7], state.GammaCommitShort);
        Assert.Equal(new DateTimeOffset(2026, 3, 4, 5, 6, 7, TimeSpan.Zero), state.GammaCommitDate);
    }

    [Fact]
    public void ABrokenRepo_HasNoCommit()
    {
        Directory.CreateDirectory(GammaFile("downloads", "Stalker_GAMMA.git"));

        var state = _state.Get(_profile);

        Assert.Null(state.GammaCommitShort);
        Assert.Null(state.GammaCommitDate);
    }

    [Fact]
    public async Task RefreshesAfterAnOperationAndWhenTheProfileChanges()
    {
        var changes = 0;
        _state.Changed += () => changes++;
        Touch(GammaFile("ModOrganizer.exe"));

        await _runner.RunAsync("Work", (_, _) => Task.CompletedTask, usesEngine: false);

        Assert.True(_state.Current.GammaInstalled);
        Assert.Equal(1, changes);

        var other = _settings.CreateDefaultProfile(_dir.Join("other"), makeActive: true);

        Assert.Same(other, _settings.ActiveProfile);
        Assert.False(_state.Current.GammaInstalled);
        Assert.Equal(2, changes);
    }
}
