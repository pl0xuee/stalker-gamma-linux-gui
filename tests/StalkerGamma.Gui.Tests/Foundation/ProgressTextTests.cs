using StalkerGamma.Gui.Controls;

namespace StalkerGamma.Gui.Tests.Foundation;

public class ProgressTextTests
{
    [Theory]
    [InlineData(-5, "0 B")]
    [InlineData(0, "0 B")]
    [InlineData(512, "512 B")]
    [InlineData(1023, "1023 B")]
    [InlineData(1024, "1.0 KB")]
    [InlineData(1536, "1.5 KB")]
    [InlineData(41_446_531_891, "38.6 GB")]
    public void Bytes_UsesBinaryUnitsWithOneDecimal(long bytes, string expected)
    {
        Assert.Equal(expected, ProgressText.Bytes(bytes));
    }

    [Fact]
    public void Bytes_JustUnderTheNextUnit_ShowsTheNextUnit()
    {
        Assert.Equal("1.0 GB", ProgressText.Bytes(1024L * 1024 * 1024 - 1024 * 10));
    }

    [Fact]
    public void Bytes_BeyondTerabytes_StaysInTerabytes()
    {
        Assert.Equal("2048.0 TB", ProgressText.Bytes(2048L * 1024 * 1024 * 1024 * 1024));
    }

    [Fact]
    public void Rate_ClampsNegativeSpeedToZero()
    {
        Assert.Equal("12.0 MB/s", ProgressText.Rate(12 * 1024 * 1024));
        Assert.Equal("0 B/s", ProgressText.Rate(-1));
    }

    [Theory]
    [InlineData(0, "less than a minute")]
    [InlineData(59, "less than a minute")]
    [InlineData(60, "about 1 min")]
    [InlineData(61, "about 2 min")]
    [InlineData(41 * 60, "about 41 min")]
    [InlineData(60 * 60, "about 1 h")]
    [InlineData(125 * 60, "about 2 h 5 min")]
    public void Duration_RoundsUpToWholeMinutes(int seconds, string expected)
    {
        Assert.Equal(expected, ProgressText.Duration(TimeSpan.FromSeconds(seconds)));
    }

    [Theory]
    [InlineData(0.0, "0%")]
    [InlineData(0.999, "99%")]
    [InlineData(1.0, "100%")]
    [InlineData(1.5, "100%")]
    [InlineData(-0.2, "0%")]
    [InlineData(double.NaN, "0%")]
    public void Percent_RoundsDownAndClamps(double fraction, string expected)
    {
        Assert.Equal(expected, ProgressText.Percent(fraction));
    }

    [Fact]
    public void Stats_JoinsEveryKnownPart()
    {
        var text = ProgressText.Stats(
            152,
            412,
            "mods",
            15_247_133_081,
            41_446_531_891,
            12.1 * 1024 * 1024,
            TimeSpan.FromMinutes(41)
        );

        Assert.Equal("152 / 412 mods · 14.2 GB of 38.6 GB · 12.1 MB/s · about 41 min left", text);
    }

    [Fact]
    public void Stats_LeavesOutUnknownParts()
    {
        Assert.Equal("3 / 10", ProgressText.Stats(3, 10, " ", 0, 0, 0, null));
        Assert.Equal("1.5 KB", ProgressText.Stats(0, 0, "mods", 1536, 0, 0, TimeSpan.FromSeconds(-1)));
        Assert.Equal("", ProgressText.Stats(0, 0, "mods", 0, 0, 0, null));
    }

    [Fact]
    public void Stats_ShowsOnlyBytesDoneWhileTheKnownTotalTrails()
    {
        // Sizes become known as downloads start, so the total can lag behind what is done.
        Assert.Equal("142.7 MB", ProgressText.Stats(0, 0, "", 149_632_614, 149_632_614, 0, null));
        Assert.Equal("142.7 MB", ProgressText.Stats(0, 0, "", 149_632_614, 100_000_000, 0, null));
        Assert.Equal("95.4 MB of 142.7 MB", ProgressText.Stats(0, 0, "", 100_000_000, 149_632_614, 0, null));
    }
}
