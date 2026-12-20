using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace StalkerGamma.Gui.Services.Desktop;

public enum DesktopEntryState
{
    /// <summary>Not running from an AppImage, so there is nothing stable to point a menu entry at.</summary>
    Unavailable,
    NotInstalled,
    Installed,

    /// <summary>The menu entry opens a different AppImage, e.g. after the file was moved.</summary>
    Outdated,
}

/// <summary>
/// Adds the AppImage to the desktop's application menu: a .desktop entry in
/// ~/.local/share/applications and the icon in the user's hicolor theme. AppImages carry their
/// own entry inside the image, which no desktop reads unless a helper like AppImageLauncher is
/// installed.
/// </summary>
public sealed class DesktopIntegrationService
{
    /// <summary>The AppStream id, as in the AppImage's metainfo, so software centres match the entry to it.</summary>
    public const string EntryFileName = "io.github.pl0xuee.StalkerGammaGui.desktop";

    public const string IconName = "stalker-gamma-gui";

    /// <summary>Avalonia's X11 WM_CLASS: the entry assembly's name. Lets docks group the window under the entry.</summary>
    public const string WindowClass = "StalkerGamma.Gui";

    public DesktopIntegrationService(LogService log)
        : this(
            log,
            Environment.GetEnvironmentVariable,
            Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData,
                Environment.SpecialFolderOption.DoNotVerify
            ),
            RefreshMenuAsync
        ) { }

    internal DesktopIntegrationService(
        LogService log,
        Func<string, string?> getEnv,
        string dataHome,
        Func<string, CancellationToken, Task> refreshMenu
    )
    {
        _log = log;
        _getEnv = getEnv;
        _refreshMenu = refreshMenu;
        ApplicationsDir = Path.Join(dataHome, "applications");
        EntryPath = Path.Join(ApplicationsDir, EntryFileName);
        IconPath = Path.Join(dataHome, "icons", "hicolor", "256x256", "apps", IconName + ".png");
    }

    public string ApplicationsDir { get; }

    public string EntryPath { get; }

    public string IconPath { get; }

    /// <summary>The AppImage file the app was started from, or null when it wasn't.</summary>
    public string? AppImagePath =>
        _getEnv("APPIMAGE") is { } path
        && !string.IsNullOrWhiteSpace(path)
        && Path.IsPathFullyQualified(path)
            ? path
            : null;

    public DesktopEntryState State
    {
        get
        {
            if (AppImagePath is not { } appImage)
            {
                return DesktopEntryState.Unavailable;
            }
            try
            {
                if (!File.Exists(EntryPath))
                {
                    return DesktopEntryState.NotInstalled;
                }
                return File.ReadAllText(EntryPath).Contains(ExecLine(appImage), StringComparison.Ordinal)
                    ? DesktopEntryState.Installed
                    : DesktopEntryState.Outdated;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return DesktopEntryState.NotInstalled;
            }
        }
    }

    /// <summary>Writes (or rewrites) the menu entry and icon for the running AppImage.</summary>
    /// <exception cref="InvalidOperationException">Not running from an AppImage.</exception>
    public async Task InstallAsync(CancellationToken ct)
    {
        var appImage =
            AppImagePath ?? throw new InvalidOperationException("The app isn't running from an AppImage.");
        Directory.CreateDirectory(ApplicationsDir);
        await AtomicFile.WriteAllTextAsync(EntryPath, BuildEntry(appImage), ct);
        CopyIcon();
        await _refreshMenu(ApplicationsDir, ct);
        _log.Append($"Added the app to the application menu ({EntryPath})");
    }

    public async Task RemoveAsync(CancellationToken ct)
    {
        File.Delete(EntryPath);
        File.Delete(IconPath);
        await _refreshMenu(ApplicationsDir, ct);
        _log.Append("Removed the app from the application menu");
    }

    /// <summary>
    /// The .desktop file for <paramref name="appImagePath"/>. Exec quotes the path by the Desktop
    /// Entry rules (backslash-escape " ` $ \ inside quotes, then escape backslashes again for the
    /// string value, and double %), so spaces and odd characters in the file name survive.
    /// </summary>
    /// <exception cref="ArgumentException">The path has a line break, which an entry can't hold.</exception>
    internal static string BuildEntry(string appImagePath)
    {
        if (appImagePath.Contains('\n') || appImagePath.Contains('\r'))
        {
            throw new ArgumentException("The AppImage path can't contain a line break.", nameof(appImagePath));
        }
        var entry = new StringBuilder()
            .Append("[Desktop Entry]\n")
            .Append("Type=Application\n")
            .Append("Name=Stalker GAMMA GUI\n")
            .Append("GenericName=Modpack launcher\n")
            .Append("Comment=Install, update and play S.T.A.L.K.E.R. G.A.M.M.A. on Linux\n")
            .Append("Keywords=stalker;gamma;anomaly;modpack;mod organizer;proton;\n")
            .Append(ExecLine(appImagePath)).Append('\n')
            .Append("TryExec=").Append(EscapeString(appImagePath)).Append('\n')
            .Append("Icon=").Append(IconName).Append('\n')
            .Append("Terminal=false\n")
            .Append("Categories=Game;\n")
            .Append("StartupWMClass=").Append(WindowClass).Append('\n');
        return entry.ToString();
    }

    private static string ExecLine(string appImagePath) => $"Exec={QuoteExecArgument(appImagePath)}";

    private static string QuoteExecArgument(string value)
    {
        var quoted = new StringBuilder("\"");
        foreach (var c in value)
        {
            if (c is '"' or '`' or '$' or '\\')
            {
                quoted.Append('\\');
            }
            quoted.Append(c);
        }
        quoted.Append('"');
        return EscapeString(quoted.ToString()).Replace("%", "%%", StringComparison.Ordinal);
    }

    private static string EscapeString(string value) => value.Replace("\\", "\\\\", StringComparison.Ordinal);

    /// <summary>The icon sits at the root of the mounted AppImage ($APPDIR).</summary>
    private void CopyIcon()
    {
        var appDir = _getEnv("APPDIR");
        var source = string.IsNullOrEmpty(appDir) ? null : Path.Join(appDir, IconName + ".png");
        if (source is null || !File.Exists(source))
        {
            _log.Append("The app icon wasn't found inside the AppImage; the menu entry uses a generic icon");
            return;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(IconPath)!);
        File.Copy(source, IconPath, overwrite: true);
    }

    /// <summary>Most desktops watch the folder; update-desktop-database covers the ones that cache it.</summary>
    private static async Task RefreshMenuAsync(string applicationsDir, CancellationToken ct)
    {
        Process? process;
        try
        {
            process = Process.Start(
                new ProcessStartInfo("update-desktop-database", [applicationsDir])
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                }
            );
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return;
        }
        if (process is null)
        {
            return;
        }
        using (process)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            var output = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
            var error = process.StandardError.ReadToEndAsync(CancellationToken.None);
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill();
            }
            await Task.WhenAll(output, error);
        }
    }

    private readonly LogService _log;
    private readonly Func<string, string?> _getEnv;
    private readonly Func<string, CancellationToken, Task> _refreshMenu;
}
