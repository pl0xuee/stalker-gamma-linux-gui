using System.Text;
using StalkerGamma.Gui.Services.Steam;

namespace StalkerGamma.Gui.Tests.Foundation;

public class BinaryVdfTests
{
    // A shortcuts.vdf as Steam writes it: one shortcut with a signed appid, a string and a tag map.
    private static byte[] SteamShortcutsFixture()
    {
        var b = new List<byte>();
        void Type(byte t) => b.Add(t);
        void CStr(string s)
        {
            b.AddRange(Encoding.UTF8.GetBytes(s));
            b.Add(0);
        }
        void Int(int v) => b.AddRange(BitConverter.GetBytes(v));

        Type(0x00);
        CStr("shortcuts");
        Type(0x00);
        CStr("0");
        Type(0x02);
        CStr("appid");
        Int(-123456789);
        Type(0x01);
        CStr("AppName");
        CStr("STALKER GAMMA");
        Type(0x01);
        CStr("Exe");
        CStr("\"/games/gamma/ModOrganizer.exe\"");
        Type(0x00);
        CStr("tags");
        Type(0x01);
        CStr("0");
        CStr("StalkerGammaGui");
        Type(0x08); // tags
        Type(0x08); // "0"
        Type(0x08); // shortcuts
        Type(0x08); // root
        return b.ToArray();
    }

    [Fact]
    public void Read_ParsesSteamShortcutsLayout()
    {
        var root = BinaryVdf.Read(SteamShortcutsFixture());

        var shortcuts = Assert.IsType<Dictionary<string, object>>(root["shortcuts"]);
        var entry = Assert.IsType<Dictionary<string, object>>(shortcuts["0"]);
        Assert.Equal(-123456789, entry["appid"]);
        Assert.Equal("STALKER GAMMA", entry["AppName"]);
        Assert.Equal("\"/games/gamma/ModOrganizer.exe\"", entry["Exe"]);
        var tags = Assert.IsType<Dictionary<string, object>>(entry["tags"]);
        Assert.Equal("StalkerGammaGui", tags["0"]);
    }

    [Fact]
    public void Write_ReproducesTheOriginalBytes()
    {
        var original = SteamShortcutsFixture();

        Assert.Equal(original, BinaryVdf.Write(BinaryVdf.Read(original)));
    }

    [Fact]
    public void RoundTrip_KeepsThirdPartyValueTypes()
    {
        // Steam ROM Manager and Heroic write float, uint64 and int64 nodes; they must survive a rewrite.
        var root = new Dictionary<string, object>
        {
            ["entry"] = new Dictionary<string, object>
            {
                ["float"] = 1.5f,
                ["uint64"] = ulong.MaxValue,
                ["int64"] = long.MinValue,
                ["int"] = -1,
                ["text"] = "Сталкер: Зона",
            },
        };

        var back = BinaryVdf.Read(BinaryVdf.Write(root));

        var entry = Assert.IsType<Dictionary<string, object>>(back["entry"]);
        Assert.Equal(1.5f, Assert.IsType<float>(entry["float"]));
        Assert.Equal(ulong.MaxValue, Assert.IsType<ulong>(entry["uint64"]));
        Assert.Equal(long.MinValue, Assert.IsType<long>(entry["int64"]));
        Assert.Equal(-1, Assert.IsType<int>(entry["int"]));
        Assert.Equal("Сталкер: Зона", entry["text"]);
    }

    [Fact]
    public void Read_KeysAreCaseInsensitive()
    {
        var root = BinaryVdf.Read(SteamShortcutsFixture());

        Assert.True(root.ContainsKey("SHORTCUTS"));
    }

    [Fact]
    public void Read_EmptyFile_IsAnEmptyMap()
    {
        Assert.Empty(BinaryVdf.Read([]));
    }

    [Fact]
    public void Read_MissingMapTerminator_Throws()
    {
        var data = SteamShortcutsFixture();

        Assert.Throws<InvalidDataException>(() => BinaryVdf.Read(data[..^1]));
    }

    [Fact]
    public void Read_UnterminatedString_Throws()
    {
        byte[] data = [0x01, (byte)'k', 0, (byte)'v', (byte)'a', (byte)'l'];

        Assert.Throws<InvalidDataException>(() => BinaryVdf.Read(data));
    }

    [Fact]
    public void Read_IntRunningPastEnd_Throws()
    {
        byte[] data = [0x02, (byte)'k', 0, 1, 2];

        Assert.Throws<InvalidDataException>(() => BinaryVdf.Read(data));
    }

    [Fact]
    public void Read_UnknownNodeType_Throws()
    {
        byte[] data = [0x05, (byte)'k', 0, 0x08];

        Assert.Throws<InvalidDataException>(() => BinaryVdf.Read(data));
    }

    [Fact]
    public void Write_UnsupportedValueType_Throws()
    {
        var root = new Dictionary<string, object> { ["bad"] = 1.0 };

        Assert.Throws<InvalidDataException>(() => BinaryVdf.Write(root));
    }
}
