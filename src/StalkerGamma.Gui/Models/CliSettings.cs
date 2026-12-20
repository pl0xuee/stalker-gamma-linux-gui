using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using StalkerGamma.Gui.Services;

namespace StalkerGamma.Gui.Models;

/// <summary>How reading settings.json went.</summary>
public enum SettingsLoadStatus
{
    /// <summary>Read and parsed.</summary>
    Ok,

    /// <summary>No file yet: first run.</summary>
    Missing,

    /// <summary>Not valid settings; a copy was kept and the app started with empty settings.</summary>
    Corrupt,

    /// <summary>Couldn't be read (usually owned by root); saving is disabled so it isn't clobbered.</summary>
    Unreadable,
}

/// <param name="BackupPath">Where a corrupt file was copied to, when the copy worked.</param>
public sealed record SettingsLoadResult(
    CliSettings Settings,
    SettingsLoadStatus Status,
    string? BackupPath,
    Exception? Error
);

/// <summary>Thrown by <see cref="CliSettings.SaveAsync()"/> when the file on disk couldn't be read.</summary>
public sealed class SettingsReadOnlyException(string path)
    : InvalidOperationException(
        $"{path} couldn't be read when the app started, so it isn't saved over. Fix its permissions and restart the app."
    );

/// <summary>
/// Vendored from stalker-gamma-cli/Models/CliSettings.cs — same JSON shape and path
/// (~/.config/stalker-gamma/settings.json) so the CLI and GUI stay interchangeable. Keys this
/// version doesn't know (written by a newer CLI) are kept in <see cref="ExtensionData"/> and
/// written back unchanged.
/// </summary>
public class CliSettings
{
    [JsonIgnore]
    public CliProfile? ActiveProfile => Profiles.FirstOrDefault(x => x.Active);

    public List<CliProfile> Profiles { get; set; } = [];

    /// <summary>
    /// Legacy: older GUI builds stored the Cloudflare helper server here. Read once and moved to
    /// gui-settings.json (see GuiSettingsService), after which it's null and no longer written.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? StalkerGammaServerUrl { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }

    /// <summary>True when the file couldn't be read at startup; saving then throws.</summary>
    [JsonIgnore]
    public bool IsReadOnly { get; private set; }

    public Task<string?> SaveAsync() => SaveAsync(AppPaths.SettingsPath);

    public async Task<string?> SaveAsync(string path)
    {
        PrepareSave(path);
        await AtomicFile.WriteAllTextAsync(path, Serialize(this));
        return ActiveProfile?.ProfileName;
    }

    /// <summary>Synchronous save, for startup code that runs before the UI exists.</summary>
    public void Save(string path)
    {
        PrepareSave(path);
        AtomicFile.WriteAllText(path, Serialize(this));
    }

    private void PrepareSave(string path)
    {
        if (IsReadOnly)
        {
            throw new SettingsReadOnlyException(path);
        }
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }
    }

    public static string Serialize(CliSettings settings) =>
        JsonSerializer.Serialize(settings, CliSettingsCtx.Default.CliSettings);

    public static SettingsLoadResult Load() => Load(AppPaths.SettingsPath);

    public static SettingsLoadResult Load(string path)
    {
        string text;
        try
        {
            if (!File.Exists(path))
            {
                return new SettingsLoadResult(new CliSettings(), SettingsLoadStatus.Missing, null, null);
            }
            text = File.ReadAllText(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // e.g. root-owned after a `sudo` CLI run. Start empty in memory, and refuse to save
            // so the user's real profiles aren't overwritten by an empty list.
            return new SettingsLoadResult(
                new CliSettings { IsReadOnly = true },
                SettingsLoadStatus.Unreadable,
                null,
                e
            );
        }
        try
        {
            var settings =
                JsonSerializer.Deserialize(text, CliSettingsCtx.Default.CliSettings)
                ?? throw new JsonException("The file contains null instead of settings.");
            // "Profiles": null (or null entries) would NRE in ActiveProfile.
            settings.Profiles ??= [];
            settings.Profiles.RemoveAll(p => p is null);
            foreach (var profile in settings.Profiles)
            {
                profile.DownloadThreads = CliProfile.ClampDownloadThreads(profile.DownloadThreads);
            }
            return new SettingsLoadResult(settings, SettingsLoadStatus.Ok, null, null);
        }
        catch (JsonException e)
        {
            // A corrupt settings.json must not brick the app; keep the broken file for
            // inspection and start fresh in memory (only persisted if the user saves).
            var backup = $"{path}.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}";
            try
            {
                File.Copy(path, backup, overwrite: true);
            }
            catch (Exception copyError) when (copyError is IOException or UnauthorizedAccessException)
            {
                backup = null;
            }
            return new SettingsLoadResult(new CliSettings(), SettingsLoadStatus.Corrupt, backup, e);
        }
    }
}

[JsonSerializable(typeof(CliSettings))]
[JsonSourceGenerationOptions(WriteIndented = true)]
public partial class CliSettingsCtx : JsonSerializerContext;
