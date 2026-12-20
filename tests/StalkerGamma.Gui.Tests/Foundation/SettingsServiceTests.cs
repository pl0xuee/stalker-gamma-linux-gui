using Stalker.Gamma.Models;
using StalkerGamma.Gui.Models;
using StalkerGamma.Gui.Services;

namespace StalkerGamma.Gui.Tests.Foundation;

public sealed class SettingsServiceTests : IDisposable
{
    private const string FirefoxUserAgent =
        "Mozilla/5.0 (X11; Linux x86_64; rv:135.0) Gecko/20100101 Firefox/135.0";

    private readonly TempDir _dir = new();
    private readonly StalkerGammaSettings _engine = new();
    private readonly Dictionary<string, string?> _env = [];
    private readonly List<string> _logLines = [];
    private readonly LogService _log;
    private readonly GuiSettingsService _gui;

    public SettingsServiceTests()
    {
        _log = new LogService(_dir.Join("logs", "gui.log"));
        _log.LineAdded += _logLines.Add;
        _gui = new GuiSettingsService(_log, _dir.Join("gui-settings.json"));
    }

    public void Dispose() => _dir.Dispose();

    private string SettingsFile => _dir.Join("settings.json");

    private SettingsService Create() =>
        new(_engine, _gui, _log, SettingsFile, name => _env.GetValueOrDefault(name));

    [Fact]
    public void CreateDefaultProfile_UsesAbsoluteFoldersAndAUniqueName()
    {
        var service = Create();

        var first = service.CreateDefaultProfile("/games/GAMMA", makeActive: true);
        var second = service.CreateDefaultProfile("/games/GAMMA", makeActive: false);

        Assert.Equal("Gamma", first.ProfileName);
        Assert.Equal("Gamma1", second.ProfileName);
        Assert.Equal("/games/GAMMA/anomaly", first.Anomaly);
        Assert.Equal("/games/GAMMA/gamma", first.Gamma);
        Assert.Equal("/games/GAMMA/cache", first.Cache);
        Assert.Same(first, service.ActiveProfile);
        Assert.False(second.Active);
    }

    [Fact]
    public void CreateDefaultProfile_MakeActiveSwitchesTheActiveProfile()
    {
        var service = Create();
        var first = service.CreateDefaultProfile("/a", makeActive: true);
        var changes = 0;
        service.ActiveProfileChanged += () => changes++;

        var second = service.CreateDefaultProfile("/b", makeActive: true);

        Assert.False(first.Active);
        Assert.Same(second, service.ActiveProfile);
        Assert.Equal(1, changes);
    }

    [Fact]
    public void DefaultInstallRoot_IsGamesGammaInHome()
    {
        Assert.Equal(Path.Join(TestEnvironment.Home, "Games", "GAMMA"), SettingsService.DefaultInstallRoot);
    }

    [Fact]
    public void ReplaceProfile_CopiesTheEditAndAnnouncesActiveChanges()
    {
        var service = Create();
        var target = service.CreateDefaultProfile("/a", makeActive: true);
        var edited = target.Clone();
        edited.Gamma = "/elsewhere/gamma";
        var changes = 0;
        service.ActiveProfileChanged += () => changes++;

        service.ReplaceProfile(target, edited);

        Assert.Equal("/elsewhere/gamma", target.Gamma);
        Assert.Equal(1, changes);
    }

    [Fact]
    public async Task SaveAsync_WritesTheFileAndRaisesSaved()
    {
        var service = Create();
        service.CreateDefaultProfile("/a", makeActive: true);
        var saved = 0;
        service.Saved += () => saved++;

        await service.SaveAsync();

        Assert.Equal(1, saved);
        Assert.Equal("/a/gamma", CliSettings.Load(SettingsFile).Settings.ActiveProfile!.Gamma);
    }

    [Fact]
    public void Corrupt_IsReportedWithTheBackupPath()
    {
        _dir.WriteFile("settings.json", "{ nope");

        var service = Create();

        Assert.Equal(SettingsLoadStatus.Corrupt, service.LoadStatus);
        Assert.NotNull(service.CorruptBackupPath);
        Assert.Contains(_logLines, l => l.Contains(service.CorruptBackupPath));
    }

    [Fact]
    public void LegacyServerUrl_IsMigratedOnLoad()
    {
        _dir.WriteFile("settings.json", """{ "Profiles": [], "StalkerGammaServerUrl": "http://srv" }""");

        Create();

        Assert.Equal("http://srv", _gui.Current.StalkerGammaServerUrl);
        Assert.DoesNotContain("StalkerGammaServerUrl", File.ReadAllText(SettingsFile));
    }

