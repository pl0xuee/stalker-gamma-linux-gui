using StalkerGamma.Gui.Utilities;

namespace StalkerGamma.Gui.Tests.Foundation;

public class GammaLayoutTests
{
    [Fact]
    public void Paths_AreUnderTheGammaFolder()
    {
        var layout = new GammaLayout("/games/gamma");

        Assert.Equal("/games/gamma/profiles", layout.ProfilesDir);
        Assert.Equal("/games/gamma/profiles/G.A.M.M.A", layout.ProfileDir("G.A.M.M.A"));
        Assert.Equal("/games/gamma/profiles/G.A.M.M.A/modlist.txt", layout.ModListPath("G.A.M.M.A"));
        Assert.Equal("/games/gamma/mods", layout.ModsDir);
        Assert.Equal("/games/gamma/ModOrganizer.exe", layout.Mo2Exe);
        Assert.Equal("/games/gamma/ModOrganizer.ini", layout.ModOrganizerIni);
        Assert.Equal("/games/gamma/downloads", layout.DownloadsDir);
        Assert.Equal("/games/gamma/overwrite", layout.OverwriteDir);
    }
}
