using Avalonia;
using Avalonia.Headless;
using StalkerGamma.Gui.Tests;

[assembly: AvaloniaTestApplication(typeof(TestAppBuilder))]

namespace StalkerGamma.Gui.Tests;

/// <summary>Boots the real <see cref="App"/> on Avalonia's headless platform for [AvaloniaFact] tests.</summary>
public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UseHeadless(new AvaloniaHeadlessPlatformOptions());
}
