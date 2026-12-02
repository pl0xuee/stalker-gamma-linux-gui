using System;
using System.Collections.Generic;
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
        "CurlException",
        "LibGit2SharpException",
        "TimeoutRejectedException",
        "BrokenCircuitException",
        "NoMirrorsAvailableException",
        "ModDbUtilityException",
    ];

    // Retrying these immediately won't help and may make ModDB's bot detection angrier.
    private static readonly HashSet<string> FatalTypeNames =
    [
        "CloudflareChallengeException",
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
            if (FatalTypeNames.Contains(name))
            {
                return false;
            }
            if (
                ex
                    is HttpRequestException
                        or SocketException
                        or TimeoutException
                        or OperationCanceledException
                || ex is IOException { InnerException: SocketException }
                || TransientTypeNames.Contains(name)
            )
            {
                transient = true;
            }
        }
        return transient;
    }

    private static IEnumerable<Exception> Flatten(Exception root)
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
