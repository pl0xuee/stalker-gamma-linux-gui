using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace StalkerGamma.Gui.Models;

/// <summary>
/// Vendored from stalker-gamma-cli/Models/CliSettings.cs — same JSON shape and path
/// (~/.config/stalker-gamma/settings.json) so the CLI and GUI stay interchangeable.
/// </summary>
public class CliSettings
{
    [JsonIgnore]
    public CliProfile? ActiveProfile => Profiles.FirstOrDefault(x => x.Active);

    public List<CliProfile> Profiles { get; set; } = [];

    /// <summary>
    /// GUI-only (the CLI takes this as a flag): base URL of a stalker-gamma-cli-server instance
    /// used to get past ModDB's Cloudflare challenge. Unknown to older CLIs, which ignore it.
    /// </summary>
    public string? StalkerGammaServerUrl { get; set; }

    public async Task<string?> SaveAsync()
    {
        if (!Directory.Exists(AppDataPath))
        {
            Directory.CreateDirectory(AppDataPath);
        }
        await Services.AtomicFile.WriteAllTextAsync(
            SettingsPath,
            JsonSerializer.Serialize(this, CliSettingsCtx.Default.CliSettings)
        );
        return ActiveProfile?.ProfileName;
    }

    public static CliSettings Load()
    {
        if (!File.Exists(SettingsPath))
        {
            return new CliSettings();
        }
        try
        {
            var settings =
                JsonSerializer.Deserialize(
                    File.ReadAllText(SettingsPath),
                    CliSettingsCtx.Default.CliSettings
                ) ?? new CliSettings();
            // "Profiles": null (or null entries) would NRE in ActiveProfile.
            settings.Profiles ??= [];
            settings.Profiles.RemoveAll(p => p is null);
            return settings;
        }
        catch (JsonException)
        {
            // A corrupt settings.json must not brick the app; keep the broken file for
            // inspection and start fresh in memory (only persisted if the user saves).
            try
            {
                File.Copy(SettingsPath, SettingsPath + ".corrupt", true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // best effort
            }
            return new CliSettings();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // e.g. root-owned after a `sudo` CLI run. Start fresh in memory rather than
            // crash on launch; saving will surface the permission problem.
            return new CliSettings();
        }
    }

    public static readonly string AppDataPath = Path.Join(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "stalker-gamma"
    );

    public static string SettingsPath => Path.Join(AppDataPath, "settings.json");
}

[JsonSerializable(typeof(CliSettings))]
[JsonSourceGenerationOptions(WriteIndented = true)]
public partial class CliSettingsCtx : JsonSerializerContext;
