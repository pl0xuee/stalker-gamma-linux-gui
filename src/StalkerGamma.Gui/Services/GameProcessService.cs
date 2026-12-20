using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;

namespace StalkerGamma.Gui.Services;

/// <summary>
/// Whether Mod Organizer or the game is running for this user, checked every few seconds, so
/// installs and file changes can wait until they're closed. Properties change and
/// <see cref="Changed"/> fires on the UI thread.
/// </summary>
public sealed partial class GameProcessService : ObservableObject, IStartupTask
{
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(3);

    public GameProcessService(LogService log)
        : this(log, "/proc") { }

    internal GameProcessService(LogService log, string procRoot)
    {
        _log = log;
        _procRoot = procRoot;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnyRunning))]
    public partial bool IsMo2Running { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnyRunning))]
    public partial bool IsGameRunning { get; private set; }

    public bool IsAnyRunning => IsMo2Running || IsGameRunning;

    /// <summary>Raised when either flag changes.</summary>
    public event Action? Changed;

    /// <summary>Polls until <paramref name="ct"/> is cancelled.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        var uid = ReadUid(Path.Join(_procRoot, "self", "status"));
        using var timer = new PeriodicTimer(PollInterval);
        do
        {
            var (mo2, game) = Scan(_procRoot, uid);
            if (mo2 != _lastMo2 || game != _lastGame)
            {
                _lastMo2 = mo2;
                _lastGame = game;
                Dispatcher.UIThread.Post(() =>
                {
                    IsMo2Running = mo2;
                    IsGameRunning = game;
                    Changed?.Invoke();
                });
                _log.AppendFileOnly($"Mod Organizer running: {mo2}, game running: {game}");
            }
        } while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false));
    }

    /// <summary>True when the NUL-separated <paramref name="cmdline"/> runs Mod Organizer or Anomaly.</summary>
    public static bool IsGameCommandLine(string cmdline) => Classify(cmdline) != ProcessKind.None;

    internal enum ProcessKind
    {
        None,
        Mo2,
        Game,
    }

    /// <summary>
    /// What the process runs: an argument naming ModOrganizer.exe, or an Anomaly*.exe inside a
    /// bin folder. Windows and Unix separators both count (Wine passes either), any case.
    /// </summary>
    internal static ProcessKind Classify(string cmdline)
    {
        foreach (var raw in cmdline.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var arg = raw.Trim().Trim('"').Replace('\\', '/');
            var slash = arg.LastIndexOf('/');
            var name = arg[(slash + 1)..];
            if (name.Equals("ModOrganizer.exe", StringComparison.OrdinalIgnoreCase))
            {
                return ProcessKind.Mo2;
            }
            if (
                slash > 0
                && name.StartsWith("Anomaly", StringComparison.OrdinalIgnoreCase)
                && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                && Path.GetFileName(arg[..slash]).Equals("bin", StringComparison.OrdinalIgnoreCase)
            )
            {
                return ProcessKind.Game;
            }
        }
        return ProcessKind.None;
    }

    /// <summary>Looks through every process in <paramref name="procRoot"/> owned by <paramref name="uid"/>.</summary>
    internal static (bool Mo2, bool Game) Scan(string procRoot, string? uid)
    {
        bool mo2 = false, game = false;
        ForEachProcessDir(procRoot, dir =>
        {
            string cmdline;
            try
            {
                cmdline = File.ReadAllText(Path.Join(dir, "cmdline"));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Exited between listing and reading, or not ours to read.
                return;
            }
            var kind = Classify(cmdline);
            if (kind == ProcessKind.None || (uid is not null && ReadUid(Path.Join(dir, "status")) != uid))
            {
                return;
            }
            mo2 |= kind == ProcessKind.Mo2;
            game |= kind == ProcessKind.Game;
        });
        return (mo2, game);
    }

    private static void ForEachProcessDir(string procRoot, Action<string> visit)
    {
        string[] dirs;
        try
        {
            dirs = Directory.GetDirectories(procRoot);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return;
        }
        foreach (var dir in dirs)
        {
            var name = Path.GetFileName(dir);
            if (name.Length > 0 && char.IsAsciiDigit(name[0]) && int.TryParse(name, out _))
            {
                visit(dir);
            }
        }
    }

    /// <summary>The real user id from a /proc status file, or null when it can't be read.</summary>
    internal static string? ReadUid(string statusPath)
    {
        try
        {
            foreach (var line in File.ReadLines(statusPath))
            {
                if (line.StartsWith("Uid:", StringComparison.Ordinal))
                {
                    var fields = line[4..].Split(['\t', ' '], StringSplitOptions.RemoveEmptyEntries);
                    return fields.Length > 0 ? fields[0] : null;
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Process gone.
        }
        return null;
    }

    private readonly LogService _log;
    private readonly string _procRoot;
    private bool _lastMo2;
    private bool _lastGame;
}
