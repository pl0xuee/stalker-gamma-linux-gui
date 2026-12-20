using Microsoft.Extensions.DependencyInjection;

namespace StalkerGamma.Gui.Services;

/// <summary>
/// The app's own named HttpClient (update checks, mod lists, GitHub API), separate from the
/// engine's clients so it carries the app's User-Agent and none of the engine's retry policy.
/// </summary>
public static class GuiHttp
{
    public const string ClientName = "gui";

    public static IServiceCollection AddGuiHttpClient(this IServiceCollection services)
    {
        services.AddHttpClient(
            ClientName,
            c => c.DefaultRequestHeaders.UserAgent.ParseAdd($"StalkerGammaGui/{AppUpdateService.CurrentVersion}")
        );
        return services;
    }
}
