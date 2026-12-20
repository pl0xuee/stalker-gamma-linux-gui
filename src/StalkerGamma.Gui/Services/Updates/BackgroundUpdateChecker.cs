using System.Threading;
using System.Threading.Tasks;

namespace StalkerGamma.Gui.Services.Updates;

/// <summary>
/// Startup hook for the automatic GAMMA and app update checks. The Updates area decides when
/// they run; until it schedules any, the app checks only when the player asks.
/// </summary>
public sealed class BackgroundUpdateChecker : IStartupTask
{
    public Task RunAsync(CancellationToken ct) => Task.CompletedTask;
}
