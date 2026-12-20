using Microsoft.Extensions.DependencyInjection;
using StalkerGamma.Gui.ViewModels;

namespace StalkerGamma.Gui.Services.Updates;

public static class UpdatesServiceRegistration
{
    /// <summary>The Updates page and the background update checks.</summary>
    public static IServiceCollection AddUpdatesServices(this IServiceCollection services) =>
        services
            .AddSingleton<GetRemoteGitRepoCommit>()
            .AddSingleton<GammaChangelogService>()
            .AddSingleton<UpdateCheckService>()
            .AddSingleton<UpdateCheckCoordinator>()
            .AddSingleton<UpdateApplier>()
            .AddSingleton<UpdatesViewModel>()
            .AddSingleton<BackgroundUpdateChecker>()
            .AddSingleton<IStartupTask>(sp => sp.GetRequiredService<BackgroundUpdateChecker>());
}
