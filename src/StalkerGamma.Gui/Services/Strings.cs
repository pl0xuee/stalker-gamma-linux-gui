namespace StalkerGamma.Gui.Services;

/// <summary>Player-facing text used in more than one place, so it reads the same everywhere.</summary>
public static class Strings
{
    public const string NoActiveProfile = "No active profile. Create one in Settings first.";

    public const string FinishRunningOperation = "Finish or cancel the running operation first.";

    public const string SeeLogForDetails = "Press Log at the bottom right for details.";

    public const string SettingsReadOnly =
        "Settings can't be saved because settings.json couldn't be read. Fix its permissions and restart the app.";
}
