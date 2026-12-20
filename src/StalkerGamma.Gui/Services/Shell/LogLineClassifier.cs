using System.Text.RegularExpressions;

namespace StalkerGamma.Gui.Services.Shell;

/// <summary>How a log line is coloured in the activity log.</summary>
public enum LogLineKind
{
    Normal,
    Error,
    Warning,
    Success,
}

/// <summary>One entry of the activity log, split into its timestamp and text.</summary>
/// <param name="Time">"14:02:31", or empty when the line carried no timestamp.</param>
public sealed record LogLine(string Time, string Message, LogLineKind Kind)
{
    public bool HasTime => Time.Length > 0;

    public bool IsError => Kind == LogLineKind.Error;

    public bool IsWarning => Kind == LogLineKind.Warning;

    public bool IsSuccess => Kind == LogLineKind.Success;

    /// <summary>The line as LogService wrote it, for copying.</summary>
    public override string ToString() => HasTime ? $"[{Time}] {Message}" : Message;
}

/// <summary>
/// Colours log lines by what they report. Errors win over warnings, warnings over success, so
/// "Update failed: download finished with errors" reads as the failure it is.
/// </summary>
public static partial class LogLineClassifier
{
    /// <summary>Splits LogService's "[HH:mm:ss] text" format and classifies the text.</summary>
    public static LogLine Parse(string line)
    {
        var match = Stamped().Match(line);
        return match.Success
            ? new LogLine(match.Groups["time"].Value, match.Groups["text"].Value, Classify(match.Groups["text"].Value))
            : new LogLine("", line, Classify(line));
    }

    public static LogLineKind Classify(string text)
    {
        if (Error().IsMatch(text))
        {
            return LogLineKind.Error;
        }
        if (Warning().IsMatch(text))
        {
            return LogLineKind.Warning;
        }
        return Success().IsMatch(text) ? LogLineKind.Success : LogLineKind.Normal;
    }

    [GeneratedRegex(@"^\[(?<time>\d{2}:\d{2}:\d{2})\] ?(?<text>.*)$", RegexOptions.Singleline)]
    private static partial Regex Stamped();

    // "\w*Exception" catches type names such as HttpRequestException in pasted stack traces.
    [GeneratedRegex(@"\b(failed|errors?|unhandled|\w*exception)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Error();

    [GeneratedRegex(@"\bwarning\b", RegexOptions.IgnoreCase)]
    private static partial Regex Warning();

    // "OK" only in capitals: lower-case "ok" turns up inside ordinary sentences.
    [GeneratedRegex(@"\b(?i:finished|done)\b|\bOK\b")]
    private static partial Regex Success();
}
