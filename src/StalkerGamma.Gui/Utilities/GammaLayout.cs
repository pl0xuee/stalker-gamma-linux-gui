using System.IO;

namespace StalkerGamma.Gui.Utilities;

/// <summary>Where things live inside a GAMMA (MO2) folder, so paths aren't rebuilt by hand.</summary>
public sealed record GammaLayout(string Gamma)
{
    public string ProfilesDir => Path.Join(Gamma, "profiles");

    public string ProfileDir(string mo2Profile) => Path.Join(ProfilesDir, mo2Profile);

    public string ModListPath(string mo2Profile) => Path.Join(ProfileDir(mo2Profile), "modlist.txt");

    public string ModsDir => Path.Join(Gamma, "mods");

    public string Mo2Exe => Path.Join(Gamma, "ModOrganizer.exe");

    public string ModOrganizerIni => Path.Join(Gamma, Utilities.ModOrganizerIni.FileName);

    public string DownloadsDir => Path.Join(Gamma, "downloads");

    public string OverwriteDir => Path.Join(Gamma, "overwrite");
}
