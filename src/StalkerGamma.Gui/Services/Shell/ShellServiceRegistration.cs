using Microsoft.Extensions.DependencyInjection;
using StalkerGamma.Gui.ViewModels;

namespace StalkerGamma.Gui.Services.Shell;

public static class ShellServiceRegistration
{
    /// <summary>The window shell: rail, alerts, log pane, status bar, close guard and notifications.</summary>
    public static IServiceCollection AddShellServices(this IServiceCollection services) =>
        services
            .AddSingleton<ActivityLog>()
            .AddSingleton<CloseGuard>()
            .AddSingleton<NotificationService>()
            .AddSingleton<MainViewModel>();
}
