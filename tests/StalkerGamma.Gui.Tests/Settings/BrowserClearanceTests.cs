using StalkerGamma.Gui.Services.Desktop;

namespace StalkerGamma.Gui.Tests.Settings;

public class BrowserClearanceTests
{
    private const string Firefox = "Mozilla/5.0 (X11; Linux x86_64; rv:135.0) Gecko/20100101 Firefox/135.0";

    [Theory]
    [InlineData("abc123", Firefox)]
    [InlineData("cf_clearance=abc123; other=1", Firefox)]
    [InlineData("Cookie: cf_clearance=abc123", "User-Agent: " + Firefox)]
    public void Cookie_and_browser_user_agent_are_accepted(string cookie, string userAgent)
    {
        var check = BrowserClearance.Check(cookie, userAgent, serverUrl: null);

        Assert.True(check.IsValid, check.Error);
    }

    [Theory]
    [InlineData("", "", "Paste the cookie and the User-Agent first.")]
    [InlineData("  ", Firefox, "Paste the cf_clearance cookie too.")]
    [InlineData("abc123", null, "Paste your browser's User-Agent too; ModDB checks it matches the cookie.")]
    public void Missing_halves_are_named(string? cookie, string? userAgent, string error) =>
        Assert.Equal(error, BrowserClearance.Check(cookie, userAgent, null).Error);

    [Theory]
    [InlineData("curl/8.5.0")]
    [InlineData("Firefox 135")]
    [InlineData("cf_clearance=abc123")]
    public void Something_other_than_a_browser_user_agent_is_refused(string userAgent)
    {
        var check = BrowserClearance.Check("abc123", userAgent, null);

        Assert.False(check.IsValid);
        Assert.Contains("Mozilla/5.0", check.Error);
    }

    [Fact]
    public void Clearance_is_refused_while_a_workaround_server_is_set()
    {
        var check = BrowserClearance.Check("abc123", Firefox, "http://localhost:5000");

        Assert.False(check.IsValid);
        Assert.StartsWith("Clear the workaround server", check.Error);
    }

    [Fact]
    public void A_cookie_without_cf_clearance_is_saved_with_a_warning()
    {
        var check = BrowserClearance.Check("session=1; other=2", Firefox, null);

        Assert.True(check.IsValid);
        var warning = Assert.Single(check.Warnings);
        Assert.Contains("cf_clearance", warning);
        Assert.EndsWith(".", warning);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("http://localhost:5000")]
    [InlineData("https://gamma.example.org/")]
    public void Empty_or_full_server_addresses_are_accepted(string? url) =>
        Assert.Null(BrowserClearance.CheckServerUrl(url, clearanceSaved: false));

    [Theory]
    [InlineData("localhost:5000")]
    [InlineData("ftp://example.org")]
    [InlineData("not a url")]
    [InlineData("/srv/gamma")]
    public void Partial_server_addresses_are_refused(string url) =>
        Assert.Equal(
            "Enter the server's full address, like http://localhost:5000.",
            BrowserClearance.CheckServerUrl(url, clearanceSaved: false)
        );

    [Fact]
    public void Server_is_refused_while_a_clearance_is_saved() =>
        Assert.StartsWith(
            "Forget the browser clearance below first",
            BrowserClearance.CheckServerUrl("http://localhost:5000", clearanceSaved: true)
        );
}
