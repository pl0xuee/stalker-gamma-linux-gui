using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;

namespace StalkerGamma.Gui.ViewModels;

public abstract class ViewModelBase : ObservableObject
{
}

/// <summary>A page the shell shows. The shell calls these as the player moves between pages.</summary>
public interface IPageViewModel
{
    /// <summary>
    /// The page was just shown. <paramref name="section"/> names a part of the page to bring
    /// into view, or is null for the top.
    /// </summary>
    Task OnNavigatedToAsync(string? section);

    /// <summary>False keeps the player on this page (e.g. after asking about unsaved changes).</summary>
    Task<bool> ConfirmLeaveAsync() => Task.FromResult(true);
}
