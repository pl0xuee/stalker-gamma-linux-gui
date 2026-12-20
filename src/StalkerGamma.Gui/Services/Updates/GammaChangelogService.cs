using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace StalkerGamma.Gui.Services.Updates;

/// <summary>One commit in a What's new list.</summary>
/// <param name="Message">The commit's headline (first line, or a merged pull request's title).</param>
public sealed record ChangelogCommit(string Sha, string Message, DateTimeOffset? Date)
{
    public string ShortSha => UpdateRows.ShortSha(Sha);

    public string DateText =>
        Date is { } d ? d.ToLocalTime().ToString("MMM d", CultureInfo.InvariantCulture) : "";
}

/// <summary>The commits between the installed and the latest version of one repository.</summary>
/// <param name="TotalCommits">All commits in the range; <see cref="Commits"/> holds the newest of them.</param>
/// <param name="CompareUrl">The range on GitHub, for reading the full list.</param>
public sealed record RepoChangelog(
    string Repo,
    int TotalCommits,
    IReadOnlyList<ChangelogCommit> Commits,
    string? CompareUrl
)
{
    public string CountText =>
        TotalCommits > Commits.Count
            ? $"{UpdateRows.Commits(TotalCommits)}, newest {Commits.Count} shown"
            : UpdateRows.Commits(TotalCommits);

    public bool HasCompareUrl => !string.IsNullOrEmpty(CompareUrl);
}

/// <summary>
/// What changed in a GAMMA repository since the installed commit, from GitHub's compare API.
/// Unauthenticated requests are limited to 60 an hour; when GitHub refuses or anything else goes
/// wrong the result is null and the page leaves the list out.
/// </summary>
public sealed class GammaChangelogService(IHttpClientFactory hcf, LogService log)
{
    public const int MaxCommits = 50;

    public async Task<RepoChangelog?> GetAsync(
        string owner,
        string repo,
        string installedSha,
        string head,
        CancellationToken ct
    )
    {
        var url =
            $"https://api.github.com/repos/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(repo)}/compare/{Uri.EscapeDataString(installedSha)}...{Uri.EscapeDataString(head)}";
        try
        {
            using var client = hcf.CreateClient(GuiHttp.ClientName);
            using var response = await client.GetAsync(url, ct);
            if (!response.IsSuccessStatusCode)
            {
                log.AppendFileOnly($"What's new for {repo}: GitHub answered {(int)response.StatusCode} {response.ReasonPhrase}");
                return null;
            }
            return Parse(repo, await response.Content.ReadAsStringAsync(ct));
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            log.AppendFileOnly($"What's new for {repo}: {e.Message}");
            return null;
        }
    }

    /// <summary>Reads a compare response; null when it isn't one.</summary>
    internal static RepoChangelog? Parse(string repo, string json, int maxCommits = MaxCommits)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (
                root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("commits", out var commits)
                || commits.ValueKind != JsonValueKind.Array
            )
            {
                return null;
            }
            // GitHub lists the range oldest first.
            var parsed = commits.EnumerateArray().Select(ReadCommit).OfType<ChangelogCommit>().ToList();
            var total =
                root.TryGetProperty("total_commits", out var t) && t.TryGetInt32(out var n) ? Math.Max(n, parsed.Count)
                : parsed.Count;
            var compareUrl =
                root.TryGetProperty("html_url", out var html) && html.ValueKind == JsonValueKind.String
                    ? html.GetString()
                    : null;
            parsed.Reverse();
            return new RepoChangelog(repo, total, [.. parsed.Take(maxCommits)], compareUrl);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static ChangelogCommit? ReadCommit(JsonElement element)
    {
        if (
            element.ValueKind != JsonValueKind.Object
            || !element.TryGetProperty("sha", out var sha)
            || sha.ValueKind != JsonValueKind.String
            || sha.GetString() is not { Length: > 0 } shaText
            || !element.TryGetProperty("commit", out var commit)
            || commit.ValueKind != JsonValueKind.Object
        )
        {
            return null;
        }
        var message =
            commit.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString()! : "";
        return new ChangelogCommit(shaText, Headline(message), ReadDate(commit, "committer") ?? ReadDate(commit, "author"));
    }

    private static DateTimeOffset? ReadDate(JsonElement commit, string who) =>
        commit.TryGetProperty(who, out var person)
        && person.ValueKind == JsonValueKind.Object
        && person.TryGetProperty("date", out var date)
        && date.ValueKind == JsonValueKind.String
        && DateTimeOffset.TryParse(date.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed)
            ? parsed
            : null;

    /// <summary>
    /// The first line, except for "Merge pull request #12 from someone/branch", where the pull
    /// request's title on a later line says what actually changed.
    /// </summary>
    internal static string Headline(string message)
    {
        var lines = message
            .Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.Length > 0)
            .ToList();
        if (lines.Count == 0)
        {
            return "No description";
        }
        return lines.Count > 1 && lines[0].StartsWith("Merge pull request", StringComparison.Ordinal)
            ? lines[1]
            : lines[0];
    }
}
