using StalkerGamma.Gui.Services;

namespace StalkerGamma.Gui.Tests.Foundation;

public class NavigationServiceTests
{
    private readonly NavigationService _navigation = new();
    private readonly List<(PageKey, string?)> _shown = [];

    public NavigationServiceTests() => _navigation.Navigated += (page, section) => _shown.Add((page, section));

    [Fact]
    public async Task WithoutAHost_EveryMoveHappens()
    {
        Assert.Null(_navigation.Current);

        Assert.True(await _navigation.NavigateAsync(PageKey.Settings, "network"));

        Assert.Equal(PageKey.Settings, _navigation.Current);
        Assert.Equal("network", _navigation.CurrentSection);
        Assert.Equal([(PageKey.Settings, "network")], _shown);
    }

    [Fact]
    public async Task TheHostCanRefuseAMove()
    {
        _navigation.SetHost((page, _) => Task.FromResult(page != PageKey.Mods));
        await _navigation.NavigateAsync(PageKey.Install);

        Assert.False(await _navigation.NavigateAsync(PageKey.Mods));

        Assert.Equal(PageKey.Install, _navigation.Current);
        Assert.Equal([(PageKey.Install, (string?)null)], _shown);
    }

    [Fact]
    public async Task TheHostSeesThePageAndSection()
    {
        (PageKey, string?)? asked = null;
        _navigation.SetHost((page, section) =>
        {
            asked = (page, section);
            return Task.FromResult(true);
        });

        _navigation.Navigate(PageKey.Tools, "shaders");
        await Task.Yield();

        Assert.Equal((PageKey.Tools, "shaders"), asked);
        Assert.Equal(PageKey.Tools, _navigation.Current);
    }
}
