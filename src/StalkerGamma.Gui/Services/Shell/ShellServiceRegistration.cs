using Microsoft.Extensions.DependencyInjection;
using StalkerGamma.Gui.ViewModels;

namespace StalkerGamma.Gui.Services.Shell;

public static class ShellServiceRegistration
{
    /// <summary>The window shell: rail, alerts, log pane and status bar.</summary>
    public static IServiceCollection AddShellServices(this IServiceCollection services) =>
        services.AddSingleton<MainViewModel>();
}
