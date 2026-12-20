using System.Runtime.CompilerServices;

namespace StalkerGamma.Gui.Tests;

/// <summary>
/// Points every per-user location the app reads (XDG dirs, HOME, the STALKER_GAMMA_APPDATA
/// override) at a fresh temp folder before any test code runs, so tests never read or write
/// the developer's real ~/.config/stalker-gamma, Steam install or Proton tools.
/// </summary>
internal static class TestEnvironment
{
    public static string Root { get; } =
        Path.Join(Path.GetTempPath(), "stalker-gamma-tests", "env-" + Guid.NewGuid().ToString("N"));

    public static string Home => Path.Join(Root, "home");

    public static string ConfigHome => Path.Join(Home, ".config");

    public static string AppDataDir => Path.Join(ConfigHome, "stalker-gamma");

    [ModuleInitializer]
    internal static void Initialize()
    {
        Environment.SetEnvironmentVariable("HOME", Home);
        // Created up front because Environment.GetFolderPath returns "" for a missing XDG dir.
        SetXdgDir("XDG_CONFIG_HOME", ConfigHome);
        SetXdgDir("XDG_DATA_HOME", Path.Join(Home, ".local", "share"));
        SetXdgDir("XDG_CACHE_HOME", Path.Join(Home, ".cache"));
        SetXdgDir("XDG_STATE_HOME", Path.Join(Home, ".local", "state"));
        Environment.SetEnvironmentVariable("STALKER_GAMMA_APPDATA", AppDataDir);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Cleanup();
    }

    private static void SetXdgDir(string variable, string path)
    {
        Directory.CreateDirectory(path);
        Environment.SetEnvironmentVariable(variable, path);
    }

    private static void Cleanup()
    {
        try
        {
            Directory.Delete(Root, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
