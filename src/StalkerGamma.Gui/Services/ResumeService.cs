using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Stalker.Gamma.Models;

namespace StalkerGamma.Gui.Services;

/// <summary>What a leftover resume.txt says it was written by.</summary>
public sealed record PendingResume(string Command, string Path);

/// <summary>What the GUI saved about an interrupted run, next to the CLI's resume.txt.</summary>
public sealed record ResumeRunOptions
{
    /// <summary>The run was a one-click install: Resume ends with Steam setup.</summary>
    public bool OneClick { get; init; }

    /// <summary><see cref="ResumeService.FullInstallCommand"/> or <see cref="ResumeService.UpdateApplyCommand"/>.</summary>
    public string Command { get; init; } = "";

    public InstallRunOptions? Install { get; init; }

    public UpdateRunOptions? Update { get; init; }

    public DateTimeOffset StartedUtc { get; init; }
}

[JsonSerializable(typeof(ResumeRunOptions))]
[JsonSourceGenerationOptions(WriteIndented = true)]
internal partial class ResumeRunOptionsCtx : JsonSerializerContext;

/// <summary>
/// Mirror of the CLI's ResumeUtility: a failed install/update leaves resume.txt in the GAMMA
/// folder and the next run with "resume" picks up where it stopped instead of re-downloading.
/// </summary>
public class ResumeService(LogService log)
{
    public const string FullInstallCommand = "full-install";
    public const string UpdateApplyCommand = "update apply";

    /// <summary>The resume file left behind in <paramref name="gamma"/>, or null if there is none.</summary>
    public PendingResume? Find(string? gamma)
    {
        if (string.IsNullOrWhiteSpace(gamma))
        {
            return null;
        }
        try
        {
            var path = ResumeState.GetPath(gamma);
            if (!File.Exists(path))
            {
                return null;
            }
            var command = File.ReadLines(path)
                .FirstOrDefault(x => x.StartsWith("# command: ", StringComparison.Ordinal))
                ?["# command: ".Length..]
                .Trim();
            return command is { Length: > 0 } ? new PendingResume(command, path) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Loads the previous run's state when <paramref name="resume"/> is set, else starts fresh.</summary>
    public async Task<ResumeState> LoadAsync(
        bool resume,
        string gamma,
        string command,
        CancellationToken ct
    )
    {
        var path = ResumeState.GetPath(gamma);
        if (!resume)
        {
            return new ResumeState { Command = command, FilePath = path };
        }
        if (!File.Exists(path))
        {
            log.Append($"No resume file found at {path}; starting from scratch.");
            return new ResumeState { Command = command, FilePath = path };
        }
        var state = await ResumeState.ReadAsync(path, ct);
        if (state.Command != command)
        {
            throw new ResumeStateException(
                $"The resume file was left by '{state.Command}', not '{command}'. Resume that one, or discard the resume file."
            );
        }
        log.Append($"Resuming from {path}");
        state.FilePath = path;
        return state;
    }

    /// <summary>Persist progress so the next run can continue after a failure.</summary>
    public void Write(ResumeState state, string gamma)
    {
        if (state.IsEmpty)
        {
            return;
        }
        var path = ResumeState.GetPath(gamma);
        try
        {
            state.Write(path);
            log.Append($"Progress saved to {path} — use Resume to continue where this left off.");
        }
        catch (Exception e)
        {
            log.Append($"Unable to write resume file {path}: {e.Message}");
        }
    }

    /// <summary>
    /// GUI-only sidecar next to resume.txt (whose CLI format is left untouched): the options the
    /// interrupted run used, and whether it was a one-click install that should end with Steam
    /// setup.
    /// </summary>
    public const string RunOptionsFileName = ".gui-resume.json";

    // Older builds marked a one-click run with this empty file; read once and replaced.
    private const string LegacyOneClickMarkerName = ".gui-oneclick-pending";

    /// <summary>The options saved for the interrupted run in <paramref name="gamma"/>, if any.</summary>
    public ResumeRunOptions? LoadRunOptions(string? gamma)
    {
        if (string.IsNullOrWhiteSpace(gamma))
        {
            return null;
        }
        var path = Path.Join(gamma, RunOptionsFileName);
        try
        {
            if (File.Exists(path))
            {
                return JsonSerializer.Deserialize(File.ReadAllText(path), ResumeRunOptionsCtx.Default.ResumeRunOptions);
            }
            if (File.Exists(Path.Join(gamma, LegacyOneClickMarkerName)))
            {
                var migrated = new ResumeRunOptions { OneClick = true, Command = FullInstallCommand };
                WriteRunOptions(gamma, migrated);
                return migrated;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            log.Append($"Could not read {path}: {e.Message}");
        }
        return null;
    }

    public void WriteRunOptions(string gamma, ResumeRunOptions options)
    {
        try
        {
            Directory.CreateDirectory(gamma);
            AtomicFile.WriteAllText(
                Path.Join(gamma, RunOptionsFileName),
                JsonSerializer.Serialize(options, ResumeRunOptionsCtx.Default.ResumeRunOptions)
            );
            TryDelete(Path.Join(gamma, LegacyOneClickMarkerName));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.Append($"Could not save the run's options: {e.Message}");
        }
    }

    /// <summary>Records that the run in <paramref name="gamma"/> should end with Steam setup.</summary>
    public void MarkOneClick(string gamma) =>
        WriteRunOptions(
            gamma,
            (LoadRunOptions(gamma) ?? new ResumeRunOptions { Command = FullInstallCommand }) with
            {
                OneClick = true,
            }
        );

    public bool IsOneClick(string? gamma) => LoadRunOptions(gamma)?.OneClick == true;

    public void ClearOneClick(string gamma)
    {
        if (LoadRunOptions(gamma) is { OneClick: true } options)
        {
            WriteRunOptions(gamma, options with { OneClick = false });
        }
    }

    /// <summary>Removes the run options when no resume.txt is left for them to describe.</summary>
    public void DeleteRunOptionsIfOrphaned(string gamma)
    {
        if (Find(gamma) is null)
        {
            TryDelete(Path.Join(gamma, RunOptionsFileName));
        }
    }

    /// <summary>Removes resume.txt and the run options saved with it.</summary>
    public void Delete(string gamma)
    {
        TryDelete(ResumeState.GetPath(gamma));
        TryDelete(Path.Join(gamma, RunOptionsFileName));
        TryDelete(Path.Join(gamma, LegacyOneClickMarkerName));
    }

    private void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.Append($"Could not delete {path}: {e.Message}");
        }
    }
}
