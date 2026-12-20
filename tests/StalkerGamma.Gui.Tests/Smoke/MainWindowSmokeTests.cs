using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using StalkerGamma.Gui.ViewModels;
using StalkerGamma.Gui.Views;

namespace StalkerGamma.Gui.Tests.Smoke;

public class MainWindowSmokeTests
{
    [AvaloniaFact]
    public void MainWindow_Opens_AndRendersTheSelectedPage()
    {
        var vm = App.Services.GetRequiredService<MainViewModel>();
        var window = new MainWindow { DataContext = vm };

        window.Show();
        Dispatcher.UIThread.RunJobs();

        Assert.True(window.IsVisible);
        Assert.NotEmpty(vm.NavItems);
        var page = Assert.IsType<ViewModelBase>(vm.SelectedNavItem?.Page, exactMatch: false);
        Assert.Contains(
            window.GetVisualDescendants().OfType<UserControl>(),
            view => ReferenceEquals(view.DataContext, page)
        );
        window.Close();
    }
}
