using System.Net;
using System.Net.Sockets;
using LibCurlImpersonate;
using Stalker.Gamma.Services;
using StalkerGamma.Gui.Services;

namespace StalkerGamma.Gui.Tests.Foundation;

public class NetworkErrorsTests
{
    // NetworkErrors matches engine and Polly exceptions by type name only.
    private sealed class CloudflareChallengeException(string message) : Exception(message);

    // Stands in for StopInstallException subclasses a later engine sync may add.
    private sealed class FutureStopException() : StopInstallException("stop", new SocketException());

    private sealed class TimeoutRejectedException() : Exception("The operation didn't complete within the allowed timeout");

    [Fact]
    public void SocketError_IsTransient()
    {
        Assert.True(NetworkErrors.IsTransient(new SocketException((int)SocketError.ConnectionReset)));
    }

    [Fact]
    public void TransientErrorDeepInsideWrappers_IsFound()
    {
        var e = new InvalidOperationException(
            "install failed",
            new AggregateException(new ArgumentException("unrelated"), new IOException("read", new SocketException()))
        );

        Assert.True(NetworkErrors.IsTransient(e));
    }

    [Fact]
    public void FatalErrorAnywhereInTheTree_WinsOverTransient()
    {
        var e = new AggregateException(new SocketException(), new CloudflareChallengeException("challenge"));

        Assert.False(NetworkErrors.IsTransient(e));
    }

    [Fact]
    public void DnsFailureReportedByTheEngine_IsNotRetried()
    {
        var dns = new CurlDnsException(new CurlException(6, "https://www.moddb.com", "Could not resolve host"));

        Assert.False(NetworkErrors.IsTransient(new AggregateException(new IOException("download", dns))));
    }

    [Fact]
    public void AnyStopInstallSubclass_IsNotRetried()
    {
        Assert.False(NetworkErrors.IsTransient(new IOException("download", new FutureStopException())));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(HttpStatusCode.InternalServerError, true)]
    [InlineData(HttpStatusCode.BadGateway, true)]
    [InlineData(HttpStatusCode.RequestTimeout, true)]
    [InlineData(HttpStatusCode.TooManyRequests, true)]
    [InlineData(HttpStatusCode.NotFound, false)]
    [InlineData(HttpStatusCode.Forbidden, false)]
    public void HttpErrors_OnlyServerSideAndThrottlingAreTransient(HttpStatusCode? status, bool expected)
    {
        Assert.Equal(expected, NetworkErrors.IsTransient(new HttpRequestException("http", null, status)));
    }

    [Theory]
    [InlineData(6, true)] // couldn't resolve host
    [InlineData(28, true)] // timed out
    [InlineData(56, true)] // receive error
    [InlineData(60, false)] // bad peer certificate
    [InlineData(3, false)] // malformed URL
    public void CurlErrors_OnlyConnectionFailuresAreTransient(int code, bool expected)
    {
        Assert.Equal(expected, NetworkErrors.IsTransient(new CurlException(code, "https://example.invalid", "curl")));
    }

    [Theory]
    [InlineData("early EOF", true)]
    [InlineData("failed to resolve address for github.com", true)]
    [InlineData("object not found - no match for id", false)]
    public void GitErrors_AreJudgedByMessage(string message, bool expected)
    {
        Assert.Equal(expected, NetworkErrors.IsTransient(new LibGit2Sharp.LibGit2SharpException(message)));
    }

    [Fact]
    public void KnownTransientTypeName_IsTransient()
    {
        Assert.True(NetworkErrors.IsTransient(new TimeoutRejectedException()));
    }

    [Fact]
    public void LocalFailures_AreNotTransient()
    {
        Assert.False(NetworkErrors.IsTransient(new UnauthorizedAccessException("denied")));
        Assert.False(NetworkErrors.IsTransient(new IOException("No space left on device")));
        Assert.False(NetworkErrors.IsTransient(new InvalidDataException("bad archive")));
    }
}
