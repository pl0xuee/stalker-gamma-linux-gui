using Microsoft.Extensions.DependencyInjection;
using StalkerGamma.Gui.ViewModels;

namespace StalkerGamma.Gui.Services.Install;

public static class InstallServiceRegistration
{
    /// <summary>The Install page: one-click and advanced installs, resume, the disk check and offline archives.</summary>
    public static IServiceCollection AddInstallServices(this IServiceCollection services) =>
        services
            .AddSingleton<DiskPreflightService>()
            .AddSingleton<OfflineArchiveService>()
            .AddSingleton<InstallViewModel>();
}
