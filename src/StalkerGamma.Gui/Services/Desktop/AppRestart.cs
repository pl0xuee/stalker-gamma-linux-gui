using System.Diagnostics;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;

namespace StalkerGamma.Gui.Services.Desktop;

/// <summary>Starts the updated AppImage and closes this instance.</summary>
public static class AppRestart
{
    public static void Into(string appImagePath)
    {
        // The new process mounts its own image; this one keeps the old mount until it exits.
        using (Process.Start(new ProcessStartInfo(appImagePath) { UseShellExecute = false })) { }
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.Shutdown();
        }
    }
}
