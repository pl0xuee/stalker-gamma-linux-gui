using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace StalkerGamma.Gui.Models;

/// <summary>
/// Vendored from stalker-gamma-cli/Models/CliProfile.cs. Field names and JSON shape must stay
/// identical so ~/.config/stalker-gamma/settings.json remains interchangeable with the CLI.
/// Observable on top of that shape so the profile list, the Install page's target paths and the
/// unsaved-changes indicator track edits made in the Settings editors (ObservableObject adds no
/// public properties, so the serialized JSON is unchanged).
/// </summary>
public partial class CliProfile : ObservableObject
{
    [ObservableProperty]
    public partial bool Active { get; set; }

    [ObservableProperty]
    public partial string ProfileName { get; set; } = "Gamma";

    [ObservableProperty]
    public partial string Anomaly { get; set; } = Path.Join("gamma", "anomaly");

    [ObservableProperty]
    public partial string Gamma { get; set; } = Path.Join("gamma", "gamma");

    [ObservableProperty]
    public partial string Cache { get; set; } = Path.Join("gamma", "cache");

    [ObservableProperty]
    public partial string Mo2Profile { get; set; } = "G.A.M.M.A";

    [ObservableProperty]
    public partial int DownloadThreads { get; set; } = 2;

    [ObservableProperty]
    public partial string ModPackMakerUrl { get; set; } =
        "https://stalker-gamma.com/api/client/v1/mods/list";

    [ObservableProperty]
    public partial string ModListUrl { get; set; } =
        "https://raw.githubusercontent.com/Grokitach/Stalker_GAMMA/refs/heads/main/G.A.M.M.A/modpack_data/modlist.txt";

    [ObservableProperty]
    public partial string GammaSetupRepoUrl { get; set; } =
        "https://github.com/Grokitach/gamma_setup";

    [ObservableProperty]
    public partial string GammaSetupRepoBranch { get; set; } = "main";

    [ObservableProperty]
    public partial string StalkerGammaRepoUrl { get; set; } =
        "https://github.com/Grokitach/Stalker_GAMMA";

    [ObservableProperty]
    public partial string StalkerGammaRepoBranch { get; set; } = "main";

    [ObservableProperty]
    public partial string GammaLargeFilesRepoUrl { get; set; } =
        "https://github.com/Grokitach/gamma_large_files_v2";

    [ObservableProperty]
    public partial string GammaLargeFilesRepoBranch { get; set; } = "main";

    [ObservableProperty]
    public partial string TeivazAnomalyGunslingerRepoUrl { get; set; } =
        "https://github.com/Grokitach/teivaz_anomaly_gunslinger";

    [ObservableProperty]
    public partial string TeivazAnomalyGunslingerRepoBranch { get; set; } = "main";

    [ObservableProperty]
    public partial string PythonApiUrl { get; set; } = "http://localhost:8000";

    public const int MinDownloadThreads = 1;
    public const int MaxDownloadThreads = 20;

    /// <summary>Keys written by a newer CLI, kept so saving from the GUI doesn't drop them.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }

    public static int ClampDownloadThreads(int threads) =>
        Math.Clamp(threads, MinDownloadThreads, MaxDownloadThreads);

    public CliProfile Clone()
    {
        var copy = new CliProfile();
        copy.CopyFrom(this);
        return copy;
    }

    /// <summary>Copies every saved field, including keys this version doesn't know.</summary>
    public void CopyFrom(CliProfile other)
    {
        Active = other.Active;
        ProfileName = other.ProfileName;
        Anomaly = other.Anomaly;
        Gamma = other.Gamma;
        Cache = other.Cache;
        Mo2Profile = other.Mo2Profile;
        DownloadThreads = other.DownloadThreads;
        ModPackMakerUrl = other.ModPackMakerUrl;
        ModListUrl = other.ModListUrl;
        GammaSetupRepoUrl = other.GammaSetupRepoUrl;
        GammaSetupRepoBranch = other.GammaSetupRepoBranch;
        StalkerGammaRepoUrl = other.StalkerGammaRepoUrl;
        StalkerGammaRepoBranch = other.StalkerGammaRepoBranch;
        GammaLargeFilesRepoUrl = other.GammaLargeFilesRepoUrl;
        GammaLargeFilesRepoBranch = other.GammaLargeFilesRepoBranch;
        TeivazAnomalyGunslingerRepoUrl = other.TeivazAnomalyGunslingerRepoUrl;
        TeivazAnomalyGunslingerRepoBranch = other.TeivazAnomalyGunslingerRepoBranch;
        PythonApiUrl = other.PythonApiUrl;
        ExtensionData = other.ExtensionData is null
            ? null
            : other.ExtensionData.ToDictionary(kv => kv.Key, kv => kv.Value.Clone());
    }

    /// <summary>
    /// Labels ("Anomaly", "GAMMA", "Cache") of the folders that are empty or relative. Relative
    /// paths resolve against the app's arbitrary launch folder, and a CLI-written settings.json
    /// can still carry relative defaults like "gamma/anomaly".
    /// </summary>
    public IReadOnlyList<string> InvalidPathFields() =>
        new[] { ("Anomaly", Anomaly), ("GAMMA", Gamma), ("Cache", Cache) }
            .Where(x => string.IsNullOrWhiteSpace(x.Item2) || !Path.IsPathRooted(x.Item2))
            .Select(x => x.Item1)
            .ToList();

    /// <summary>
    /// Whether a name is safe to use as an MO2 profile folder: not empty, no path separators,
    /// no "." or "..", and no control characters.
    /// </summary>
    public static bool IsValidMo2ProfileName(string? name) =>
        !string.IsNullOrWhiteSpace(name)
        && name != "."
        && !name.Contains("..", StringComparison.Ordinal)
        && name.IndexOfAny(['/', '\\']) < 0
        && !name.Any(char.IsControl);
}
