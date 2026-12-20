using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace StalkerGamma.Gui.Services.Steam;

/// <summary>Looks up commands on PATH and facts about the current user.</summary>
public static class HostCommands
{
    private const UnixFileMode AnyExecute =
        UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;

    /// <summary>Full path of the executable <paramref name="name"/> on PATH, or null.</summary>
    public static string? Find(string name, string? pathVariable = null)
    {
        foreach (var dir in (pathVariable ?? Environment.GetEnvironmentVariable("PATH") ?? "").Split(
            ':',
            StringSplitOptions.RemoveEmptyEntries
        ))
        {
            var candidate = Path.Join(dir, name);
            if (IsExecutable(candidate))
            {
                return candidate;
            }
        }
        return null;
    }

    public static bool IsExecutable(string path)
    {
        try
        {
            return File.Exists(path) && (OperatingSystem.IsWindows() || (File.GetUnixFileMode(path) & AnyExecute) != 0);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// The real user id, so pgrep and pkill only ever touch this user's Steam. Falls back to the
    /// user name, which pgrep -u also accepts.
    /// </summary>
    public static string CurrentUser()
    {
        try
        {
            foreach (var line in File.ReadLines("/proc/self/status"))
            {
                if (line.StartsWith("Uid:", StringComparison.Ordinal))
                {
                    var fields = line[4..].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                    if (fields.Length > 0)
                    {
                        return fields[0];
                    }
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return Environment.UserName;
    }

    public static string Home() => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>Single-quotes <paramref name="s"/> for a POSIX shell, so $, ` and " stay literal.</summary>
    public static string ShellQuote(string s) =>
        s.Length > 0 && s.AsSpan().IndexOfAnyExcept(SafeShellChars) < 0 ? s : "'" + s.Replace("'", "'\\''") + "'";

    /// <summary><paramref name="path"/> with the home folder shown as ~, for display.</summary>
    public static string Tilde(string path, string? home = null)
    {
        home ??= Home();
        if (string.IsNullOrEmpty(home) || home == "/")
        {
            return path;
        }
        home = Path.TrimEndingDirectorySeparator(home);
        if (path == home)
        {
            return "~";
        }
        return path.StartsWith(home + "/", StringComparison.Ordinal) ? "~" + path[home.Length..] : path;
    }

    /// <summary>The joined command line, each argument quoted only when it needs it.</summary>
    public static string Join(IEnumerable<string> args) => string.Join(' ', args.Select(ShellQuote));

    private static readonly SearchValues<char> SafeShellChars = SearchValues.Create(
        "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_-./=:,+@"
    );
}
