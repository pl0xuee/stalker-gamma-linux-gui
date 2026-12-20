using Microsoft.Extensions.DependencyInjection;
using StalkerGamma.Gui.ViewModels;

namespace StalkerGamma.Gui.Services.Maintenance;

public static class MaintenanceServiceRegistration
{
    /// <summary>The Tools page: verifying, backups and clean-up.</summary>
    public static IServiceCollection AddMaintenanceServices(this IServiceCollection services) =>
        services
            .AddSingleton<AnomalyService>()
            .AddSingleton<IBackupService, BackupService>()
            .AddSingleton<GammaHealthService>()
            .AddSingleton<CachePruneService>()
            .AddSingleton<ToolsViewModel>();
}
