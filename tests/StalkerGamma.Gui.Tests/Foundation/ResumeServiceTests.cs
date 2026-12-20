using Stalker.Gamma.Models;
using StalkerGamma.Gui.Services;

namespace StalkerGamma.Gui.Tests.Foundation;

public sealed class ResumeServiceTests : IDisposable
{
    private readonly TempDir _gamma = new();
    private readonly ResumeService _resume;

    public ResumeServiceTests() => _resume = new ResumeService(new LogService(_gamma.Join("logs", "gui.log")));

    public void Dispose() => _gamma.Dispose();

    private string ResumeFile => ResumeState.GetPath(_gamma.Path);

    private string RunOptionsFile => _gamma.Join(ResumeService.RunOptionsFileName);

    private void WriteResume(string command)
    {
        var state = new ResumeState { Command = command };
        state.SetStatus("Some Addon", ResumeStatus.Complete);
        state.Write(ResumeFile);
    }

    [Fact]
    public void Find_ReadsTheCommandHeader()
    {
        WriteResume(ResumeService.UpdateApplyCommand);

        var pending = _resume.Find(_gamma.Path);

        Assert.Equal(ResumeService.UpdateApplyCommand, pending?.Command);
        Assert.Equal(ResumeFile, pending?.Path);
    }

    [Fact]
    public void Find_WithoutAFile_IsNull()
    {
        Assert.Null(_resume.Find(_gamma.Path));
        Assert.Null(_resume.Find(null));
        Assert.Null(_resume.Find(" "));
    }

    [Fact]
    public void Find_WithoutACommandHeader_IsNull()
    {
        File.WriteAllText(ResumeFile, "# stalker-gamma resume file\nComplete\tSome Addon\n");

        Assert.Null(_resume.Find(_gamma.Path));
    }

    [Fact]
    public async Task Load_ForAnotherCommand_Throws()
    {
        WriteResume(ResumeService.UpdateApplyCommand);

        await Assert.ThrowsAsync<ResumeStateException>(() =>
            _resume.LoadAsync(true, _gamma.Path, ResumeService.FullInstallCommand, CancellationToken.None)
        );
    }

    [Fact]
    public async Task Load_ResumingTheSameCommand_KeepsProgress()
    {
        WriteResume(ResumeService.FullInstallCommand);

        var state = await _resume.LoadAsync(true, _gamma.Path, ResumeService.FullInstallCommand, CancellationToken.None);

        Assert.True(state.IsComplete("Some Addon"));
        Assert.Equal(ResumeFile, state.FilePath);
    }

    [Fact]
    public async Task Load_NotResuming_StartsFresh()
    {
        WriteResume(ResumeService.UpdateApplyCommand);

        var state = await _resume.LoadAsync(false, _gamma.Path, ResumeService.FullInstallCommand, CancellationToken.None);

        Assert.True(state.IsEmpty);
        Assert.Equal(ResumeService.FullInstallCommand, state.Command);
    }

    [Fact]
    public void RunOptions_RoundTrip()
    {
        var install = new InstallRunOptions(true, false, true, true, false, true, false, true, null, null, false, 8);
        var started = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

        _resume.WriteRunOptions(
            _gamma.Path,
            new ResumeRunOptions { Command = ResumeService.FullInstallCommand, Install = install, StartedUtc = started }
        );
        var loaded = _resume.LoadRunOptions(_gamma.Path);

        Assert.Equal(install, loaded?.Install);
        Assert.Equal(started, loaded?.StartedUtc);
        Assert.False(loaded?.OneClick);
    }

    [Fact]
    public void OneClick_MarkAndClear_KeepTheRestOfTheOptions()
    {
        var update = new UpdateRunOptions(true, true, false, true, null);
        _resume.WriteRunOptions(_gamma.Path, new ResumeRunOptions { Command = ResumeService.UpdateApplyCommand, Update = update });

        _resume.MarkOneClick(_gamma.Path);
        Assert.True(_resume.IsOneClick(_gamma.Path));
        Assert.Equal(update, _resume.LoadRunOptions(_gamma.Path)?.Update);

        _resume.ClearOneClick(_gamma.Path);
        Assert.False(_resume.IsOneClick(_gamma.Path));
        Assert.Equal(update, _resume.LoadRunOptions(_gamma.Path)?.Update);
    }

    [Fact]
    public void LegacyOneClickMarker_IsMigratedToTheSidecar()
    {
        var legacy = _gamma.WriteFile(".gui-oneclick-pending");

        Assert.True(_resume.IsOneClick(_gamma.Path));

        Assert.False(File.Exists(legacy));
        Assert.True(File.Exists(RunOptionsFile));
        Assert.Equal(ResumeService.FullInstallCommand, _resume.LoadRunOptions(_gamma.Path)?.Command);
    }

    [Fact]
    public void DamagedSidecar_ReadsAsNone()
    {
        _gamma.WriteFile(ResumeService.RunOptionsFileName, "{ not json");

        Assert.Null(_resume.LoadRunOptions(_gamma.Path));
    }

    [Fact]
    public void DeleteRunOptionsIfOrphaned_KeepsThemWhileAResumeFileExists()
    {
        _resume.MarkOneClick(_gamma.Path);
        WriteResume(ResumeService.FullInstallCommand);

        _resume.DeleteRunOptionsIfOrphaned(_gamma.Path);
        Assert.True(File.Exists(RunOptionsFile));

        File.Delete(ResumeFile);
        _resume.DeleteRunOptionsIfOrphaned(_gamma.Path);
        Assert.False(File.Exists(RunOptionsFile));
    }

    [Fact]
    public void Write_SkipsAnEmptyState_AndDelete_RemovesEverything()
    {
        _resume.Write(new ResumeState { Command = ResumeService.FullInstallCommand }, _gamma.Path);
        Assert.False(File.Exists(ResumeFile));

        WriteResume(ResumeService.FullInstallCommand);
        _resume.MarkOneClick(_gamma.Path);
        _gamma.WriteFile(".gui-oneclick-pending");

        _resume.Delete(_gamma.Path);

        Assert.False(File.Exists(ResumeFile));
        Assert.False(File.Exists(RunOptionsFile));
        Assert.False(File.Exists(_gamma.Join(".gui-oneclick-pending")));
    }
}
