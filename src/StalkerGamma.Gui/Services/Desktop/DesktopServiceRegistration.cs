using Microsoft.Extensions.DependencyInjection;
using StalkerGamma.Gui.ViewModels;

namespace StalkerGamma.Gui.Services.Desktop;

public static class DesktopServiceRegistration
{
    /// <summary>The Settings page, app updates and desktop integration.</summary>
    public static IServiceCollection AddDesktopServices(this IServiceCollection services) =>
        services
            .AddSingleton<AppUpdateService>()
            .AddSingleton<DesktopIntegrationService>()
            .AddSingleton<DesktopIntegrationOffer>()
            .AddSingleton<IStartupTask>(sp => sp.GetRequiredService<DesktopIntegrationOffer>())
            .AddSingleton<SettingsViewModel>();
}
