using StalkerGamma.Gui.Services;

namespace StalkerGamma.Gui.Tests.Foundation;

public sealed class GameProcessServiceTests : IDisposable
{
    private readonly TempDir _proc = new();

    public void Dispose() => _proc.Dispose();

    private static string Argv(params string[] args) => string.Join('\0', args) + "\0";

    [Theory]
    [InlineData("/home/me/Games/GAMMA/gamma/ModOrganizer.exe")]
    [InlineData("Z:\\home\\me\\Games\\GAMMA\\gamma\\ModOrganizer.exe")]
    [InlineData("C:\\GAMMA\\modorganizer.EXE")]
    [InlineData("ModOrganizer.exe")]
    public void ModOrganizer_IsMatched(string exe)
    {
        Assert.True(GameProcessService.IsGameCommandLine(Argv(exe)));
        Assert.Equal(GameProcessService.ProcessKind.Mo2, GameProcessService.Classify(Argv(exe)));
    }

    [Fact]
    public void ModOrganizer_AsAnArgumentToProton_IsMatched()
    {
        var cmdline = Argv("python3", "/steam/compatibilitytools.d/GE-Proton/proton", "waitforexitandrun", "/games/gamma/ModOrganizer.exe");

        Assert.True(GameProcessService.IsGameCommandLine(cmdline));
    }

    [Theory]
    [InlineData("Z:\\games\\anomaly\\bin\\AnomalyDX11AVX.exe")]
    [InlineData("/games/anomaly/bin/AnomalyDX11.exe")]
    [InlineData("/games/anomaly/BIN/anomalydx10.exe")]
    public void Anomaly_InABinFolder_IsTheGame(string exe)
    {
        Assert.Equal(GameProcessService.ProcessKind.Game, GameProcessService.Classify(Argv(exe)));
    }

    [Theory]
    [InlineData("/games/anomaly/AnomalyLauncher.exe")]
    [InlineData("/games/anomaly/bin/xrEngine.exe")]
    [InlineData("/usr/bin/ModOrganizer.exe.bak")]
    [InlineData("/home/me/notes/ModOrganizer.txt")]
    [InlineData("")]
    public void OtherPrograms_AreNotMatched(string exe)
    {
        Assert.False(GameProcessService.IsGameCommandLine(Argv(exe)));
    }

    private void AddProcess(int pid, string uid, params string[] argv)
    {
        _proc.WriteFile($"{pid}/cmdline", Argv(argv));
        _proc.WriteFile($"{pid}/status", $"Name:\tx\nUid:\t{uid}\t{uid}\t{uid}\t{uid}\n");
    }

    [Fact]
    public void Scan_OnlyCountsTheUsersOwnProcesses()
    {
        AddProcess(100, "1000", "/games/gamma/ModOrganizer.exe");
        AddProcess(200, "1001", "/games/anomaly/bin/AnomalyDX11.exe");
        AddProcess(300, "1000", "/usr/bin/bash");
        _proc.WriteFile("self/status", "Uid:\t1000\t1000\t1000\t1000\n");

        Assert.Equal((true, false), GameProcessService.Scan(_proc.Path, "1000"));
        Assert.Equal((false, true), GameProcessService.Scan(_proc.Path, "1001"));
        Assert.Equal("1000", GameProcessService.ReadUid(_proc.Join("self", "status")));
    }

    [Fact]
    public void Scan_WithAMissingProcFolder_FindsNothing()
    {
        Assert.Equal((false, false), GameProcessService.Scan(_proc.Join("missing"), "1000"));
    }
}
