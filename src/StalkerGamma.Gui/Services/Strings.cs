namespace StalkerGamma.Gui.Services;

/// <summary>Player-facing text used in more than one place, so it reads the same everywhere.</summary>
public static class Strings
{
    public const string NoActiveProfile = "No active profile. Create one in Settings first.";

    public const string FinishRunningOperation = "Finish or cancel the running operation first.";

    public const string AutoRetryTip =
        "After a network error, waits and carries on from where it stopped, up to three times.";

    public const string RepoMirrorTip =
        "Downloads GAMMA's repositories from a faster mirror when they aren't on disk yet, and from GitHub if the mirror fails. Repositories you already have are updated from GitHub.";

    public const string SettingsReadOnly =
        "Settings can't be saved because settings.json couldn't be read. Fix its permissions and restart the app.";
}
