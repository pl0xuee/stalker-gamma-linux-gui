using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Sockets;

namespace StalkerGamma.Gui.Services;

public enum FailureKind
{
    Cloudflare,
    Dns,
    Network,
    DiskFull,
    Permission,
    MissingDependency,
    ResumeMismatch,
    GameRunning,
    Cancelled,
    Unknown,
}

/// <summary>A failure explained for the player.</summary>
/// <param name="Title">Short headline, e.g. "The disk is full".</param>
/// <param name="Message">What happened and what to do, in plain words.</param>
/// <param name="Detail">The full technical error, for "Copy details" and bug reports.</param>
/// <param name="HelpUrl">A page that explains the fix, when there is one.</param>
/// <param name="CanResume">Whether pressing Resume after fixing the cause can continue the run.</param>
public sealed record UserFacingError(
    FailureKind Kind,
    string Title,
    string Message,
    string Detail,
    string? HelpUrl,
    bool CanResume
);

/// <summary>A required native library or tool is missing; the reason says which.</summary>
public sealed class MissingDependencyException(string reason) : Exception(reason);

/// <summary>Thrown by operations that can't run while Anomaly or MO2 is open.</summary>
public sealed class GameRunningException(string message) : InvalidOperationException(message);

/// <summary>
/// Turns an exception from the engine or the app into a <see cref="UserFacingError"/>. The engine
/// wraps errors in its own types, so the whole inner-exception tree is searched, and engine types
/// are matched by name so this doesn't depend on each library.
/// </summary>
public static class FailureAdvisor
{
    private const int EnospcErrno = 28;
    private const int WindowsDiskFull = unchecked((int)0x80070070);
    private const int WindowsHandleDiskFull = unchecked((int)0x80070027);

    public static UserFacingError Describe(Exception e)
    {
        var chain = NetworkErrors.Flatten(e).ToList();
        var detail = e.ToString();

        bool Has(params string[] typeNames) =>
            chain.Any(x => typeNames.Any(n => IsOrDerivesFrom(x.GetType(), n)));

        if (Has("CloudflareChallengeException", "ModDbBotDetectedException"))
        {
            return new UserFacingError(
                FailureKind.Cloudflare,
                "ModDB asked for a browser check",
                "ModDB wants to confirm a real browser is downloading. Open Settings > Network to add a browser session or a download server, then press Resume. Nothing downloaded so far is lost.",
                detail,
                null,
                CanResume: true
            );
        }
        if (Has(nameof(MissingDependencyException)) || chain.Any(x => x is DllNotFoundException))
        {
            return new UserFacingError(
                FailureKind.MissingDependency,
                "A required component is missing",
                FirstLine(chain.First(x => x is MissingDependencyException or DllNotFoundException).Message),
                detail,
                null,
                CanResume: false
            );
        }
        if (Has("ResumeStateException"))
        {
            return new UserFacingError(
                FailureKind.ResumeMismatch,
                "The saved progress belongs to a different task",
                "The unfinished run was an install and this is an update, or the other way round. Finish that one first, or discard its saved progress and start again.",
                detail,
                null,
                CanResume: false
            );
        }
        if (Has(nameof(GameRunningException)))
        {
            return new UserFacingError(
                FailureKind.GameRunning,
                "The game is running",
                "Close S.T.A.L.K.E.R. Anomaly and Mod Organizer, then try again.",
                detail,
                null,
                CanResume: true
            );
        }
        if (Has("NotEnoughDiskSpaceException") || chain.Any(IsDiskFull))
        {
            return new UserFacingError(
                FailureKind.DiskFull,
                "The disk is full",
                "There isn't enough free space to finish. Free up space on the drive that holds GAMMA and its download cache, then press Resume.",
                detail,
                null,
                CanResume: true
            );
        }
        if (chain.Any(x => x is UnauthorizedAccessException))
        {
            return new UserFacingError(
                FailureKind.Permission,
                "The app isn't allowed to write there",
                "A folder the app needs belongs to another user, often root after running something with sudo. Make sure your Anomaly, GAMMA and cache folders belong to you, then press Resume.",
                detail,
                null,
                CanResume: true
            );
        }
        if (Has("CurlDnsException") || chain.Any(IsDnsFailure))
        {
            return new UserFacingError(
                FailureKind.Dns,
                "Can't resolve download servers",
                "Your network couldn't look up the download servers. Check that you're online. If websites open in your browser, set your network's DNS servers to 1.1.1.1 and 8.8.8.8, then press Resume.",
                detail,
                null,
                CanResume: true
            );
        }
        // HttpClient reports its timeout as a cancellation wrapping a TimeoutException.
        if (e is OperationCanceledException { InnerException: not TimeoutException })
        {
            return new UserFacingError(
                FailureKind.Cancelled,
                "Cancelled",
                "Stopped before finishing. Press Resume to carry on where it stopped.",
                detail,
                null,
                CanResume: true
            );
        }
        if (chain.Any(x => x is TimeoutException) || NetworkErrors.IsTransient(e) || chain.Any(IsNetwork))
        {
            return new UserFacingError(
                FailureKind.Network,
                "The connection dropped",
                "A download was interrupted. Check your connection, then press Resume to carry on where it stopped.",
                detail,
                null,
                CanResume: true
            );
        }
        if (chain.OfType<AnomalyChecksumsMissingException>().FirstOrDefault() is { } checksums)
        {
            return new UserFacingError(
                FailureKind.Unknown,
                "Anomaly's checksum list is missing",
                checksums.Message,
                detail,
                null,
                CanResume: false
            );
        }
        return new UserFacingError(
            FailureKind.Unknown,
            "Something went wrong",
            FirstLine(Primary(e).Message),
            detail,
            null,
            CanResume: true
        );
    }

    private static bool IsOrDerivesFrom(Type? type, string name)
    {
        for (; type is not null; type = type.BaseType)
        {
            if (type.Name == name)
            {
                return true;
            }
        }
        return false;
    }

    private static bool IsDiskFull(Exception e) =>
        e is IOException io
        && (
            io.HResult is EnospcErrno or WindowsDiskFull or WindowsHandleDiskFull
            || io.Message.Contains("No space left on device", StringComparison.OrdinalIgnoreCase)
        );

    private static bool IsDnsFailure(Exception e) =>
        e is SocketException { SocketErrorCode: SocketError.HostNotFound or SocketError.TryAgain or SocketError.NoData }
        || e is HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError }
        || e is LibCurlImpersonate.CurlException { Code: 6 };

    private static bool IsNetwork(Exception e) =>
        e is HttpRequestException or SocketException or HttpIOException or LibCurlImpersonate.CurlException;

    // An aggregate's own message ("One or more errors occurred") says nothing; use its first error.
    private static Exception Primary(Exception e) =>
        e is AggregateException { InnerExceptions.Count: > 0 } agg ? Primary(agg.InnerExceptions[0]) : e;

    private static string FirstLine(string message)
    {
        var line = message.Split('\n', 2)[0].Trim();
        return line.Length == 0 ? "No details were given." : line;
    }
}
