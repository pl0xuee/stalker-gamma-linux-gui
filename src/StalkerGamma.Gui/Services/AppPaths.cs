using System;
using System.IO;

namespace StalkerGamma.Gui.Services;

/// <summary>
/// Where the app keeps its files: the CLI-shared settings.json, the GUI-only gui-settings.json
/// and the log. Always absolute, so a relative or empty XDG_CONFIG_HOME can never make the app
/// write a stray ./stalker-gamma folder into whatever directory it was started from.
/// </summary>
public static class AppPaths
{
    /// <summary>Overrides the config folder (used by tests and portable setups).</summary>
    public const string ConfigDirVariable = "STALKER_GAMMA_APPDATA";

    private static readonly Lazy<string> ConfigDirLazy = new(() =>
        ResolveConfigDir(
            Environment.GetEnvironmentVariable,
            Environment.GetFolderPath(
                Environment.SpecialFolder.ApplicationData,
                Environment.SpecialFolderOption.DoNotVerify
            ),
            TryCreate
        )
    );

    /// <summary>~/.config/stalker-gamma, created on first use.</summary>
    public static string ConfigDir => ConfigDirLazy.Value;

    public static string SettingsPath => Path.Join(ConfigDir, "settings.json");

    public static string GuiSettingsPath => Path.Join(ConfigDir, "gui-settings.json");

    public static string LogsDir => Path.Join(ConfigDir, "logs");

    public static string LogFilePath => Path.Join(LogsDir, "stalker-gamma-gui.log");

    /// <summary>
    /// Picks the first usable candidate: the override variable, the platform's application data
    /// folder, $HOME/.config, then the temp folder. Relative candidates are rejected rather than
    /// resolved against the working directory.
    /// </summary>
    internal static string ResolveConfigDir(
        Func<string, string?> getEnv,
        string? appData,
        Func<string, bool> tryCreate
    )
    {
        var overridden = getEnv(ConfigDirVariable);
        if (!string.IsNullOrWhiteSpace(overridden))
        {
            var full = Path.GetFullPath(overridden);
            if (tryCreate(full))
            {
                return full;
            }
        }
        foreach (var root in new[] { appData, ConfigUnderHome(getEnv("HOME")) })
        {
            if (string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root))
            {
                continue;
            }
            var candidate = Path.Join(root, "stalker-gamma");
            if (tryCreate(candidate))
            {
                return candidate;
            }
        }
        var fallback = Path.Join(Path.GetTempPath(), "stalker-gamma");
        tryCreate(fallback);
        return Path.GetFullPath(fallback);
    }

    private static string? ConfigUnderHome(string? home) =>
        string.IsNullOrWhiteSpace(home) ? null : Path.Join(home, ".config");

    private static bool TryCreate(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
    }
}
