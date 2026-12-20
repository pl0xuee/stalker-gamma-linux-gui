using Microsoft.Extensions.DependencyInjection;
using StalkerGamma.Gui.ViewModels;

namespace StalkerGamma.Gui.Services.Mods;

public static class ModsServiceRegistration
{
    /// <summary>The Mods and MO2 Profiles pages.</summary>
    public static IServiceCollection AddModsServices(this IServiceCollection services) =>
        services
            .AddSingleton<Mo2Guard>()
            .AddSingleton<ModListWriter>()
            .AddSingleton<UltrawideFixService>()
            .AddSingleton<ModsViewModel>()
            .AddSingleton<Mo2ProfilesViewModel>();
}
