using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;

namespace StalkerGamma.Gui.Services.Desktop;

/// <summary>
/// On the first start from an AppImage, offers once to add the app to the application menu.
/// Whatever the player does with the banner, it isn't shown again; Settings keeps the option.
/// </summary>
public sealed class DesktopIntegrationOffer(
    DesktopIntegrationService desktop,
    GuiSettingsService gui,
    AppAlertsService alerts,
    LogService log
) : IStartupTask
{
    public const string AlertId = "desktop-integration";

    public async Task RunAsync(CancellationToken ct)
    {
        if (!ShouldOffer(desktop.State, gui.Current.DesktopIntegrationOffered))
        {
            return;
        }
        gui.Current.DesktopIntegrationOffered = true;
        try
        {
            await gui.SaveAsync();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Offering again next time is better than not offering at all.
            log.Append($"Could not save gui-settings.json: {e.Message}");
        }
        await Dispatcher.UIThread.InvokeAsync(ShowOffer);
    }

    internal static bool ShouldOffer(DesktopEntryState state, bool alreadyOffered) =>
        !alreadyOffered && state == DesktopEntryState.NotInstalled;

    private void ShowOffer() =>
        alerts.Set(
            new AppAlert(
                AlertId,
                AlertSeverity.Info,
                "Add this app to your application menu",
                "Start it from your desktop's menu instead of looking for the AppImage file. You can change this later in Settings.",
                [
                    new AlertAction("Add to menu", () => _ = AddAsync(), Primary: true),
                    new AlertAction("Not now", () => alerts.Remove(AlertId)),
                ],
                Dismissible: true
            )
        );

    private async Task AddAsync()
    {
        alerts.Remove(AlertId);
        try
        {
            await desktop.InstallAsync(CancellationToken.None);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            log.Append($"Could not add the app to the application menu: {e.Message}");
            alerts.Set(
                new AppAlert(
                    AlertId,
                    AlertSeverity.Danger,
                    "Could not add the app to the menu",
                    $"{e.Message} Try again from Settings > Application.",
                    [],
                    Dismissible: true
                )
            );
        }
    }
}
