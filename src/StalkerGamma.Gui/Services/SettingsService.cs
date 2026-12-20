using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using LibCurlImpersonate;
using Stalker.Gamma.Models;
using StalkerGamma.Gui.Models;

namespace StalkerGamma.Gui.Services;

/// <summary>
/// Owns the CLI-compatible settings.json and copies the active profile into the engine's
/// StalkerGammaSettings singleton before each operation (the engine never reads settings.json).
/// </summary>
public class SettingsService
{
    /// <summary>Same variables the CLI reads, so a session set up for the CLI works here too.</summary>
    public const string CookieEnvVar = "STALKER_GAMMA_CF_COOKIE";

    public const string UserAgentEnvVar = "STALKER_GAMMA_USER_AGENT";

    public SettingsService(
        StalkerGammaSettings stalkerGammaSettings,
        GuiSettingsService guiSettings,
        LogService log
    )
        : this(stalkerGammaSettings, guiSettings, log, AppPaths.SettingsPath, Environment.GetEnvironmentVariable) { }

    internal SettingsService(
        StalkerGammaSettings stalkerGammaSettings,
        GuiSettingsService guiSettings,
        LogService log,
        string settingsPath,
        Func<string, string?> getEnv
    )
    {
        _engine = stalkerGammaSettings;
        _gui = guiSettings;
        _log = log;
        _getEnv = getEnv;
        SettingsPath = settingsPath;
        Settings = Load();
    }

    /// <summary>~/Games/GAMMA: where new profiles put Anomaly, GAMMA and the download cache.</summary>
    public static string DefaultInstallRoot =>
        Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Games", "GAMMA");

    public string SettingsPath { get; }

    public CliSettings Settings { get; private set; }

    public CliProfile? ActiveProfile => Settings.ActiveProfile;

    /// <summary>How the last load went; Corrupt and Unreadable are shown to the player as alerts.</summary>
    public SettingsLoadStatus LoadStatus { get; private set; }

    /// <summary>Where a corrupt settings.json was copied to, when it was.</summary>
    public string? CorruptBackupPath { get; private set; }

    /// <summary>True when settings.json couldn't be read; saving then throws SettingsReadOnlyException.</summary>
    public bool IsReadOnly => Settings.IsReadOnly;

    /// <summary>Raised when a different profile becomes active, or the active one is edited or reloaded.</summary>
    public event Action? ActiveProfileChanged;

    /// <summary>Raised after settings.json was written.</summary>
    public event Action? Saved;

    /// <exception cref="SettingsReadOnlyException">The file couldn't be read at startup.</exception>
    public async Task SaveAsync()
    {
        await Settings.SaveAsync(SettingsPath);
        Saved?.Invoke();
    }

    public void Reload()
    {
        Settings = Load();
        ActiveProfileChanged?.Invoke();
    }

    /// <summary>Marks <paramref name="profile"/> as the only active profile (not saved).</summary>
    public void SetActive(CliProfile profile)
    {
        foreach (var p in Settings.Profiles)
        {
            p.Active = ReferenceEquals(p, profile);
        }
        ActiveProfileChanged?.Invoke();
    }

    /// <summary>
    /// Adds a profile with absolute folders under <paramref name="root"/> (anomaly, gamma, cache)
    /// and a name no other profile uses (Gamma, Gamma1, ...). Not saved. Relative defaults would
    /// resolve against the app's launch folder and scatter a 40 GB install wherever it started.
    /// </summary>
    public CliProfile CreateDefaultProfile(string root, bool makeActive)
    {
        var fullRoot = Path.GetFullPath(root);
        var profile = new CliProfile
        {
            ProfileName = UniqueProfileName("Gamma"),
            Anomaly = Path.Join(fullRoot, "anomaly"),
            Gamma = Path.Join(fullRoot, "gamma"),
            Cache = Path.Join(fullRoot, "cache"),
        };
        Settings.Profiles.Add(profile);
        if (makeActive || Settings.Profiles.Count == 1)
        {
            SetActive(profile);
        }
        return profile;
    }

    /// <summary>Copies an edited copy back into the stored profile (not saved).</summary>
    public void ReplaceProfile(CliProfile target, CliProfile edited)
    {
        var wasActive = target.Active;
        target.CopyFrom(edited);
        if (wasActive || target.Active)
        {
            ActiveProfileChanged?.Invoke();
        }
    }

    public string UniqueProfileName(string baseName)
    {
        var name = baseName;
        var i = 1;
        while (Settings.Profiles.Any(p => p.ProfileName == name))
        {
            name = $"{baseName}{i++}";
        }
        return name;
    }

