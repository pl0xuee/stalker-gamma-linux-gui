using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using StalkerGamma.Gui.Models;

namespace StalkerGamma.Gui.Services;

/// <summary>
/// Loads and saves gui-settings.json (GUI-only preferences). A missing, corrupt or unreadable
/// file never stops the app: it starts with defaults and logs why. Saved atomically with mode
/// 0600 since the file can hold a ModDB cookie.
/// </summary>
public sealed class GuiSettingsService
{
    private const UnixFileMode PrivateFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    public GuiSettingsService(LogService log)
        : this(log, AppPaths.GuiSettingsPath) { }

    internal GuiSettingsService(LogService log, string path)
    {
        _log = log;
        FilePath = path;
        Current = Load(path, log);
    }

    public string FilePath { get; }

    public GuiSettings Current { get; private set; }

    /// <summary>Raised after every successful save.</summary>
    public event Action? Changed;

    public async Task SaveAsync()
    {
        await _saveLock.WaitAsync();
        try
        {
            // Inside the lock, so overlapping saves can't land an older snapshot last.
            var json = Serialize();
            EnsureDirectory();
            await AtomicFile.WriteAllTextAsync(FilePath, json, PrivateFile);
        }
        finally
        {
            _saveLock.Release();
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// One-time move of the Cloudflare helper server address out of the CLI's settings.json,
    /// where older GUI builds kept it. Returns true when the address was moved and settings.json
    /// needs saving; false when there was nothing to move or gui-settings.json couldn't be written
    /// (the address then stays in settings.json and is still used).
    /// </summary>
    public bool MigrateFromCliSettings(CliSettings cli)
    {
        if (cli.StalkerGammaServerUrl is not { } legacy)
        {
            return false;
        }
        if (string.IsNullOrWhiteSpace(Current.StalkerGammaServerUrl) && !string.IsNullOrWhiteSpace(legacy))
        {
            Current.StalkerGammaServerUrl = legacy.Trim();
            // Synchronous: runs once at startup, before any operation reads the address.
            _saveLock.Wait();
            try
            {
                EnsureDirectory();
                AtomicFile.WriteAllText(FilePath, Serialize(), PrivateFile);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _log.Append($"Couldn't write gui-settings.json ({e.Message}); the download server address stays in settings.json for now");
                return false;
            }
            finally
            {
                _saveLock.Release();
            }
            _log.Append("Moved the download server address from settings.json to gui-settings.json");
        }
        cli.StalkerGammaServerUrl = null;
        return true;
    }

    private string Serialize() => JsonSerializer.Serialize(Current, GuiSettingsCtx.Default.GuiSettings);

    private void EnsureDirectory()
    {
        var dir = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }
    }

    private static GuiSettings Load(string path, LogService log)
    {
        try
        {
            if (!File.Exists(path))
            {
                return new GuiSettings();
            }
            var loaded =
                JsonSerializer.Deserialize(File.ReadAllText(path), GuiSettingsCtx.Default.GuiSettings)
                ?? new GuiSettings();
            // Hand-edited nulls must not break callers that index into these.
            loaded.Window ??= new WindowPlacement();
            loaded.Steam ??= [];
            return loaded;
        }
        catch (JsonException e)
        {
            var backup = $"{path}.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}";
            try
            {
                File.Copy(path, backup, overwrite: true);
                log.Append($"gui-settings.json was damaged ({e.Message}); kept a copy at {backup} and started with defaults");
            }
            catch (Exception copyError) when (copyError is IOException or UnauthorizedAccessException)
            {
                log.Append($"gui-settings.json was damaged ({e.Message}); started with defaults");
            }
            return new GuiSettings();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.Append($"Couldn't read gui-settings.json ({e.Message}); started with defaults");
            return new GuiSettings();
        }
    }

    private readonly LogService _log;
    private readonly SemaphoreSlim _saveLock = new(1, 1);
}
