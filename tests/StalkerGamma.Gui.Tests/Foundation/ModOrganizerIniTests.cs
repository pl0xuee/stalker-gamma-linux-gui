using StalkerGamma.Gui.Utilities;

namespace StalkerGamma.Gui.Tests.Foundation;

public class ModOrganizerIniTests
{
    private const string EngineIni = """
        [General]
        gameName=STALKER Anomaly
        selected_profile=@ByteArray(G.A.M.M.A)
        gamePath=@ByteArray(Z:\\home\\me\\anomaly)
        version=2.4.4
        first_start=false

        [customExecutables]
        size=1
        """;

    [Fact]
    public void GetSelectedProfile_ReadsTheByteArray()
    {
        Assert.Equal("G.A.M.M.A", ModOrganizerIni.GetSelectedProfile(EngineIni));
    }

    [Fact]
    public void GetSelectedProfile_IsNullWhenMissing()
    {
        Assert.Null(ModOrganizerIni.GetSelectedProfile("[General]\ngameName=STALKER Anomaly\n"));
    }

    [Fact]
    public void SetSelectedProfile_ReplacesOnlyThatLine()
    {
        var updated = ModOrganizerIni.SetSelectedProfile(EngineIni, "Hardcore");

        Assert.Equal(EngineIni.Replace("@ByteArray(G.A.M.M.A)", "@ByteArray(Hardcore)"), updated);
    }

    [Fact]
    public void SetSelectedProfile_TakesDollarSignsLiterally()
    {
        var updated = ModOrganizerIni.SetSelectedProfile(EngineIni, "$1 and $0");

        Assert.Equal("$1 and $0", ModOrganizerIni.GetSelectedProfile(updated));
    }

    [Fact]
    public void SetSelectedProfile_KeepsCrlfLineEndings()
    {
        var crlf = EngineIni.Replace("\n", "\r\n");

        var updated = ModOrganizerIni.SetSelectedProfile(crlf, "Hardcore");

        Assert.Equal(crlf.Replace("@ByteArray(G.A.M.M.A)", "@ByteArray(Hardcore)"), updated);
    }

    [Fact]
    public void SetSelectedProfile_InsertsUnderGeneralWhenMissing()
    {
        var updated = ModOrganizerIni.SetSelectedProfile(
            "[General]\r\ngameName=STALKER Anomaly\r\n[Settings]\r\nx=1\r\n",
            "G.A.M.M.A"
        );

        Assert.Equal(
            "[General]\r\nselected_profile=@ByteArray(G.A.M.M.A)\r\ngameName=STALKER Anomaly\r\n[Settings]\r\nx=1\r\n",
            updated
        );
    }

    [Fact]
    public void SetSelectedProfile_CreatesGeneralWhenAbsent()
    {
        var updated = ModOrganizerIni.SetSelectedProfile("[Settings]\nx=1\n", "G.A.M.M.A");

        Assert.Equal("[General]\nselected_profile=@ByteArray(G.A.M.M.A)\n[Settings]\nx=1\n", updated);
    }

    [Fact]
    public void SetSelectedProfile_HandlesGeneralOnTheLastLine()
    {
        var updated = ModOrganizerIni.SetSelectedProfile("[General]", "P");

        Assert.Equal("[General]\nselected_profile=@ByteArray(P)\n", updated);
    }

    [Fact]
    public void GamePath_RoundTrips()
    {
        Assert.Equal(@"Z:\\home\\me\\anomaly", ModOrganizerIni.GetGamePath(EngineIni));

        var updated = ModOrganizerIni.SetGamePath(EngineIni, @"Z:\\mnt\\games\\anomaly");

        Assert.Equal(@"Z:\\mnt\\games\\anomaly", ModOrganizerIni.GetGamePath(updated));
        Assert.Equal("G.A.M.M.A", ModOrganizerIni.GetSelectedProfile(updated));
    }

    [Theory]
    [InlineData("/home/me/anomaly", @"Z:\\home\\me\\anomaly")]
    [InlineData("/home/me/anomaly/", @"Z:\\home\\me\\anomaly")]
    [InlineData("/mnt/My Games/anomaly", @"Z:\\mnt\\My Games\\anomaly")]
    public void ToWineZPath_MatchesTheEngine(string linux, string expected)
    {
        Assert.Equal(expected, ModOrganizerIni.ToWineZPath(linux));
    }

    [Fact]
    public void KeyPrefixes_AreNotConfusedWithTheKey()
    {
        const string ini = "[General]\nselected_profile_backup=@ByteArray(Old)\n";

        Assert.Null(ModOrganizerIni.GetSelectedProfile(ini));
    }
}
