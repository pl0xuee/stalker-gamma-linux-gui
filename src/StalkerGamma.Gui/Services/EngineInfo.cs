namespace StalkerGamma.Gui.Services;

/// <summary>The stalker-gamma-cli release the vendored engine was synced from.</summary>
public static class EngineInfo
{
    public const string Version = "1.52.0";

    public const string Commit = "b8d08f11aeb4ad6122e0f2583265e3f880438444";

    public static string ShortCommit => Commit[..7];
}
