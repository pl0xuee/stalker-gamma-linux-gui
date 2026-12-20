using Microsoft.Extensions.DependencyInjection;
using StalkerGamma.Gui.Models;
using StalkerGamma.Gui.Services;

namespace StalkerGamma.Gui.Tests.Foundation;

public sealed class Mo2ProfileServiceTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly ServiceProvider _sp = new ServiceCollection().AddGuiHttpClient().BuildServiceProvider();
    private readonly Mo2ProfileService _service;

    public Mo2ProfileServiceTests()
    {
        _service = new Mo2ProfileService(
            _sp.GetRequiredService<IHttpClientFactory>(),
            new LogService(_dir.Join("logs", "gui.log"))
        );
    }

    public void Dispose()
    {
        _sp.Dispose();
        _dir.Dispose();
    }

    private string Gamma => _dir.Join("gamma");

    private void WriteIni(string text = "[General]\nselected_profile=@ByteArray(G.A.M.M.A)\n") =>
        _dir.WriteFile("gamma/ModOrganizer.ini", text);

    [Fact]
    public void ListProfiles_IsEmptyWithoutGamma()
    {
        Assert.Empty(_service.ListProfiles(Gamma));
    }

    [Fact]
    public void ListProfiles_ListsFoldersSorted()
    {
        _dir.WriteFile("gamma/profiles/b/modlist.txt");
        _dir.WriteFile("gamma/profiles/A/modlist.txt");

        Assert.Equal(["A", "b"], _service.ListProfiles(Gamma));
    }

    [Fact]
    public void GetSelectedProfile_ReadsTheIni()
    {
        Assert.Null(_service.GetSelectedProfile(Gamma));
        WriteIni();

        Assert.Equal("G.A.M.M.A", _service.GetSelectedProfile(Gamma));
    }

    [Fact]
    public async Task SetSelectedProfile_AddsTheKeyWhenMissing()
    {
        WriteIni("[General]\ngameName=STALKER Anomaly\n");

        await _service.SetSelectedProfileAsync(Gamma, "Hardcore", TestContext.Current.CancellationToken);

        Assert.Equal("Hardcore", _service.GetSelectedProfile(Gamma));
    }

    [Fact]
    public async Task SetSelectedProfile_RejectsUnsafeNames()
    {
        WriteIni();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            _service.SetSelectedProfileAsync(Gamma, "../evil", TestContext.Current.CancellationToken)
        );
        Assert.Equal("G.A.M.M.A", _service.GetSelectedProfile(Gamma));
    }

    [Fact]
    public async Task SetSelectedProfile_NeedsTheIni()
    {
        await Assert.ThrowsAsync<FileNotFoundException>(() =>
            _service.SetSelectedProfileAsync(Gamma, "G.A.M.M.A", TestContext.Current.CancellationToken)
        );
    }

    [Fact]
    public async Task SetActiveProfile_DoesNothingBeforeGammaIsInstalled()
    {
        await _service.SetActiveProfileAsync(
            new CliProfile { Gamma = Gamma },
            TestContext.Current.CancellationToken
        );

        Assert.False(Directory.Exists(Gamma));
    }

    [Fact]
    public async Task SetActiveProfile_SelectsAnExistingMo2Profile()
    {
        WriteIni();
        _dir.WriteFile("gamma/profiles/Custom/modlist.txt", "+mod\n");

        await _service.SetActiveProfileAsync(
            new CliProfile { Gamma = Gamma, Mo2Profile = "Custom" },
            TestContext.Current.CancellationToken
        );

        Assert.Equal("Custom", _service.GetSelectedProfile(Gamma));
        Assert.Equal("+mod\n", File.ReadAllText(_dir.Join("gamma/profiles/Custom/modlist.txt")));
    }
}
