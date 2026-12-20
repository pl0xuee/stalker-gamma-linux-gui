using StalkerGamma.Gui.Services;

namespace StalkerGamma.Gui.Tests.Foundation;

public class AppAlertsServiceTests
{
    private readonly AppAlertsService _alerts = new();

    private static AppAlert Alert(string id, string title = "Title") =>
        new(id, AlertSeverity.Warning, title, "Message", [], Dismissible: true);

    [Fact]
    public void Set_AddsNewAlertsInOrder()
    {
        _alerts.Set(Alert("a"));
        _alerts.Set(Alert("b"));

        Assert.Equal(["a", "b"], _alerts.Alerts.Select(a => a.Id));
    }

    [Fact]
    public void Set_WithAnExistingId_ReplacesItInPlace()
    {
        _alerts.Set(Alert("a"));
        _alerts.Set(Alert("b"));

        _alerts.Set(Alert("a", "Updated"));

        Assert.Equal(["a", "b"], _alerts.Alerts.Select(a => a.Id));
        Assert.Equal("Updated", _alerts.Alerts[0].Title);
    }

    [Fact]
    public void Remove_TakesOutOnlyThatAlert_AndIgnoresUnknownIds()
    {
        _alerts.Set(Alert("a"));
        _alerts.Set(Alert("b"));

        _alerts.Remove("a");
        _alerts.Remove("missing");

        Assert.Equal(["b"], _alerts.Alerts.Select(a => a.Id));
    }

    [Fact]
    public void Actions_RunTheirCallback()
    {
        var ran = 0;
        var action = new AlertAction("Fix", () => ran++, Primary: true);

        action.Run();

        Assert.Equal(1, ran);
        Assert.True(action.Primary);
    }
}
