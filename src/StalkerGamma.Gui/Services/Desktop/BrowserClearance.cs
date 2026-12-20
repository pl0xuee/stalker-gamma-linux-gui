using System;
using System.Collections.Generic;
using System.Linq;
using LibCurlImpersonate;

namespace StalkerGamma.Gui.Services.Desktop;

/// <summary>Whether a browser clearance can be saved; <see cref="Warnings"/> may still be set when it can.</summary>
public sealed record ClearanceCheck(string? Error, IReadOnlyList<string> Warnings)
{
    public bool IsValid => Error is null;
}

/// <summary>
/// Checks the two ways past ModDB's Cloudflare check before they're saved: a browser's
/// cf_clearance cookie with its User-Agent, or a stalker-gamma-cli-server address. The engine
/// can use only one of them at a time.
/// </summary>
public static class BrowserClearance
{
    public static ClearanceCheck Check(string? cookie, string? userAgent, string? serverUrl)
    {
        var hasCookie = !string.IsNullOrWhiteSpace(cookie);
        var hasUserAgent = !string.IsNullOrWhiteSpace(userAgent);
        if (!hasCookie && !hasUserAgent)
        {
            return new ClearanceCheck("Paste the cookie and the User-Agent first.", []);
        }
        if (!hasCookie)
        {
            return new ClearanceCheck("Paste the cf_clearance cookie too.", []);
        }
        if (!hasUserAgent)
        {
            return new ClearanceCheck("Paste your browser's User-Agent too; ModDB checks it matches the cookie.", []);
        }
        if (!string.IsNullOrWhiteSpace(serverUrl))
        {
            return new ClearanceCheck(
                "Clear the workaround server above first. Downloads can use the server or a browser clearance, not both.",
                []
            );
        }
        var agent = userAgent!.Trim();
        if (agent.StartsWith("User-Agent:", StringComparison.OrdinalIgnoreCase))
        {
            agent = agent["User-Agent:".Length..].TrimStart();
        }
        if (!agent.StartsWith("Mozilla/", StringComparison.Ordinal))
        {
            return new ClearanceCheck(
                "That doesn't look like a browser's User-Agent. It starts with \"Mozilla/5.0\".",
                []
            );
        }
        try
        {
            var session = BrowserSession.FromBrowser(userAgent, cookie!);
            return new ClearanceCheck(null, session.Warnings.Select(Sentence).ToList());
        }
        catch (ArgumentException e)
        {
            return new ClearanceCheck(Sentence(e.Message), []);
        }
    }

    /// <summary>Null when <paramref name="url"/> is empty or a usable server address.</summary>
    public static string? CheckServerUrl(string? url, bool clearanceSaved)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }
        if (
            !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || string.IsNullOrEmpty(uri.Host)
        )
        {
            return "Enter the server's full address, like http://localhost:5000.";
        }
        return clearanceSaved
            ? "Forget the browser clearance below first. Downloads can use the server or a browser clearance, not both."
            : null;
    }

    private static string Sentence(string message)
    {
        var text = message.Trim();
        return text.EndsWith('.') ? text : text + ".";
    }
}
