using Microsoft.Extensions.DependencyInjection;
using StalkerGamma.Gui.ViewModels;

namespace StalkerGamma.Gui.Services.Play;

public static class PlayServiceRegistration
{
    /// <summary>The PLAY page: launching the game and the state of the install.</summary>
    public static IServiceCollection AddPlayServices(this IServiceCollection services) =>
        services
            .AddSingleton<IDesktopLauncher, DesktopLauncher>()
            .AddSingleton<SteamLaunchService>()
            .AddSingleton<SteamStatusService>()
            .AddSingleton<CrashLogService>()
            .AddSingleton<HomeViewModel>();
}
