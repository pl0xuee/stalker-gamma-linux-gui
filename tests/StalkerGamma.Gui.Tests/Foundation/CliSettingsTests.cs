using System.Runtime.Versioning;
using System.Text.Json;
using StalkerGamma.Gui.Models;

namespace StalkerGamma.Gui.Tests.Foundation;

public sealed class CliSettingsTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    /// <summary>Exactly what stalker-gamma-cli 1.52.0 writes for one profile.</summary>
    private const string CliGolden = """
        {
          "Profiles": [
            {
              "Active": true,
              "ProfileName": "Gamma",
              "Anomaly": "/home/stalker/Games/GAMMA/anomaly",
              "Gamma": "/home/stalker/Games/GAMMA/gamma",
              "Cache": "/home/stalker/Games/GAMMA/cache",
              "Mo2Profile": "G.A.M.M.A",
              "DownloadThreads": 4,
              "ModPackMakerUrl": "https://stalker-gamma.com/api/client/v1/mods/list",
              "ModListUrl": "https://raw.githubusercontent.com/Grokitach/Stalker_GAMMA/refs/heads/main/G.A.M.M.A/modpack_data/modlist.txt",
              "GammaSetupRepoUrl": "https://github.com/Grokitach/gamma_setup",
              "GammaSetupRepoBranch": "main",
              "StalkerGammaRepoUrl": "https://github.com/Grokitach/Stalker_GAMMA",
              "StalkerGammaRepoBranch": "main",
              "GammaLargeFilesRepoUrl": "https://github.com/Grokitach/gamma_large_files_v2",
              "GammaLargeFilesRepoBranch": "main",
              "TeivazAnomalyGunslingerRepoUrl": "https://github.com/Grokitach/teivaz_anomaly_gunslinger",
              "TeivazAnomalyGunslingerRepoBranch": "main",
              "PythonApiUrl": "http://localhost:8000"
            },
            {
              "Active": false,
              "ProfileName": "Testing",
              "Anomaly": "/mnt/fast/anomaly",
              "Gamma": "/mnt/fast/gamma",
              "Cache": "/mnt/fast/cache",
              "Mo2Profile": "My Profile",
              "DownloadThreads": 2,
              "ModPackMakerUrl": "https://stalker-gamma.com/api/client/v1/mods/list",
              "ModListUrl": "https://raw.githubusercontent.com/Grokitach/Stalker_GAMMA/refs/heads/dev/G.A.M.M.A/modpack_data/modlist.txt",
              "GammaSetupRepoUrl": "https://github.com/Grokitach/gamma_setup",
              "GammaSetupRepoBranch": "dev",
              "StalkerGammaRepoUrl": "https://github.com/Grokitach/Stalker_GAMMA",
              "StalkerGammaRepoBranch": "dev",
              "GammaLargeFilesRepoUrl": "https://github.com/Grokitach/gamma_large_files_v2",
              "GammaLargeFilesRepoBranch": "main",
              "TeivazAnomalyGunslingerRepoUrl": "https://github.com/Grokitach/teivaz_anomaly_gunslinger",
              "TeivazAnomalyGunslingerRepoBranch": "main",
              "PythonApiUrl": "http://localhost:8000"
            }
          ]
        }
        """;

    /// <summary>
    /// The 18 profile keys of stalker-gamma-cli 1.52.0's CliProfile, in declaration order. The
    /// foundation plan says 19; upstream has 18 and this list is taken from upstream.
    /// </summary>
    private static readonly string[] CliProfileKeys =
    [
        "Active",
        "ProfileName",
        "Anomaly",
        "Gamma",
        "Cache",
        "Mo2Profile",
        "DownloadThreads",
        "ModPackMakerUrl",
        "ModListUrl",
        "GammaSetupRepoUrl",
        "GammaSetupRepoBranch",
        "StalkerGammaRepoUrl",
        "StalkerGammaRepoBranch",
        "GammaLargeFilesRepoUrl",
        "GammaLargeFilesRepoBranch",
        "TeivazAnomalyGunslingerRepoUrl",
        "TeivazAnomalyGunslingerRepoBranch",
        "PythonApiUrl",
    ];

    [Fact]
    public async Task CliWrittenFile_RoundTripsByteForByte()
    {
        var path = _dir.WriteFile("settings.json", CliGolden);
        var before = await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken);

        var loaded = CliSettings.Load(path);
        await loaded.Settings.SaveAsync(path);

        Assert.Equal(SettingsLoadStatus.Ok, loaded.Status);
        Assert.Equal(before, await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Serialized_ProfileKeys_AreExactlyTheClisInOrder()
    {
        var settings = new CliSettings { Profiles = [new CliProfile()] };

        using var doc = JsonDocument.Parse(CliSettings.Serialize(settings));

        Assert.Equal(["Profiles"], doc.RootElement.EnumerateObject().Select(p => p.Name));
        var profile = doc.RootElement.GetProperty("Profiles")[0];
        Assert.Equal(CliProfileKeys, profile.EnumerateObject().Select(p => p.Name));
    }

    [Fact]
    public async Task UnknownKeys_FromANewerCli_SurviveASave()
    {
        var path = _dir.WriteFile(
            "settings.json",
            """
            {
              "FutureFlag": { "Nested": [1, 2] },
              "Profiles": [ { "ProfileName": "Gamma", "FutureFlag": "keep me" } ]
            }
            """
        );

        await CliSettings.Load(path).Settings.SaveAsync(path);

        using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken));
        Assert.Equal(2, doc.RootElement.GetProperty("FutureFlag").GetProperty("Nested")[1].GetInt32());
        Assert.Equal(
            "keep me",
            doc.RootElement.GetProperty("Profiles")[0].GetProperty("FutureFlag").GetString()
        );
    }

    [Theory]
    [InlineData("""{ "Profiles": null }""")]
    [InlineData("""{ "Profiles": [null] }""")]
    [InlineData("{}")]
    public void NullProfiles_LoadAsAnEmptyList(string json)
    {
        var result = CliSettings.Load(_dir.WriteFile("settings.json", json));

        Assert.Equal(SettingsLoadStatus.Ok, result.Status);
        Assert.Empty(result.Settings.Profiles);
        Assert.Null(result.Settings.ActiveProfile);
    }

    [Fact]
    public void MissingFile_IsReportedAsMissing()
    {
        var result = CliSettings.Load(_dir.Join("settings.json"));

        Assert.Equal(SettingsLoadStatus.Missing, result.Status);
        Assert.Empty(result.Settings.Profiles);
        Assert.False(result.Settings.IsReadOnly);
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("null")]
    public void CorruptFile_IsBackedUpAndStartsEmpty(string contents)
    {
        var path = _dir.WriteFile("settings.json", contents);

        var result = CliSettings.Load(path);

        Assert.Equal(SettingsLoadStatus.Corrupt, result.Status);
        Assert.Empty(result.Settings.Profiles);
        Assert.NotNull(result.BackupPath);
        Assert.StartsWith(path + ".corrupt-", result.BackupPath);
        Assert.Equal(contents, File.ReadAllText(result.BackupPath));
        Assert.Equal(contents, File.ReadAllText(path));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task UnreadableFile_IsReadOnlyAndRefusesToSave()
    {
        var path = _dir.WriteFile("settings.json", CliGolden);
        File.SetUnixFileMode(path, UnixFileMode.None);
        try
        {
            var result = CliSettings.Load(path);
            if (result.Status == SettingsLoadStatus.Ok)
            {
                // Running as root: permissions don't stop reading, nothing to test.
                return;
            }

            Assert.Equal(SettingsLoadStatus.Unreadable, result.Status);
            Assert.True(result.Settings.IsReadOnly);
            await Assert.ThrowsAsync<SettingsReadOnlyException>(() => result.Settings.SaveAsync(path));
        }
        finally
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        Assert.Equal(CliGolden, await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-5, 1)]
    [InlineData(7, 7)]
    [InlineData(64, 20)]
    public void DownloadThreads_AreClampedOnLoad(int stored, int expected)
    {
        var path = _dir.WriteFile(
            "settings.json",
            $$"""{ "Profiles": [ { "Active": true, "DownloadThreads": {{stored}} } ] }"""
        );

        Assert.Equal(expected, CliSettings.Load(path).Settings.ActiveProfile!.DownloadThreads);
    }

    [Fact]
    public async Task LegacyServerUrl_IsReadButNotWrittenOnceCleared()
    {
        var path = _dir.WriteFile(
            "settings.json",
            """{ "Profiles": [], "StalkerGammaServerUrl": "http://server:8080" }"""
        );

        var settings = CliSettings.Load(path).Settings;
        Assert.Equal("http://server:8080", settings.StalkerGammaServerUrl);
        settings.StalkerGammaServerUrl = null;
        await settings.SaveAsync(path);

        Assert.DoesNotContain(
            "StalkerGammaServerUrl",
            await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken)
        );
    }
}
