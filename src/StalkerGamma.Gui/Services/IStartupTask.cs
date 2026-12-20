using System.Threading;
using System.Threading.Tasks;

namespace StalkerGamma.Gui.Services;

/// <summary>
/// Background work that starts once the main window is open (checks, watchers). Each runs on
/// its own task; a failure is logged and doesn't affect the others. <c>ct</c> is cancelled when
/// the app closes. Register with <c>services.AddSingleton&lt;IStartupTask, T&gt;()</c>, or forward
/// an existing singleton: <c>services.AddSingleton&lt;IStartupTask&gt;(sp =&gt; sp.GetRequiredService&lt;T&gt;())</c>.
/// </summary>
public interface IStartupTask
{
    Task RunAsync(CancellationToken ct);
}
