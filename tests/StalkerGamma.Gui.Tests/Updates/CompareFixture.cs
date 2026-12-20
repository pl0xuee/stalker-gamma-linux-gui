namespace StalkerGamma.Gui.Tests.Updates;

/// <summary>A trimmed GitHub compare API response (GET /repos/{owner}/{repo}/compare/{base}...{head}).</summary>
internal static class CompareFixture
{
    public const string Json = """
        {
          "url": "https://api.github.com/repos/Grokitach/Stalker_GAMMA/compare/1111111aaaa...main",
          "html_url": "https://github.com/Grokitach/Stalker_GAMMA/compare/1111111aaaa...main",
          "status": "ahead",
          "ahead_by": 4,
          "behind_by": 0,
          "total_commits": 4,
          "commits": [
            {
              "sha": "a1b2c3d4e5f60718293a4b5c6d7e8f9012345678",
              "commit": {
                "author": { "name": "Grok", "date": "2026-06-01T09:30:00Z" },
                "committer": { "name": "GitHub", "date": "2026-06-01T10:00:00Z" },
                "message": "Rebalanced ammo prices\n\nTraders were selling 9x39 too cheaply."
              }
            },
            {
              "sha": "b2c3d4e5f60718293a4b5c6d7e8f901234567890",
              "commit": {
                "author": { "name": "Contributor", "date": "2026-06-03T18:00:00Z" },
                "message": "Merge pull request #412 from someone/fix-hud\n\nFix the HUD overlapping the compass"
              }
            },
            {
              "sha": "c3d4e5f60718293a4b5c6d7e8f9012345678901a",
              "commit": {
                "committer": { "name": "GitHub", "date": "not a date" },
                "message": ""
              }
            },
            {
              "sha": "d4e5f60718293a4b5c6d7e8f9012345678901ab2",
              "commit": {
                "committer": { "name": "GitHub", "date": "2026-06-05T08:15:00Z" },
                "message": "  Updated modlist  \r\n"
              }
            },
            { "sha": "", "commit": { "message": "no sha, skipped" } },
            { "sha": "e5f60718293a4b5c6d7e8f9012345678901ab2c3" }
          ]
        }
        """;
}
