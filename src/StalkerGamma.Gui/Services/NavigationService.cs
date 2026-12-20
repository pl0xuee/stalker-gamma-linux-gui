using System;
using System.Threading.Tasks;

namespace StalkerGamma.Gui.Services;

/// <summary>Every page of the app, by what it's for.</summary>
public enum PageKey
{
    Home,
    Install,
    Steam,
    Updates,
    Mods,
    Mo2Profiles,
    Tools,
    Settings,
}

/// <summary>
/// Moves the app between pages from anywhere (a button on one page that opens another, an alert
/// action). The shell registers itself as the host and decides whether a move happens, e.g. the
/// page being left may keep the player there.
/// </summary>
public sealed class NavigationService
{
    /// <summary>The page shown last, null before the first one.</summary>
    public PageKey? Current { get; private set; }

    /// <summary>The section asked for with <see cref="Current"/>.</summary>
    public string? CurrentSection { get; private set; }

    /// <summary>Raised after a page was shown.</summary>
    public event Action<PageKey, string?>? Navigated;

    /// <summary>
    /// Shows <paramref name="page"/>, scrolled to <paramref name="section"/> when given. Returns
    /// without waiting; use <see cref="NavigateAsync"/> to know whether it happened.
    /// </summary>
    public void Navigate(PageKey page, string? section = null) => _ = NavigateAsync(page, section);

    /// <summary>True when the page was shown, false when the shell kept the current one.</summary>
    public async Task<bool> NavigateAsync(PageKey page, string? section = null)
    {
        if (_host is not null && !await _host(page, section))
        {
            return false;
        }
        Current = page;
        CurrentSection = section;
        Navigated?.Invoke(page, section);
        return true;
    }

    /// <summary>
    /// Called once by the shell: <paramref name="host"/> shows the page and returns true, or
    /// returns false to stay where it is.
    /// </summary>
    public void SetHost(Func<PageKey, string?, Task<bool>> host) => _host = host;

    private Func<PageKey, string?, Task<bool>>? _host;
}
