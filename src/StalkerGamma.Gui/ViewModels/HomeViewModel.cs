using System;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StalkerGamma.Gui.Services;
using StalkerGamma.Gui.Services.Install;
using StalkerGamma.Gui.Services.Play;

namespace StalkerGamma.Gui.ViewModels;

/// <summary>What the big button on the PLAY page does.</summary>
public enum HeroKind
{
    Install,
    ResumeInstall,
    ResumeUpdate,
    AddToSteam,
    Play,
}

/// <summary>Which of GAMMA's programs is open.</summary>
public enum RunningApp
{
    None,
    ModOrganizer,
    Game,
}

/// <param name="Text">One line on what this state means.</param>
/// <param name="CanAct">The button can be pressed.</param>
/// <param name="IsActive">Something is starting or running: the button shows a spinner.</param>
/// <param name="Caption">Under the button: what Play does, or what's in the way.</param>
public sealed record HeroState(
    HeroKind Kind,
    string Eyebrow,
    string Title,
    string Text,
    string Button,
    bool CanAct,
    bool IsActive,
    string? Caption
);

public enum UpdatesCardKind
{
    Never,
    Checking,
    UpToDate,
    Waiting,
    Failed,
}

/// <param name="Action">The button's label, or null for none.</param>
public sealed record UpdatesCard(UpdatesCardKind Kind, string Title, string Detail, string? Action);

public enum SteamCardKind
{
    NotFound,
    Unreadable,
    NotAdded,
    Added,
}

/// <param name="Proton">The Proton build, or null when Steam has none set for GAMMA.</param>
/// <param name="Detail">What's missing and how to fix it; null when everything is in place.</param>
/// <param name="MissingComponents">Windows components the prefix still lacks.</param>
public sealed record SteamCard(
    SteamCardKind Kind,
    string Title,
    string? Proton,
    bool PrefixReady,
    string? Detail,
    bool NeedsSetup,
    int MissingComponents = 0
)
{
    public bool ComponentsReady => PrefixReady && MissingComponents == 0;

    public bool ComponentsMissing => PrefixReady && MissingComponents > 0;

    /// <summary>Only the components are missing: the Steam page repairs them in place.</summary>
    public string Action => ComponentsMissing && Proton is not null ? "Repair" : "Set up";
}

/// <param name="IsCommit">Value is a commit hash (shown in mono).</param>
public sealed record VersionCard(string Value, string Detail, bool IsCommit);

/// <summary>A problem with something the player just did on this page.</summary>
public sealed record HomeNotice(string Title, string Message);

/// <summary>
/// The PLAY page: one button that gets the player into the game (or to whatever is in the way),
/// the state of the install at a glance and the last crash, ready to paste into Discord.
/// </summary>
public sealed partial class HomeViewModel : ViewModelBase, IPageViewModel
{
    public const int CrashPreviewLines = 6;
    public static readonly TimeSpan CrashShownFor = TimeSpan.FromDays(14);
    public const string Calculating = "calculating…";

    /// <summary>The same estimates the Install page and its disk check use, so the two can't drift apart.</summary>
    internal static readonly string InstallPitch =
        $"Install downloads Anomaly and every GAMMA mod, about {InstallText.RoundedGigabytes(DiskPreflightService.CacheBytes)}, "
        + $"and needs about {InstallText.RoundedGigabytes(DiskPreflightService.EstimateTotal(minimal: false))} of disk space. "
        + "It can add the game to Steam for you.";

    // Steam can take a while to bring up Proton, and Mod Organizer opens before the game.
    private static readonly TimeSpan LaunchTimeout = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan CopiedFor = TimeSpan.FromSeconds(3);
    private const string CopyLabel = "Copy for Discord";

