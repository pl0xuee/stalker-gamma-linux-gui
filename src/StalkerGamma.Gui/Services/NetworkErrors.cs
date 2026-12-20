using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Net.Http;
using System.Net.Sockets;

namespace StalkerGamma.Gui.Services;

/// <summary>
/// Decides whether a failed install is worth retrying automatically: a dropped connection
/// (VPN server switch, Wi-Fi blip, ISP hiccup) as opposed to a bad path, full disk or a
/// broken archive. The engine wraps errors in its own exception types, so the whole
/// inner-exception tree is searched.
/// </summary>
public static class NetworkErrors
{
    // Matched by name so the GUI doesn't take a hard dependency on each library's types.
    private static readonly HashSet<string> TransientTypeNames =
    [
        "TimeoutRejectedException",
        "BrokenCircuitException",
        "NoMirrorsAvailableException",
        "ModDbUtilityException",
    ];

    // Retrying these immediately won't help and may make ModDB's bot detection angrier.
    // Base types count too: the engine's StopInstallException is abstract, so it is only ever
    // seen as a subclass (a Cloudflare challenge, DNS that can't resolve hosts).
    private static readonly HashSet<string> FatalTypeNames =
    [
        "CloudflareChallengeException",
        "CurlDnsException",
        "StopInstallException",
        "ModDbBotDetectedException",
        "ResumeStateException",
    ];

    /// <summary>
    /// True if <paramref name="e"/> looks like a transient network failure. Call only when the
    /// user did not cancel: an OperationCanceledException without a cancel request is an
    /// HTTP timeout.
    /// </summary>
    public static bool IsTransient(Exception e)
    {
        var transient = false;
        foreach (var ex in Flatten(e))
        {
            var name = ex.GetType().Name;
            if (IsFatal(ex.GetType()))
            {
                return false;
            }
            if (
                ex is SocketException or TimeoutException or OperationCanceledException or HttpIOException
                || ex is HttpRequestException http && IsTransientHttp(http)
                || ex is IOException { InnerException: SocketException }
                || ex is LibCurlImpersonate.CurlException curl && TransientCurlCodes.Contains(curl.Code)
                || name == "LibGit2SharpException" && LooksLikeNetwork(ex.Message)
                || TransientTypeNames.Contains(name)
            )
            {
                transient = true;
            }
        }
        return transient;
    }

    private static bool IsFatal(Type? type)
    {
        for (; type is not null; type = type.BaseType)
        {
            if (FatalTypeNames.Contains(type.Name))
            {
                return true;
            }
        }
        return false;
    }

    // A 404/403 is a dead link, not a dropped connection: retrying just wastes 3.5 minutes.
    private static bool IsTransientHttp(HttpRequestException e) =>
        e.StatusCode is null
        || (int)e.StatusCode >= 500
        || e.StatusCode is System.Net.HttpStatusCode.RequestTimeout or System.Net.HttpStatusCode.TooManyRequests;

    // CURLE_* codes for connection-level failures; certificate or URL errors won't fix themselves.
    private static readonly HashSet<int> TransientCurlCodes =
    [
        5, // COULDNT_RESOLVE_PROXY
        6, // COULDNT_RESOLVE_HOST
        7, // COULDNT_CONNECT
        16, // HTTP2
        18, // PARTIAL_FILE
        28, // OPERATION_TIMEDOUT
        35, // SSL_CONNECT_ERROR (handshake cut off mid-way)
        52, // GOT_NOTHING
        55, // SEND_ERROR
        56, // RECV_ERROR
        92, // HTTP2_STREAM
        95, // HTTP3
        96, // QUIC_CONNECT_ERROR
    ];

    // libgit2 has one exception type for everything, so tell network failures apart by message.
    private static bool LooksLikeNetwork(string message) =>
        new[] { "network", "connection", "timed out", "resolve", "socket", "ssl", "tls", "early eof", "unexpected eof" }
            .Any(k => message.Contains(k, StringComparison.OrdinalIgnoreCase));

    /// <summary>The exception and every inner and aggregated exception, outermost first.</summary>
    internal static IEnumerable<Exception> Flatten(Exception root)
    {
        var stack = new Stack<Exception>();
        stack.Push(root);
        var depth = 0;
        while (stack.Count > 0 && depth++ < 64)
        {
            var e = stack.Pop();
            yield return e;
            if (e is AggregateException agg)
            {
                foreach (var inner in agg.InnerExceptions)
                {
                    stack.Push(inner);
                }
            }
            else if (e.InnerException is { } inner)
            {
                stack.Push(inner);
            }
        }
    }
}
