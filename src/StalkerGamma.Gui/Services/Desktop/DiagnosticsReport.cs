using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using StalkerGamma.Gui.Models;

namespace StalkerGamma.Gui.Services.Desktop;

/// <summary>What goes into "Copy diagnostics", gathered by the caller so the text can be tested.</summary>
public sealed record DiagnosticsInput(
    string AppVersion,
    string OsName,
    string ConfigDir,
    string SettingsPath,
    string GuiSettingsPath,
    string? LogPath,
    string? AppImagePath,
    CliProfile? ActiveProfile,
    bool UsesServer,
    bool HasClearance,
    IReadOnlyList<string> LogLines,
    IReadOnlyList<string> Secrets
);

/// <summary>
/// A plain-text report for bug reports: versions, OS, paths and the end of the log. Paths show
/// ~ for the home folder, and the ModDB cookie and server address are only reported as set or
/// not set, since anyone holding the cookie can pass ModDB's check as the player.
/// </summary>
public static class DiagnosticsReport
{
    public const int LogLineCount = 200;

    private const string Redacted = "[redacted]";

    public static string Build(DiagnosticsInput input, string home)
    {
        string Path(string? p) => p is null ? "(none)" : DisplayPath.Tilde(p, home);

        var text = new StringBuilder();
        text.AppendLine($"Stalker GAMMA GUI {input.AppVersion}");
        text.AppendLine($"Engine: stalker-gamma-cli {EngineInfo.Version} ({EngineInfo.ShortCommit})");
        text.AppendLine($"OS: {input.OsName}");
        text.AppendLine($"Running from: {(input.AppImagePath is null ? "a local build" : Path(input.AppImagePath))}");
        text.AppendLine();
        text.AppendLine($"Config folder: {Path(input.ConfigDir)}");
        text.AppendLine($"Settings: {Path(input.SettingsPath)}");
        text.AppendLine($"GUI settings: {Path(input.GuiSettingsPath)}");
        text.AppendLine($"Log: {Path(input.LogPath)}");
        text.AppendLine();
        if (input.ActiveProfile is { } p)
        {
            text.AppendLine($"Active profile: {p.ProfileName}");
            text.AppendLine($"  Anomaly: {Path(p.Anomaly)}");
            text.AppendLine($"  GAMMA: {Path(p.Gamma)}");
            text.AppendLine($"  Cache: {Path(p.Cache)}");
            text.AppendLine($"  MO2 profile: {p.Mo2Profile}");
            text.AppendLine($"  Download threads: {p.DownloadThreads}");
        }
        else
        {
            text.AppendLine("Active profile: none");
        }
        text.AppendLine($"Workaround server: {(input.UsesServer ? "set" : "not set")}");
        text.AppendLine($"ModDB browser clearance: {(input.HasClearance ? "set" : "not set")}");
        text.AppendLine();
        text.AppendLine($"Last {Math.Min(LogLineCount, input.LogLines.Count)} log lines:");
        foreach (var line in input.LogLines.TakeLast(LogLineCount))
        {
            text.AppendLine(Redact(line, input.Secrets));
        }
        return text.ToString();
    }

    private const int MinSecretLength = 8;

    /// <summary>
    /// The strings to keep out of the report: each value as saved, and for a Cookie header
    /// each cookie's value, since a log line may hold either form.
    /// </summary>
    public static IReadOnlyList<string> SecretsOf(params string?[] values)
    {
        var secrets = new List<string>();
        foreach (var value in values)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                continue;
            }
            var trimmed = value.Trim();
            secrets.Add(trimmed);
            foreach (var part in trimmed.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                var equals = part.IndexOf('=');
                secrets.Add(equals < 0 ? part : part[(equals + 1)..]);
            }
        }
        // Short values like "1" in "__cf_bm=x; v=1" would blank out unrelated text; real tokens
        // are long. Longest first, so a whole header is replaced before the values inside it.
        return secrets.Where(s => s.Length >= MinSecretLength).Distinct().OrderByDescending(s => s.Length).ToList();
    }

    /// <summary>PRETTY_NAME from /etc/os-release, e.g. "SteamOS"; null when it has none.</summary>
    internal static string? ParseOsRelease(string osRelease)
    {
        foreach (var raw in osRelease.Split('\n'))
        {
            var line = raw.Trim();
            if (!line.StartsWith("PRETTY_NAME=", StringComparison.Ordinal))
            {
                continue;
            }
            var value = line["PRETTY_NAME=".Length..].Trim();
            if (value.Length >= 2 && (value[0] is '"' or '\'') && value[^1] == value[0])
            {
                value = value[1..^1].Replace("\\\"", "\"", StringComparison.Ordinal);
            }
            return value.Length == 0 ? null : value;
        }
        return null;
    }

    public static string ReadOsName()
    {
        foreach (var path in new[] { "/etc/os-release", "/usr/lib/os-release" })
        {
            try
            {
                if (File.Exists(path) && ParseOsRelease(File.ReadAllText(path)) is { } name)
                {
                    return name;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return Environment.OSVersion.VersionString;
    }

    /// <summary>The last <see cref="LogLineCount"/> lines of the log file; empty when it can't be read.</summary>
    public static Task<IReadOnlyList<string>> ReadLogTailAsync(string? logPath) =>
        Task.Run<IReadOnlyList<string>>(() =>
        {
            if (logPath is null)
            {
                return [];
            }
            try
            {
                // The app keeps appending while this reads.
                using var stream = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var reader = new StreamReader(stream);
                var tail = new Queue<string>(LogLineCount + 1);
                while (reader.ReadLine() is { } line)
                {
                    tail.Enqueue(line);
                    if (tail.Count > LogLineCount)
                    {
                        tail.Dequeue();
                    }
                }
                return tail.ToList();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return [];
            }
        });

    private static string Redact(string line, IReadOnlyList<string> secrets)
    {
        foreach (var secret in secrets)
        {
            if (secret.Length >= 4)
            {
                line = line.Replace(secret, Redacted, StringComparison.Ordinal);
            }
        }
        return line;
    }
}