    public HomeViewModel(
        InstallStateService installState,
        SettingsService settings,
        ResumeService resume,
        NavigationService navigation,
        OperationRunner runner,
        GameProcessService games,
        UpdateStatusService updates,
        DiskInfoService disk,
        IDialogService dialogs,
        SteamStatusService steamStatus,
        SteamLaunchService steamLaunch,
        CrashLogService crashLogs,
        IDesktopLauncher desktop
    )
    {
        _installState = installState;
        _settings = settings;
        _resume = resume;
        _navigation = navigation;
        _runner = runner;
        _games = games;
        _updates = updates;
        _disk = disk;
        _dialogs = dialogs;
        _steamStatus = steamStatus;
        _steamLaunch = steamLaunch;
        _crashLogs = crashLogs;
        _desktop = desktop;

        _state = installState.Current;
        Version = DescribeVersion(_state);
        Hero = ChooseHero(_state, null, SteamStatus.NotFound, RunningApp.None, null, false);
        Steam = DescribeSteam(_state, SteamStatus.NotFound);
        HasInstall = _state.GammaInstalled || _state.HasResume;
        UpdateUpdatesCard();

        installState.Changed += () => _refresh = RefreshAsync();
        games.Changed += OnGamesChanged;
        updates.Changed += UpdateUpdatesCard;
        // Keeps "Checked 2 h ago" true while the page stays open.
        _clock = new DispatcherTimer(TimeSpan.FromSeconds(60), DispatcherPriority.Background, (_, _) => UpdateUpdatesCard());
        runner.PropertyChanged += OnRunnerChanged;
        runner.Completed += (_, _) =>
            Dispatcher.UIThread.Post(() =>
            {
                // An install, update or clean-up changes the folder sizes.
                disk.InvalidateSizes();
                _diskStale = true;
                if (_navigation.Current == PageKey.Home)
                {
                    _ = RefreshDiskAsync();
                }
            });
        _refresh = RefreshAsync();
    }

    [ObservableProperty]
    public partial HeroState Hero { get; private set; }

    /// <summary>GAMMA is installed or part way there, so the status cards have something to say.</summary>
    [ObservableProperty]
    public partial bool HasInstall { get; private set; }

    [ObservableProperty]
    public partial VersionCard Version { get; private set; }

    [ObservableProperty]
    public partial UpdatesCard Updates { get; private set; }

    [ObservableProperty]
    public partial SteamCard Steam { get; private set; }

    [ObservableProperty]
    public partial string AnomalySize { get; private set; } = Calculating;

    [ObservableProperty]
    public partial string GammaSize { get; private set; } = Calculating;

    [ObservableProperty]
    public partial string CacheSize { get; private set; } = Calculating;

    [ObservableProperty]
    public partial string FreeSpace { get; private set; } = Calculating;

