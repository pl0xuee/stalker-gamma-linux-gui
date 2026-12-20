using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using StalkerGamma.Gui.Utilities;

namespace StalkerGamma.Gui.Services.Play;

/// <summary>The newest X-Ray engine log and what it says about the last crash.</summary>
/// <param name="Timestamp">When the game last wrote to the log.</param>
/// <param name="HasFatal">The log holds a crash (a FATAL ERROR block).</param>
/// <param name="Excerpt">The crash block, or the end of the log when there is none.</param>
public sealed record CrashReport(string Path, DateTimeOffset Timestamp, bool HasFatal, string Excerpt);

/// <summary>
/// Finds the game's own log (xray_&lt;user&gt;.log; the user is "steamuser" under Proton) and
/// pulls out the crash block that GAMMA support asks for.
/// </summary>
public sealed class CrashLogService(LogService log)
{
    public const int MaxFatalLines = 80;
    public const int TailLines = 40;

    // A crash is written at the end of the log; older lines don't change the excerpt.
    private const int MaxReadBytes = 1024 * 1024;

    /// <summary>
    /// Where Anomaly writes its logs: its own appdata folder, or GAMMA's overwrite folder when
    /// Mod Organizer's virtual file system catches files created while the game runs.
    /// </summary>
    public static IReadOnlyList<string> LogFolders(string anomaly, string gamma) =>
        [
            System.IO.Path.Join(anomaly, "appdata", "logs"),
            System.IO.Path.Join(new GammaLayout(gamma).OverwriteDir, "appdata", "logs"),
        ];

    /// <summary>The most recently written xray_*.log for this install, or null when there is none.</summary>
    public CrashReport? FindLatest(string anomaly, string gamma)
    {
        var newest = LogFolders(anomaly, gamma)
            .SelectMany(EnumerateLogs)
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .FirstOrDefault();
        if (newest is null)
        {
            return null;
        }
        try
        {
            return Read(newest.FullName);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.AppendFileOnly($"Could not read the game log {newest.FullName}: {e.Message}");
            return null;
        }
    }

    /// <summary>Reads one log. Throws IOException or UnauthorizedAccessException when it can't.</summary>
    public static CrashReport Read(string path)
    {
        var info = new FileInfo(path);
        var (hasFatal, excerpt) = Extract(ReadTail(path));
        return new CrashReport(path, new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero), hasFatal, excerpt);
    }

    /// <summary>
    /// The last crash in <paramref name="text"/>: from the line holding "FATAL ERROR" through the
    /// end of the "stack trace:" section, at most <see cref="MaxFatalLines"/> lines. Without a
    /// crash, the last <see cref="TailLines"/> lines.
    /// </summary>
    internal static (bool HasFatal, string Excerpt) Extract(string text)
    {
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        var start = Array.FindLastIndex(lines, l => l.Contains("FATAL ERROR", StringComparison.Ordinal));
        if (start < 0)
        {
            var end = LastNonBlank(lines, lines.Length);
            return (false, Join(lines, Math.Max(0, end - TailLines), end));
        }
        var limit = Math.Min(lines.Length, start + MaxFatalLines);
        var stop = limit;
        var trace = Array.FindIndex(
            lines,
            start,
            limit - start,
            l => l.TrimStart().StartsWith("stack trace:", StringComparison.OrdinalIgnoreCase)
        );
        if (trace >= 0)
        {
            // The frames follow after a blank line or two and end at the next blank line.
            var i = trace + 1;
            while (i < limit && string.IsNullOrWhiteSpace(lines[i]))
            {
                i++;
            }
            while (i < limit && !string.IsNullOrWhiteSpace(lines[i]))
            {
                i++;
            }
            stop = i;
        }
        return (true, Join(lines, start, LastNonBlank(lines, stop)));
    }

    /// <summary>
    /// The excerpt as a Discord message: a line naming the GAMMA version, the Proton build and
    /// when it happened, then the excerpt in a code block so Discord keeps its layout.
    /// </summary>
    public static string FormatForDiscord(CrashReport report, string? gammaCommit, string? protonName)
    {
        var header = string.Join(
            " · ",
            $"GAMMA {gammaCommit ?? "version unknown"}",
            protonName switch
            {
                null => "Proton not set",
                // Most build names already say so: "Proton 9.0", "GE-Proton9-20".
                _ when protonName.Contains("Proton", StringComparison.OrdinalIgnoreCase) => protonName,
                _ => $"Proton {protonName}",
            },
            report.Timestamp.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
        );
        // A stray fence in the log would end the code block early.
        var body = report.Excerpt.Replace("```", "'''", StringComparison.Ordinal);
        return $"{header}\n```\n{body}\n```";
    }

    private static IEnumerable<FileInfo> EnumerateLogs(string folder)
    {
        try
        {
            return Directory.Exists(folder) ? new DirectoryInfo(folder).GetFiles("xray_*.log") : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static string ReadTail(string path)
    {
        // The game may still have the log open for writing.
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var skip = Math.Max(0, stream.Length - MaxReadBytes);
        stream.Seek(skip, SeekOrigin.Begin);
        var buffer = new byte[stream.Length - skip];
        stream.ReadExactly(buffer);
        var from = 0;
        if (skip > 0)
        {
            // Start at a whole line (and a whole character).
            from = Array.IndexOf(buffer, (byte)'\n') + 1;
        }
        return Decode(buffer.AsSpan(from));
    }

    // The engine writes the Windows code page of the prefix, not UTF-8; Latin-1 keeps every
    // byte readable when the log isn't valid UTF-8.
    private static string Decode(ReadOnlySpan<byte> bytes)
    {
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(bytes);
        }
    }

    private static int LastNonBlank(string[] lines, int end)
    {
        while (end > 0 && string.IsNullOrWhiteSpace(lines[end - 1]))
        {
            end--;
        }
        return end;
    }

    private static string Join(string[] lines, int start, int end) =>
        string.Join('\n', lines[start..Math.Max(start, end)].Select(l => l.TrimEnd()));
}