    /// <summary>
    /// Mirror of the CLI's FullInstallCmd.InitializeSettings, plus the GUI-only network settings
    /// from gui-settings.json. Mirrors are opt-in per run and never carry over from a previous one.
    /// </summary>
    public void ApplyActiveProfileToEngine(
        int? downloadThreadsOverride,
        bool useAnomalyMirror = false,
        bool useGitRepoMirror = false
    )
    {
        var p = ActiveProfile;
        if (p is null)
        {
            return;
        }
        _engine.DownloadThreads = CliProfile.ClampDownloadThreads(
            downloadThreadsOverride ?? p.DownloadThreads
        );
        _engine.ModpackMakerList = p.ModPackMakerUrl;
        _engine.ModListUrl = p.ModListUrl;
        _engine.GammaSetupRepo = p.GammaSetupRepoUrl;
        _engine.GammaSetupRepoBranch = p.GammaSetupRepoBranch;
        _engine.StalkerGammaRepo = p.StalkerGammaRepoUrl;
        _engine.StalkerGammaRepoBranch = p.StalkerGammaRepoBranch;
        _engine.GammaLargeFilesRepo = p.GammaLargeFilesRepoUrl;
        _engine.GammaLargeFilesRepoBranch = p.GammaLargeFilesRepoBranch;
        _engine.TeivazAnomalyGunslingerRepo = p.TeivazAnomalyGunslingerRepoUrl;
        _engine.TeivazAnomalyGunslingerRepoBranch = p.TeivazAnomalyGunslingerRepoBranch;
        _engine.StalkerGammaServerUrl = NullIfBlank(
            _gui.Current.StalkerGammaServerUrl ?? Settings.StalkerGammaServerUrl
        );
        _engine.ModDbBrowserSession = ResolveBrowserSession(_engine.StalkerGammaServerUrl is not null);
        _engine.UseAnomalyMirror = useAnomalyMirror;
        _engine.UseGitRepoMirror = useGitRepoMirror;
    }

    /// <summary>
    /// The ModDB browser session from gui-settings.json, else from the CLI's environment
    /// variables. Never logs the cookie: it lets anyone past Cloudflare as the player.
    /// </summary>
    private BrowserSession? ResolveBrowserSession(bool usingServer)
    {
        var cookie = NullIfBlank(_gui.Current.ModDbCookie);
        var userAgent = NullIfBlank(_gui.Current.ModDbUserAgent);
        if (cookie is null || userAgent is null)
        {
            cookie = NullIfBlank(_getEnv(CookieEnvVar));
            userAgent = NullIfBlank(_getEnv(UserAgentEnvVar));
        }
        if (cookie is null || userAgent is null)
        {
            return null;
        }
        if (usingServer)
        {
            // The server fetches ModDB pages with its own browser; the two can't be combined.
            _log.Append("A download server is set, so the saved ModDB browser session isn't used");
            return null;
        }
        try
        {
            var session = BrowserSession.FromBrowser(userAgent, cookie);
            foreach (var warning in session.Warnings)
            {
                _log.Append($"ModDB browser session: {warning}");
            }
            return session;
        }
        catch (ArgumentException e)
        {
            _log.Append($"The saved ModDB browser session can't be used: {e.Message}");
            return null;
        }
    }

    private CliSettings Load()
    {
        var result = CliSettings.Load(SettingsPath);
        LoadStatus = result.Status;
        CorruptBackupPath = result.BackupPath;
        switch (result.Status)
        {
            case SettingsLoadStatus.Corrupt:
                _log.Append(
                    result.BackupPath is null
                        ? $"settings.json is damaged ({result.Error?.Message}); started with no profiles"
                        : $"settings.json is damaged ({result.Error?.Message}); kept a copy at {result.BackupPath} and started with no profiles"
                );
                break;
            case SettingsLoadStatus.Unreadable:
                _log.Append(
                    $"Couldn't read {SettingsPath} ({result.Error?.Message}); saving settings is turned off until that's fixed"
                );
                break;
        }
        var settings = result.Settings;
        if (_gui.MigrateFromCliSettings(settings) && !settings.IsReadOnly)
        {
            try
            {
                settings.Save(SettingsPath);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _log.Append($"Couldn't update {SettingsPath}: {e.Message}");
            }
        }
        return settings;
    }

    private static string? NullIfBlank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private readonly StalkerGammaSettings _engine;
    private readonly GuiSettingsService _gui;
    private readonly LogService _log;
    private readonly Func<string, string?> _getEnv;
}
