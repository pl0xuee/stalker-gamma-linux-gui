using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using StalkerGamma.Gui.Controls;
using StalkerGamma.Gui.Services;
using StalkerGamma.Gui.ViewModels;
using StalkerGamma.Gui.Views;

namespace StalkerGamma.Gui.Tests.Smoke;

/// <summary>
/// Opens the real window on the shared app and walks every page. These tests only look at what
/// a player would see (which view is on screen, whether it's enabled), so the shell and the
/// pages can change their insides without breaking them.
/// </summary>
public class PageSmokeTests
{
    public static TheoryData<PageKey, Type> Pages =>
        new()
        {
            { PageKey.Home, typeof(HomeViewModel) },
            { PageKey.Install, typeof(InstallViewModel) },
            { PageKey.Steam, typeof(SteamSetupViewModel) },
            { PageKey.Updates, typeof(UpdatesViewModel) },
            { PageKey.Mods, typeof(ModsViewModel) },
            { PageKey.Mo2Profiles, typeof(Mo2ProfilesViewModel) },
            { PageKey.Tools, typeof(ToolsViewModel) },
            { PageKey.Settings, typeof(SettingsViewModel) },
        };

    [AvaloniaTheory]
    [MemberData(nameof(Pages))]
    public async Task EveryPage_RendersItsOwnView(PageKey page, Type viewModelType)
    {
        var window = OpenWindow();
        try
        {
            Assert.True(await Navigation.NavigateAsync(page));
            Dispatcher.UIThread.RunJobs();

            var viewModel = App.Services.GetRequiredService(viewModelType);
            var view = FindView(window, viewModel);
            Assert.NotNull(view);
            Assert.Equal(viewModelType.Name.Replace("ViewModel", "View", StringComparison.Ordinal), view.GetType().Name);
            // A view model without a template is shown as its type name.
            Assert.DoesNotContain(
                window.GetVisualDescendants().OfType<TextBlock>(),
                t => t.Text is { } text && text.Contains(viewModelType.FullName!, StringComparison.Ordinal)
            );
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Rail_ListsEveryPageOnce_InJourneyOrder()
    {
        var shell = App.Services.GetRequiredService<MainViewModel>();

        Assert.Equal(
            [
                PageKey.Home,
                PageKey.Install,
                PageKey.Steam,
                PageKey.Updates,
                PageKey.Mods,
                PageKey.Mo2Profiles,
                PageKey.Tools,
                PageKey.Settings,
            ],
            shell.NavItems.Select(n => n.Key)
        );
        Assert.All(shell.NavItems, n => Assert.NotNull(n.Geometry));
        Assert.All(shell.NavItems, n => Assert.False(string.IsNullOrWhiteSpace(n.Hint)));
    }

    [AvaloniaFact]
    public async Task ReturningToAPage_ShowsTheSameViewInstance()
    {
        var window = OpenWindow();
        try
        {
            var install = App.Services.GetRequiredService<InstallViewModel>();
            await Navigation.NavigateAsync(PageKey.Install);
            Dispatcher.UIThread.RunJobs();
            var first = FindView(window, install);

            await Navigation.NavigateAsync(PageKey.Tools);
            Dispatcher.UIThread.RunJobs();
            await Navigation.NavigateAsync(PageKey.Install);
            Dispatcher.UIThread.RunJobs();

            Assert.NotNull(first);
            Assert.Same(first, FindView(window, install));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void PageTemplate_BuildsAFreshView_WhileTheCachedOneIsShownElsewhere()
    {
        var template = new PageTemplate
        {
            Template = new Avalonia.Controls.Templates.FuncDataTemplate<ToolsViewModel>((_, _) => new ToolsView()),
        };
        var viewModel = App.Services.GetRequiredService<ToolsViewModel>();

        var first = template.Build(viewModel);
        var host = new ContentControl { Content = first };
        var second = template.Build(viewModel);
        host.Content = null;
        var third = template.Build(viewModel);

        Assert.NotNull(first);
        Assert.NotSame(first, second);
        Assert.Same(second, third);
        Assert.False(template.Match(null));
        Assert.False(template.Match(new object()));
    }

    [AvaloniaFact]
    public async Task InstallPage_WithoutAProfile_SaysSo()
    {
        var settings = App.Services.GetRequiredService<SettingsService>();
        Assert.SkipUnless(settings.ActiveProfile is null, "Another test left an active profile in the shared app.");
        var window = OpenWindow();
        try
        {
            await Navigation.NavigateAsync(PageKey.Install);
            Dispatcher.UIThread.RunJobs();

            var view = FindView(window, App.Services.GetRequiredService<InstallViewModel>());
            Assert.NotNull(view);
            Assert.Contains(
                VisibleTexts(view),
                text => text.Contains("profile", StringComparison.OrdinalIgnoreCase)
            );
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task WhileAnOperationRuns_PagesThatEditFilesInUseAreLocked()
    {
        var runner = App.Services.GetRequiredService<OperationRunner>();
        var window = OpenWindow();
        var gate = new TaskCompletionSource();
        var run = runner.RunAsync("Smoke test", (_, ct) => gate.Task.WaitAsync(ct), usesEngine: false);
        try
        {
            Dispatcher.UIThread.RunJobs();

            foreach (var (page, locked) in new[]
            {
                (PageKey.Mods, true),
                (PageKey.Mo2Profiles, true),
                (PageKey.Settings, true),
                (PageKey.Install, false),
                (PageKey.Home, false),
            })
            {
                await Navigation.NavigateAsync(page);
                Dispatcher.UIThread.RunJobs();
                var view = FindView(window, PageViewModel(page));
                Assert.NotNull(view);
                Assert.True(view.IsEffectivelyEnabled != locked, $"{page} should be {(locked ? "locked" : "usable")}");
            }

            gate.SetResult();
            await run;
            Dispatcher.UIThread.RunJobs();
            await Navigation.NavigateAsync(PageKey.Mods);
            Dispatcher.UIThread.RunJobs();
            Assert.True(FindView(window, PageViewModel(PageKey.Mods))?.IsEffectivelyEnabled, "Mods should unlock when the run ends");
        }
        finally
        {
            gate.TrySetResult();
            await run;
            window.Close();
        }
    }

    private static NavigationService Navigation => App.Services.GetRequiredService<NavigationService>();

    private static object PageViewModel(PageKey page) =>
        App.Services.GetRequiredService<MainViewModel>().NavItems.Single(n => n.Key == page).Page;

    private static MainWindow OpenWindow()
    {
        var window = new MainWindow { DataContext = App.Services.GetRequiredService<MainViewModel>() };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static UserControl? FindView(MainWindow window, object viewModel) =>
        window
            .GetVisualDescendants()
            .OfType<UserControl>()
            .FirstOrDefault(v => ReferenceEquals(v.DataContext, viewModel) && v.IsEffectivelyVisible);

    private static IEnumerable<string> VisibleTexts(Control root) =>
        root.GetVisualDescendants()
            .OfType<Control>()
            .Where(c => c.IsEffectivelyVisible)
            .SelectMany(c =>
                c switch
                {
                    TextBlock t => [t.Text],
                    Callout callout => [callout.Title, callout.Message],
                    EmptyState empty => [empty.Title, empty.Message],
                    _ => Array.Empty<string?>(),
                }
            )
            .OfType<string>();
}
