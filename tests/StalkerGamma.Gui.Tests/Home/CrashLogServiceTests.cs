using StalkerGamma.Gui.Services;
using StalkerGamma.Gui.Services.Play;

namespace StalkerGamma.Gui.Tests.Home;

public sealed class CrashLogServiceTests : IDisposable
{
    private const string Crash = """
        ! Unknown command: g_always_run_toggle
        * [x-ray]: economy: strings[30496 K], smem[0 K]
        FATAL ERROR

        [error]Expression    : <no expression>
        [error]Function      : CScriptEngine::lua_pcall_failed
        [error]Arguments     : LUA error: grok_artefacts_random_spawner.script:212: attempt to index a nil value


        stack trace:

        0x00007FF6A1B2C3D4: xrCore.dll, xrDebug::backend()
        0x00007FF6A1B2C5E0: xrCore.dll, xrDebug::fatal()

        [DSH]: lines written after the crash
        """;

    private readonly TempDir _dir = new();
    private readonly CrashLogService _service;

    public CrashLogServiceTests() => _service = new CrashLogService(new LogService(_dir.Join("logs", "gui.log")));

    public void Dispose() => _dir.Dispose();

    private string Anomaly => _dir.Join("anomaly");

    private string Gamma => _dir.Join("gamma");

    [Fact]
    public void Extract_TakesTheFatalBlockThroughTheStackTrace()
    {
        var (hasFatal, excerpt) = CrashLogService.Extract(Crash);
        Assert.True(hasFatal);
        var lines = excerpt.Split('\n');
        Assert.Equal("FATAL ERROR", lines[0]);
        Assert.Contains("[error]Arguments     : LUA error", excerpt);
        Assert.Equal("0x00007FF6A1B2C5E0: xrCore.dll, xrDebug::fatal()", lines[^1]);
        Assert.DoesNotContain("Unknown command", excerpt);
        Assert.DoesNotContain("[DSH]", excerpt);
    }

    [Fact]
    public void Extract_WithCrlfLineEndings_GivesTheSameExcerpt()
    {
        var crlf = Crash.ReplaceLineEndings("\r\n");
        Assert.Equal(CrashLogService.Extract(Crash), CrashLogService.Extract(crlf));
        Assert.DoesNotContain('\r', CrashLogService.Extract(crlf).Excerpt);
    }

    [Fact]
    public void Extract_TakesTheLastCrash()
    {
        var (_, excerpt) = CrashLogService.Extract("FATAL ERROR\nold\n\nmore\nFATAL ERROR\nnew");
        Assert.Equal("FATAL ERROR\nnew", excerpt);
    }

    [Fact]
    public void Extract_StopsAtEightyLines()
    {
        var text = "FATAL ERROR\n" + string.Join('\n', Enumerable.Range(1, 200).Select(i => $"line {i}"));
        var lines = CrashLogService.Extract(text).Excerpt.Split('\n');
        Assert.Equal(CrashLogService.MaxFatalLines, lines.Length);
        Assert.Equal("line 79", lines[^1]);
    }

    [Fact]
    public void Extract_WithoutACrash_TakesTheLastFortyLines()
    {
        var text = string.Join('\n', Enumerable.Range(1, 100).Select(i => $"line {i}")) + "\n\n";
        var (hasFatal, excerpt) = CrashLogService.Extract(text);
        Assert.False(hasFatal);
        var lines = excerpt.Split('\n');
        Assert.Equal(CrashLogService.TailLines, lines.Length);
        Assert.Equal("line 61", lines[0]);
        Assert.Equal("line 100", lines[^1]);
    }

    [Fact]
    public void FindLatest_WithoutLogFolders_IsNull() => Assert.Null(_service.FindLatest(Anomaly, Gamma));

    [Fact]
    public void FindLatest_ReadsTheAnomalyLog()
    {
        var path = _dir.WriteFile("anomaly/appdata/logs/xray_steamuser.log", Crash.ReplaceLineEndings("\r\n"));
        var report = _service.FindLatest(Anomaly, Gamma);
        Assert.NotNull(report);
        Assert.Equal(path, report.Path);
        Assert.True(report.HasFatal);
        Assert.StartsWith("FATAL ERROR\n", report.Excerpt);
    }

    [Fact]
    public void FindLatest_PicksTheNewestLogAcrossBothFolders()
    {
        var older = _dir.WriteFile("anomaly/appdata/logs/xray_steamuser.log", "old");
        var newer = _dir.WriteFile("gamma/overwrite/appdata/logs/xray_steamuser.log", Crash);
        _dir.WriteFile("gamma/overwrite/appdata/logs/notes.log", "not an engine log");
        File.SetLastWriteTimeUtc(older, DateTime.UtcNow.AddHours(-2));
        File.SetLastWriteTimeUtc(newer, DateTime.UtcNow.AddHours(-1));

        var report = _service.FindLatest(Anomaly, Gamma);
        Assert.Equal(newer, report?.Path);
        Assert.Equal(new DateTimeOffset(File.GetLastWriteTimeUtc(newer), TimeSpan.Zero), report?.Timestamp);
    }

    [Fact]
    public void Read_KeepsLatin1TextReadable()
    {
        var path = _dir.Join("xray_steamuser.log");
        File.WriteAllBytes(path, [.. "FATAL ERROR\nsave "u8, 0xE9, .. "\n"u8]);
        Assert.Equal("FATAL ERROR\nsave é", CrashLogService.Read(path).Excerpt);
    }

    [Fact]
    public void FormatForDiscord_NamesTheVersionProtonAndTimeAboveACodeBlock()
    {
        var at = new DateTimeOffset(new DateTime(2026, 12, 19, 21, 4, 0, DateTimeKind.Local));
        var report = new CrashReport("/l/xray_steamuser.log", at, true, "FATAL ERROR\n[error]Line : 266");
        Assert.Equal(
            "GAMMA abc1234 · GE-Proton9-20 · 2026-12-19 21:04\n```\nFATAL ERROR\n[error]Line : 266\n```",
            CrashLogService.FormatForDiscord(report, "abc1234", "GE-Proton9-20")
        );
    }

    [Theory]
    [InlineData("Proton 9.0", "Proton 9.0")]
    [InlineData("Proton Experimental", "Proton Experimental")]
    [InlineData("proton-cachyos", "proton-cachyos")]
    [InlineData("Luxtorpeda", "Proton Luxtorpeda")]
    public void FormatForDiscord_SaysProtonOnce(string protonName, string expected)
    {
        var report = new CrashReport("/l/x.log", DateTimeOffset.UnixEpoch, true, "FATAL ERROR");
        Assert.StartsWith($"GAMMA abc1234 · {expected} · ", CrashLogService.FormatForDiscord(report, "abc1234", protonName));
    }

    [Fact]
    public void FormatForDiscord_FillsInWhatIsUnknownAndKeepsTheCodeBlockClosed()
    {
        var report = new CrashReport("/l/x.log", DateTimeOffset.UnixEpoch, true, "a ``` b");
        var text = CrashLogService.FormatForDiscord(report, null, null);
        Assert.StartsWith("GAMMA version unknown · Proton not set · ", text);
        Assert.EndsWith("\n```\na ''' b\n```", text);
    }
}
