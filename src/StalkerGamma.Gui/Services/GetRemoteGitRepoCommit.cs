using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace StalkerGamma.Gui.Services;

/// <summary>
/// Vendored from stalker-gamma-cli/Services/GetRemoteGitRepoCommit.cs, simplified: reads only the
/// commit sha from the GitHub API instead of deserializing the full commit DTO graph. Uses the
/// app's own client, which identifies the app to GitHub and doesn't retry a rate-limit refusal.
/// </summary>
public class GetRemoteGitRepoCommit(IHttpClientFactory hcf)
{
    /// <param name="branch">The branch or commit sha to get the latest commit of</param>
    public async Task<string?> ExecuteAsync(
        string owner,
        string repo,
        string branch,
        CancellationToken cancellationToken = default
    )
    {
        var json = await _httpClient.GetStringAsync(
            $"https://api.github.com/repos/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(repo)}/commits?per_page=1&sha={Uri.EscapeDataString(branch)}",
            cancellationToken
        );
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
        {
            return null;
        }
        return doc.RootElement[0].GetProperty("sha").GetString();
    }

    private readonly HttpClient _httpClient = hcf.CreateClient(GuiHttp.ClientName);
}
