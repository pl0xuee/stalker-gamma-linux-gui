using System;
using System.IO;

namespace StalkerGamma.Gui.Services.Desktop;

/// <summary>Paths as the player reads them: the home folder shown as ~.</summary>
public static class DisplayPath
{
    public static string Home =>
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile, Environment.SpecialFolderOption.DoNotVerify);

    public static string Tilde(string path) => Tilde(path, Home);

    public static string Tilde(string path, string home)
    {
        if (string.IsNullOrEmpty(home) || home == "/")
        {
            return path;
        }
        var trimmedHome = Path.TrimEndingDirectorySeparator(home);
        if (path == trimmedHome)
        {
            return "~";
        }
        return path.StartsWith(trimmedHome + "/", StringComparison.Ordinal)
            ? "~" + path[trimmedHome.Length..]
            : path;
    }
}