    [Theory]
    [InlineData(null, 6)]
    [InlineData(0, 1)]
    [InlineData(99, 20)]
    [InlineData(3, 3)]
    public void Apply_ClampsDownloadThreads(int? requested, int expected)
    {
        var service = Create();
        service.CreateDefaultProfile("/a", makeActive: true).DownloadThreads = 6;

        service.ApplyActiveProfileToEngine(requested);

        Assert.Equal(expected, _engine.DownloadThreads);
    }

    [Fact]
    public void Apply_CopiesTheProfileAndMirrorChoices()
    {
        var service = Create();
        var p = service.CreateDefaultProfile("/a", makeActive: true);
        p.StalkerGammaRepoBranch = "dev";

        service.ApplyActiveProfileToEngine(null, useAnomalyMirror: true, useGitRepoMirror: true);
        Assert.Equal("dev", _engine.StalkerGammaRepoBranch);
        Assert.True(_engine.UseAnomalyMirror);
        Assert.True(_engine.UseGitRepoMirror);

        service.ApplyActiveProfileToEngine(null);
        Assert.False(_engine.UseAnomalyMirror);
        Assert.False(_engine.UseGitRepoMirror);
    }

    [Fact]
    public void Apply_TakesTheServerUrlFromGuiSettings()
    {
        var service = Create();
        service.CreateDefaultProfile("/a", makeActive: true);
        _gui.Current.StalkerGammaServerUrl = "  http://srv:8080  ";

        service.ApplyActiveProfileToEngine(null);

        Assert.Equal("http://srv:8080", _engine.StalkerGammaServerUrl);
        Assert.Null(_engine.ModDbBrowserSession);
    }

    [Fact]
    public void Apply_UsesTheSavedBrowserSessionWithoutLoggingTheCookie()
    {
        var service = Create();
        service.CreateDefaultProfile("/a", makeActive: true);
        _gui.Current.ModDbCookie = "secret-clearance-value";
        _gui.Current.ModDbUserAgent = FirefoxUserAgent;

        service.ApplyActiveProfileToEngine(null);

        Assert.NotNull(_engine.ModDbBrowserSession);
        Assert.Equal(FirefoxUserAgent, _engine.ModDbBrowserSession.UserAgent);
        Assert.DoesNotContain(_logLines, l => l.Contains("secret-clearance-value"));
    }

    [Fact]
    public void Apply_FallsBackToTheClisEnvironmentVariables()
    {
        var service = Create();
        service.CreateDefaultProfile("/a", makeActive: true);
        _env[SettingsService.CookieEnvVar] = "cf_clearance=from-env";
        _env[SettingsService.UserAgentEnvVar] = FirefoxUserAgent;

        service.ApplyActiveProfileToEngine(null);

        Assert.Equal("cf_clearance=from-env", _engine.ModDbBrowserSession?.Cookie);
    }

    [Fact]
    public void Apply_DropsTheSessionWhenAServerIsSet()
    {
        var service = Create();
        service.CreateDefaultProfile("/a", makeActive: true);
        _gui.Current.StalkerGammaServerUrl = "http://srv";
        _gui.Current.ModDbCookie = "abc";
        _gui.Current.ModDbUserAgent = FirefoxUserAgent;

        service.ApplyActiveProfileToEngine(null);

        Assert.Null(_engine.ModDbBrowserSession);
    }

    [Fact]
    public void Apply_IgnoresAnUnusableSession()
    {
        var service = Create();
        service.CreateDefaultProfile("/a", makeActive: true);
        _gui.Current.ModDbCookie = "abc";
        _gui.Current.ModDbUserAgent = "curl/8.0";

        service.ApplyActiveProfileToEngine(null);

        Assert.Null(_engine.ModDbBrowserSession);
        Assert.Contains(_logLines, l => l.Contains("can't be used"));
    }

    [Fact]
    public void Apply_ClearsAStaleSession()
    {
        var service = Create();
        service.CreateDefaultProfile("/a", makeActive: true);
        _gui.Current.ModDbCookie = "abc";
        _gui.Current.ModDbUserAgent = FirefoxUserAgent;
        service.ApplyActiveProfileToEngine(null);

        _gui.Current.ModDbCookie = null;
        service.ApplyActiveProfileToEngine(null);

        Assert.Null(_engine.ModDbBrowserSession);
    }
}
