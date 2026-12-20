using Microsoft.Extensions.DependencyInjection;
using StalkerGamma.Gui.ViewModels;

namespace StalkerGamma.Gui.Services.Steam;

public static class SteamServiceRegistration
{
    /// <summary>The Steam page and the Steam, Proton and protontricks plumbing behind it.</summary>
    public static IServiceCollection AddSteamServices(this IServiceCollection services) =>
        services
            // Factories: their test seams (another home folder, other tool folders) are
            // constructor parameters the container would otherwise try to fill.
            .AddSingleton(_ => new SteamLocator())
            .AddSingleton(_ => new CompatToolCatalog())
            .AddSingleton<ShortcutsVdfService>()
            .AddSingleton<ConfigVdfService>()
            .AddSingleton<SteamProcessService>()
            .AddSingleton<ProtonPrefixService>()
            .AddSingleton<ProtontricksService>()
            .AddSingleton<ProtonDownloadService>()
            .AddSingleton<SteamGridArtService>()
            .AddSingleton<SteamIntegrationService>()
            .AddSingleton<SteamPreflightService>()
            .AddSingleton<SteamSetupViewModel>();
}
