using System.Net.Http;
using System.Net.Sockets;
using LibCurlImpersonate;
using Stalker.Gamma.Models;
using Stalker.Gamma.Services;
using Stalker.Gamma.Utilities;
using StalkerGamma.Gui.Services;

namespace StalkerGamma.Gui.Tests.Foundation;

public class FailureAdvisorTests
{
    // Matched by type name, like the engine's own type.
    private sealed class CloudflareChallengeException(string message) : Exception(message);

    private sealed class ModDbBotDetectedException(string message) : Exception(message);

    private static UserFacingError Describe(Exception e) => FailureAdvisor.Describe(e);

    [Fact]
    public void Cloudflare_AsksForABrowserSessionAndCanResume()
    {
        var friendly = Describe(new InvalidOperationException("wrap", new CloudflareChallengeException("challenge")));

        Assert.Equal(FailureKind.Cloudflare, friendly.Kind);
        Assert.True(friendly.CanResume);
        Assert.Contains("Settings", friendly.Message);
    }

    [Fact]
    public void ModDbBotDetection_IsCloudflare()
    {
        Assert.Equal(FailureKind.Cloudflare, Describe(new ModDbBotDetectedException("bot")).Kind);
    }

    [Fact]
    public void MissingDependency_ShowsTheFirstLineOfTheReason()
    {
        var friendly = Describe(new MissingDependencyException("libcurl-impersonate not found\nsearched: /usr/lib"));

        Assert.Equal(FailureKind.MissingDependency, friendly.Kind);
        Assert.Equal("libcurl-impersonate not found", friendly.Message);
        Assert.False(friendly.CanResume);
    }

    [Fact]
    public void DllNotFound_IsAMissingDependency()
    {
        Assert.Equal(FailureKind.MissingDependency, Describe(new DllNotFoundException("libgit2")).Kind);
    }

    [Fact]
    public void ResumeStateMismatch_CantResume()
    {
        var friendly = Describe(new ResumeStateException("left by 'update apply'"));

        Assert.Equal(FailureKind.ResumeMismatch, friendly.Kind);
        Assert.False(friendly.CanResume);
    }

    [Fact]
    public void GameRunning_AsksToCloseTheGame()
    {
        var friendly = Describe(new GameRunningException("Anomaly is running"));

        Assert.Equal(FailureKind.GameRunning, friendly.Kind);
        Assert.Contains("Close", friendly.Message);
    }

    [Theory]
    [InlineData(28)]
    [InlineData(unchecked((int)0x80070070))]
    public void DiskFullErrorCodes_AreDiskFull(int hresult)
    {
        Assert.Equal(FailureKind.DiskFull, Describe(new IOException("write failed", hresult)).Kind);
    }

    [Fact]
    public void NoSpaceMessage_IsDiskFull()
    {
        Assert.Equal(FailureKind.DiskFull, Describe(new IOException("No space left on device : '/games'")).Kind);
    }

    [Fact]
    public void EngineDiskSpaceCheck_IsDiskFull()
    {
        Assert.Equal(FailureKind.DiskFull, Describe(new NotEnoughDiskSpaceException("need 40 GB")).Kind);
    }

    [Fact]
    public void AccessDenied_IsPermission()
    {
        var friendly = Describe(new AggregateException(new UnauthorizedAccessException("Access to '/games/gamma' is denied.")));

        Assert.Equal(FailureKind.Permission, friendly.Kind);
    }

    [Fact]
    public void CurlDns_IsDns()
    {
        var e = new CurlDnsException(new CurlException(6, "https://www.moddb.com", "Could not resolve host"));

        Assert.Equal(FailureKind.Dns, Describe(e).Kind);
    }

    [Fact]
    public void SocketHostNotFound_IsDns()
    {
        Assert.Equal(FailureKind.Dns, Describe(new HttpRequestException("x", new SocketException((int)SocketError.HostNotFound))).Kind);
    }

    [Fact]
    public void HttpNameResolution_IsDns()
    {
        var e = new HttpRequestException(HttpRequestError.NameResolutionError, "Name or service not known");

        Assert.Equal(FailureKind.Dns, Describe(e).Kind);
    }

    [Fact]
    public void ConnectionReset_IsNetwork()
    {
        var friendly = Describe(new IOException("read", new SocketException((int)SocketError.ConnectionReset)));

        Assert.Equal(FailureKind.Network, friendly.Kind);
        Assert.True(friendly.CanResume);
    }

    [Fact]
    public void Timeout_IsNetwork()
    {
        Assert.Equal(FailureKind.Network, Describe(new TimeoutException("slow")).Kind);
    }

    [Fact]
    public void HttpClientTimeout_IsNetwork()
    {
        var e = new TaskCanceledException("The request was canceled", new TimeoutException("100 seconds elapsing"));

        Assert.Equal(FailureKind.Network, Describe(e).Kind);
    }

    [Fact]
    public void Cancellation_IsCancelled()
    {
        Assert.Equal(FailureKind.Cancelled, Describe(new OperationCanceledException()).Kind);
    }

    [Fact]
    public void Unknown_UsesTheFirstLineOfTheFirstInnerError()
    {
        var friendly = Describe(new AggregateException(new FormatException("Bad modlist line 12\nat ...")));

        Assert.Equal(FailureKind.Unknown, friendly.Kind);
        Assert.Equal("Bad modlist line 12", friendly.Message);
        Assert.Contains("FormatException", friendly.Detail);
    }

    [Fact]
    public void Unknown_WithEmptyMessage_SaysSo()
    {
        Assert.Equal("No details were given.", Describe(new FormatException(" ")).Message);
    }

    [Fact]
    public void MissingAnomalyChecksums_SaysWhichFileAndHowToGetItBack()
    {
        var path = Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Games", "Anomaly", "tools", "checksums.md5");

        var friendly = Describe(new AggregateException(new AnomalyChecksumsMissingException(path)));

        Assert.Equal("Anomaly's checksum list is missing", friendly.Title);
        Assert.StartsWith("~/Games/Anomaly/tools/checksums.md5 is missing", friendly.Message, StringComparison.Ordinal);
        Assert.Contains("Reinstall Anomaly", friendly.Message, StringComparison.Ordinal);
        Assert.False(friendly.CanResume);
    }
}