    [ObservableProperty]
    public partial bool FreeSpaceLow { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCrash))]
    public partial CrashReport? Crash { get; private set; }

    public bool HasCrash => Crash is not null;

    [ObservableProperty]
    public partial string CrashWhen { get; private set; } = "";

    [ObservableProperty]
    public partial string CrashPreview { get; private set; } = "";

    [ObservableProperty]
    public partial bool CrashHasMore { get; private set; }

    [ObservableProperty]
    public partial string CrashPath { get; private set; } = "";

    [ObservableProperty]
    public partial string CopyCrashLabel { get; private set; } = CopyLabel;

    [ObservableProperty]
    public partial bool CanOpenGamma { get; private set; }

    [ObservableProperty]
    public partial bool CanOpenAnomaly { get; private set; }

    [ObservableProperty]
    public partial bool CanOpenSaves { get; private set; }

    [ObservableProperty]
    public partial bool CanOpenPrefix { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotice))]
    public partial HomeNotice? Notice { get; private set; }

    public bool HasNotice => Notice is not null;

    public async Task OnNavigatedToAsync(string? section)
    {
        // Refresh raises Changed, which starts a new RefreshAsync.
        _installState.Refresh();
        await _refresh;
        UpdateUpdatesCard();
        if (_diskStale || _diskShownFor != _paths)
        {
            await RefreshDiskAsync();
        }
    }

    /// <summary>
    /// The big button: get GAMMA installed, finish what stopped, add it to Steam, then play.
    /// An unfinished run comes first, since the install isn't whole until it's resumed.
    /// </summary>
    internal static HeroState ChooseHero(
        InstallState state,
        string? pendingCommand,
        SteamStatus steam,
        RunningApp running,
        string? busyOperation,
        bool launching
    )
    {
        var busy = busyOperation is null ? null : $"Busy: {busyOperation}";
        if (state.HasProfile && state.HasResume)
        {
            return pendingCommand == ResumeService.UpdateApplyCommand
                ? new HeroState(
                    HeroKind.ResumeUpdate,
                    "UPDATE STOPPED",
                    "An update didn't finish",
                    "Resume it before you play, so every mod is on the same version.",
                    "Resume update",
                    true,
                    false,
                    busy
                )
                : new HeroState(
                    HeroKind.ResumeInstall,
                    "INSTALL STOPPED",
                    "The install didn't finish",
                    "Resume it to pick up where it stopped. Everything that already finished is skipped.",
                    "Resume install",
                    true,
                    false,
                    busy
                );
        }
        if (!state.HasProfile || !state.GammaInstalled)
        {
            return new HeroState(
                HeroKind.Install,
                "NOT INSTALLED",
                "GAMMA isn't installed yet",
                InstallPitch,
                "Install GAMMA",
                true,
                false,
                busy
            );
        }
        if (steam.Shortcut is not { } shortcut)
        {
            return new HeroState(
                HeroKind.AddToSteam,
                "NOT IN STEAM",
                "GAMMA is installed",
                steam.SteamFound
                    ? "Add it to your Steam library to play it with Proton. Steam restarts once during setup."
                    : "Steam wasn't found. Install Steam and sign in once, then add GAMMA to it.",
                "Add to Steam",
                true,
                false,
                busy
            );
        }

        var launches = steam.ProtonName is { } proton
            ? $"Launches \"{shortcut.AppName}\" through Steam with {proton}"
            : $"Launches \"{shortcut.AppName}\" through Steam. No Proton version is set for it yet.";
        return running switch
        {
            RunningApp.Game => new HeroState(
                HeroKind.Play,
                "RUNNING",
                "GAMMA is running",
                "Close the game before you change mods or apply updates.",
                "Running",
                false,
                true,
                null
            ),
            RunningApp.ModOrganizer => new HeroState(
                HeroKind.Play,
                "RUNNING",
                "Mod Organizer is open",
                "Start the game from Mod Organizer. Close it before you change mods or apply updates.",
                "Running",
                false,
                true,
                null
            ),
            _ when launching => new HeroState(
                HeroKind.Play,
                "STARTING",
                "Starting GAMMA",
                "Steam is starting the game. The first start after setup can take a minute.",
                "Starting",
                false,
                true,
                launches
            ),
            _ => new HeroState(
                HeroKind.Play,
                "READY",
                "Ready to play",
                "GAMMA is installed and in your Steam library.",
                "Play",
                busy is null,
                false,
                busy ?? launches
            ),
        };
    }

    internal static VersionCard DescribeVersion(InstallState state) =>
        state switch
        {
            { GammaInstalled: true, GammaCommitShort: { } sha, GammaCommitDate: { } date } => new(
                sha,
                $"Committed {FormatDate(date)}",
                true
            ),
            { GammaInstalled: true, GammaCommitShort: { } sha } => new(sha, "Commit date unknown", true),
            { GammaInstalled: true } => new("Installed", "This install doesn't record its GAMMA version.", false),
            _ => new("Not installed", "The install hasn't finished yet.", false),
        };

    internal static UpdatesCard DescribeUpdates(
        UpdateCheckOutcome outcome,
        int pending,
        DateTimeOffset? lastChecked,
        bool checking,
        string? error,
        DateTimeOffset now
    )
    {
        var checkedAgo = lastChecked is { } at ? $"Checked {Ago(at, now)}" : null;
        if (checking)
        {
            return new(UpdatesCardKind.Checking, "Checking for updates", checkedAgo ?? "Looking for a newer GAMMA.", null);
        }
        return outcome switch
        {
            UpdateCheckOutcome.Failed => new(
                UpdatesCardKind.Failed,
                "Check failed",
                error ?? "GAMMA's update server couldn't be reached.",
                "Try again"
            ),
            UpdateCheckOutcome.UpdatesAvailable when pending > 0 => new(
                UpdatesCardKind.Waiting,
                pending == 1 ? "1 update waiting" : $"{pending} updates waiting",
                checkedAgo ?? "",
                "View"
            ),
            UpdateCheckOutcome.UpToDate or UpdateCheckOutcome.UpdatesAvailable when lastChecked is not null => new(
                UpdatesCardKind.UpToDate,
                "Up to date",
                checkedAgo!,
                null
            ),
            _ => new(UpdatesCardKind.Never, "Never checked", "Find out whether a newer GAMMA is out.", "Check now"),
        };
    }

    internal static SteamCard DescribeSteam(InstallState state, SteamStatus steam)
    {
        if (!steam.SteamFound)
        {
            return new(SteamCardKind.NotFound, "Steam not found", null, false, "Install Steam and sign in once.", true);
        }
        if (steam.Problem is { } problem)
        {
            return new(SteamCardKind.Unreadable, "Can't read Steam's files", null, false, problem, true);
        }
        if (steam.Shortcut is not { } shortcut)
        {
            return new(
                SteamCardKind.NotAdded,
                "Not set up",
                null,
                false,
                state.GammaInstalled ? "GAMMA isn't in your Steam library yet." : "Add GAMMA to Steam once it's installed.",
                state.GammaInstalled
            );
        }
        var missing = steam.PrefixExists ? steam.MissingComponents?.Count ?? 0 : 0;
        var detail = (steam.ProtonName, steam.PrefixExists) switch
        {
            (null, _) => "Steam has no Proton version set for GAMMA. Run Steam setup again.",
            (_, false) => "The Proton prefix hasn't been created. Run Steam setup again.",
            _ when missing > 0 => missing == 1
                ? "A Windows component GAMMA needs is missing. Repair it on the Steam page."
                : $"{missing} Windows components GAMMA needs are missing. Repair them on the Steam page.",
            _ => null,
        };
        return new(
            SteamCardKind.Added,
            shortcut.AppName,
            steam.ProtonName,
            steam.PrefixExists,
            detail,
            detail is not null,
            missing
        );
    }

    internal static bool ShouldShowCrash(CrashReport? report, DateTimeOffset now) =>
        report is { HasFatal: true } && now - report.Timestamp <= CrashShownFor;

    /// <summary>"just now", "5 min ago", "2 h ago", "yesterday", "3 days ago".</summary>
    internal static string Ago(DateTimeOffset then, DateTimeOffset now)
    {
        var age = now - then;
        return age switch
        {
            { TotalMinutes: < 1 } => "just now",
            { TotalHours: < 1 } => $"{(int)age.TotalMinutes} min ago",
            { TotalDays: < 1 } => $"{(int)age.TotalHours} h ago",
            { TotalDays: < 2 } => "yesterday",
            _ => $"{(int)age.TotalDays} days ago",
        };
    }

    /// <summary>"today at 21:04", "yesterday at 21:04", "3 Mar at 21:04", or with the year when it isn't this year.</summary>
    internal static string When(DateTimeOffset at, DateTimeOffset now)
    {
        var local = at.ToLocalTime();
        var today = now.ToLocalTime().Date;
        var time = local.ToString("HH:mm", CultureInfo.InvariantCulture);
        var day = local.Date == today ? "Today"
            : local.Date == today.AddDays(-1) ? "Yesterday"
            : local.Year == today.Year ? local.ToString("d MMM", CultureInfo.InvariantCulture)
            : local.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
        return $"{day} at {time}";
    }

    /// <summary><paramref name="path"/> with the home folder written as ~.</summary>
    internal static string Tilde(string path, string home)
    {
        if (home.Length > 1 && (path == home || path.StartsWith(home + "/", StringComparison.Ordinal)))
        {
            return "~" + path[home.Length..];
        }
        return path;
    }

    private static string FormatDate(DateTimeOffset date) =>
        date.ToLocalTime().ToString("d MMM yyyy", CultureInfo.InvariantCulture);

    private async Task RefreshAsync()
    {
        var generation = ++_generation;
        _state = _installState.Current;
        Version = DescribeVersion(_state);
        HasInstall = _state.GammaInstalled || _state.HasResume;
        var profile = _settings.ActiveProfile;
        if (profile is null || string.IsNullOrWhiteSpace(profile.Gamma))
        {
            _pending = null;
            _steam = SteamStatus.NotFound;
            _paths = null;
            ApplyCrash(null);
            ApplyFolders(null, SteamStatus.NotFound);
            ApplySteam();
            return;
        }
        var paths = new InstallPaths(
            Path.GetFullPath(profile.Anomaly),
            Path.GetFullPath(profile.Gamma),
            Path.GetFullPath(profile.Cache)
        );
        var steamUser = _steamStatus.ChosenSteamUser(paths.Gamma);
        var components = _steamStatus.ChosenComponents(paths.Gamma);
        var (steam, crash, pending) = await Task.Run(() =>
            (
                _steamStatus.Get(paths.Gamma, steamUser, components),
                _crashLogs.FindLatest(paths.Anomaly, paths.Gamma),
                _resume.Find(paths.Gamma)?.Command
            )
        );
        if (generation != _generation)
        {
            return;
        }
        _paths = paths;
        _steam = steam;
        _pending = pending;
        ApplySteam();
        ApplyCrash(crash);
        ApplyFolders(paths, steam);
    }

    private void ApplySteam()
    {
        Steam = DescribeSteam(_state, _steam);
        UpdateHero();
    }

    private void UpdateHero() =>
        Hero = ChooseHero(
            _state,
            _pending,
            _steam,
            _games.IsGameRunning ? RunningApp.Game
            : _games.IsMo2Running ? RunningApp.ModOrganizer
            : RunningApp.None,
            _runner.IsBusy ? _runner.CurrentOperation ?? "another operation" : null,
            _launching
        );

    private void UpdateUpdatesCard() =>
        Updates = DescribeUpdates(
            _updates.LastOutcome,
            _updates.PendingCount,
            _updates.LastCheckedUtc,
            _updates.IsChecking,
            _updates.LastError,
            _time.GetUtcNow()
        );

    private void ApplyCrash(CrashReport? report)
    {
        if (!ShouldShowCrash(report, _time.GetUtcNow()))
        {
            Crash = null;
            return;
        }
        CrashWhen = When(report!.Timestamp, _time.GetUtcNow());
        (CrashPreview, CrashHasMore) = PreviewOf(report.Excerpt);
        CrashPath = Tilde(report.Path, Home);
        Crash = report;
    }

    /// <summary>
    /// The first few lines of a crash excerpt for the card. Blank spacer lines are dropped so the
    /// expression and function lines make it into the preview.
    /// </summary>
    public static (string Text, bool HasMore) PreviewOf(string excerpt)
    {
        var lines = excerpt.Split('\n').Where(line => !string.IsNullOrWhiteSpace(line)).ToList();
        return (string.Join('\n', lines.Take(CrashPreviewLines)), lines.Count > CrashPreviewLines);
    }

    private void ApplyFolders(InstallPaths? paths, SteamStatus steam)
    {
        CanOpenGamma = paths is not null && Directory.Exists(paths.Gamma);
        CanOpenAnomaly = paths is not null && Directory.Exists(paths.Anomaly);
        CanOpenSaves = paths is not null && Directory.Exists(paths.Saves);
        CanOpenPrefix = steam.PrefixPath is { } pfx && Directory.Exists(pfx);
    }

    private async Task RefreshDiskAsync()
    {
        _diskCts?.Cancel();
        _diskCts = new CancellationTokenSource();
        var ct = _diskCts.Token;
        _diskShownFor = _paths;
        _diskStale = false;
        if (_paths is not { } paths)
        {
            return;
        }
        var free = _disk.GetFreeBytes(paths.Gamma);
        FreeSpace = free is { } bytes ? DiskInfoService.FormatBytes(bytes) : "unknown";
        FreeSpaceLow = free < DiskInfoService.LowFreeSpaceBytes;

        AnomalySize = GammaSize = CacheSize = Calculating;
        try
        {
            AnomalySize = await MeasureAsync(paths.Anomaly, ct);
            CacheSize = await MeasureAsync(paths.Cache, ct);
            GammaSize = await MeasureAsync(paths.Gamma, ct);
        }
        catch (OperationCanceledException)
        {
            // A newer refresh took over.
        }
    }

    private async Task<string> MeasureAsync(string path, CancellationToken ct)
    {
        if (!Directory.Exists(path))
        {
            return "not found";
        }
        try
        {
            return DiskInfoService.FormatBytes(await _disk.GetDirectorySizeAsync(path, ct));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "unknown";
        }
    }

    private void OnGamesChanged()
    {
        if (_games.IsAnyRunning)
        {
            _launching = false;
            _wasRunning = true;
        }
        else if (_wasRunning)
        {
            // The game just closed: if it crashed, show the crash right away.
            _wasRunning = false;
            _refresh = RefreshAsync();
        }
        UpdateHero();
    }

    private void OnRunnerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(OperationRunner.IsBusy) or nameof(OperationRunner.CurrentOperation))
        {
            Dispatcher.UIThread.Post(UpdateHero);
        }
    }

    [RelayCommand]
    private async Task HeroActionAsync()
    {
        switch (Hero.Kind)
        {
            case HeroKind.Install or HeroKind.ResumeInstall:
                _navigation.Navigate(PageKey.Install);
                break;
            case HeroKind.ResumeUpdate:
                _navigation.Navigate(PageKey.Updates);
                break;
            case HeroKind.AddToSteam:
                _navigation.Navigate(PageKey.Steam);
                break;
            case HeroKind.Play:
                await PlayAsync();
                break;
        }
    }

    private async Task PlayAsync()
    {
        if (!Hero.CanAct || _steam.Shortcut is not { } shortcut)
        {
            return;
        }
        Notice = null;
        _launching = true;
        var attempt = ++_launchAttempt;
        UpdateHero();
        if (!await _steamLaunch.PlayAsync(shortcut))
        {
            _launching = false;
            UpdateHero();
            Notice = new HomeNotice(
                "Steam didn't start the game",
                "Neither the steam:// link nor the steam command worked. Check that Steam is installed and can start, then press Play again."
            );
            return;
        }
        _ = EndLaunchAfterTimeoutAsync(attempt);
    }

    /// <summary>Gives up on waiting for the game to show up, so Play works again.</summary>
    private async Task EndLaunchAfterTimeoutAsync(int attempt)
    {
        await Task.Delay(LaunchTimeout);
        if (attempt == _launchAttempt && _launching)
        {
            _launching = false;
            UpdateHero();
        }
    }

    [RelayCommand]
    private void OpenUpdates() =>
        _navigation.Navigate(PageKey.Updates, Updates.Kind is UpdatesCardKind.Waiting ? null : "check");

    [RelayCommand]
    private void OpenSteam() => _navigation.Navigate(PageKey.Steam);

    [RelayCommand]
    private void OpenTools() => _navigation.Navigate(PageKey.Tools, "verify");

    // The button stays pressable while it reads "Copied"; only the latest copy puts the label back.
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task CopyCrashAsync()
    {
        if (Crash is not { } crash)
        {
            return;
        }
        var text = CrashLogService.FormatForDiscord(crash, _state.GammaCommitShort, _steam.ProtonName);
        if (!await _dialogs.CopyTextAsync(text))
        {
            Notice = new HomeNotice(
                "Couldn't copy the crash report",
                "There's no clipboard to copy to. Open the log and copy the crash from there."
            );
            return;
        }
        var copy = ++_copies;
        CopyCrashLabel = "Copied";
        await Task.Delay(CopiedFor);
        if (copy == _copies)
        {
            CopyCrashLabel = CopyLabel;
        }
    }

    [RelayCommand]
    private async Task OpenCrashLogAsync()
    {
        if (Crash is not { } crash)
        {
            return;
        }
        if ((await _desktop.StartAsync("xdg-open", [crash.Path])).Started)
        {
            return;
        }
        // No program for .log files: show it in the file manager instead.
        Reveal(crash.Path);
    }

    [RelayCommand]
    private void OpenLogsFolder() => Reveal(Crash is { } crash ? Path.GetDirectoryName(crash.Path) : null);

    [RelayCommand]
    private void OpenGammaFolder() => Reveal(_paths?.Gamma);

    [RelayCommand]
    private void OpenAnomalyFolder() => Reveal(_paths?.Anomaly);

    [RelayCommand]
    private void OpenSavesFolder() => Reveal(_paths?.Saves);

    [RelayCommand]
    private void OpenPrefix() => Reveal(_steam.PrefixPath);

    [RelayCommand]
    private void DismissNotice() => Notice = null;

    private void Reveal(string? path)
    {
        var (ok, message) = _dialogs.Reveal(path);
        Notice = ok ? null : new HomeNotice("Couldn't open the folder", message);
    }

    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    private sealed record InstallPaths(string Anomaly, string Gamma, string Cache)
    {
        public string Saves => Path.Join(Anomaly, "appdata", "savedgames");
    }

    private readonly InstallStateService _installState;
    private readonly SettingsService _settings;
    private readonly ResumeService _resume;
    private readonly NavigationService _navigation;
    private readonly OperationRunner _runner;
    private readonly GameProcessService _games;
    private readonly UpdateStatusService _updates;
    private readonly DiskInfoService _disk;
    private readonly IDialogService _dialogs;
    private readonly SteamStatusService _steamStatus;
    private readonly SteamLaunchService _steamLaunch;
    private readonly CrashLogService _crashLogs;
    private readonly IDesktopLauncher _desktop;
    private readonly TimeProvider _time = TimeProvider.System;
    private readonly DispatcherTimer _clock;

    private InstallState _state;
    private SteamStatus _steam = SteamStatus.NotFound;
    private string? _pending;
    private InstallPaths? _paths;
    private Task _refresh;
    private int _generation;
    private bool _launching;
    private int _launchAttempt;
    private bool _wasRunning;
    private int _copies;
    private CancellationTokenSource? _diskCts;
    private InstallPaths? _diskShownFor;
    private bool _diskStale = true;
}
