using Microsoft.Extensions.DependencyInjection;
using StalkerGamma.Gui.ViewModels;

namespace StalkerGamma.Gui.Services.Steam;

public static class SteamServiceRegistration
{
    /// <summary>The Steam page and the Steam, Proton and protontricks plumbing behind it.</summary>
    public static IServiceCollection AddSteamServices(this IServiceCollection services) =>
        services
            .AddSingleton<SteamLocator>()
            .AddSingleton<CompatToolCatalog>()
            .AddSingleton<ShortcutsVdfService>()
            .AddSingleton<ConfigVdfService>()
            .AddSingleton<SteamProcessService>()
            .AddSingleton<ProtonPrefixService>()
            .AddSingleton<ProtontricksService>()
            .AddSingleton<SteamGridArtService>()
            .AddSingleton<SteamIntegrationService>()
            .AddSingleton<SteamPreflightService>()
            .AddSingleton<SteamSetupViewModel>();
}
