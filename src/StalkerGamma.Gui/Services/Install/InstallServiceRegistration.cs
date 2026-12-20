using Microsoft.Extensions.DependencyInjection;
using StalkerGamma.Gui.ViewModels;

namespace StalkerGamma.Gui.Services.Install;

public static class InstallServiceRegistration
{
    /// <summary>The Install page: one-click and advanced installs, resume.</summary>
    public static IServiceCollection AddInstallServices(this IServiceCollection services) =>
        services.AddSingleton<InstallViewModel>();
}
