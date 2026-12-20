using System;

namespace StalkerGamma.Gui.Services.Steam;

/// <summary>Whether this app runs under Steam, where restarting Steam would close the app with it.</summary>
public static class SteamSession
{
    public const string StartedBySteamMessage =
        "This app was started from Steam. Start it from Desktop Mode or your app menu so it can restart Steam.";

    public static bool StartedBySteam() => StartedBySteam(Environment.GetEnvironmentVariable);

    /// <summary>
    /// Steam sets SteamAppId/SteamGameId for anything it launches (including non-Steam
    /// shortcuts) and STEAM_COMPAT_APP_ID under Proton; Gaming Mode runs inside gamescope.
    /// </summary>
    public static bool StartedBySteam(Func<string, string?> getenv) =>
        Set(getenv("SteamAppId"))
        || Set(getenv("SteamGameId"))
        || Set(getenv("STEAM_COMPAT_APP_ID"))
        || Set(getenv("GAMESCOPE_WAYLAND_DISPLAY"))
        || string.Equals(getenv("XDG_CURRENT_DESKTOP"), "gamescope", StringComparison.OrdinalIgnoreCase);

    private static bool Set(string? value) => !string.IsNullOrEmpty(value) && value != "0";
}
