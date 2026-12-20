namespace StalkerGamma.Gui.Services;

/// <summary>Choices for a full install, remembered between runs and saved with a resume.</summary>
/// <param name="Minimal">Only what's needed to play, skipping optional extras.</param>
/// <param name="SkipGithubDownloads">Reuse GitHub archives already in the download cache.</param>
/// <param name="SkipExtractOnHashMatch">Don't re-extract archives whose checksum hasn't changed.</param>
/// <param name="PreserveUserLtx">Keep the player's user.ltx (graphics and key settings).</param>
/// <param name="PreserveMcm">Keep the player's mod configuration menu settings.</param>
/// <param name="UseAnomalyMirror">Download Anomaly from the mirror instead of ModDB.</param>
/// <param name="UseGitRepoMirror">Download the GAMMA git repos from the mirror.</param>
/// <param name="AutoRetry">Retry after network errors, continuing where the run stopped.</param>
/// <param name="ModPackMakerPath">Offline: local modpack_maker_list file.</param>
/// <param name="ModListPath">Offline: local modlist.txt.</param>
/// <param name="Offline">Install from the download cache only.</param>
/// <param name="DownloadThreads">Overrides the profile's download count for this run.</param>
public sealed record InstallRunOptions(
    bool Minimal,
    bool SkipGithubDownloads,
    bool SkipExtractOnHashMatch,
    bool PreserveUserLtx,
    bool PreserveMcm,
    bool UseAnomalyMirror,
    bool UseGitRepoMirror,
    bool AutoRetry,
    string? ModPackMakerPath,
    string? ModListPath,
    bool Offline,
    int? DownloadThreads
);

/// <summary>Choices for applying GAMMA updates, remembered between runs and saved with a resume.</summary>
/// <param name="Minimal">Only what's needed to play, skipping optional extras.</param>
public sealed record UpdateRunOptions(
    bool PreserveUserLtx,
    bool PreserveMcm,
    bool UseGitRepoMirror,
    bool AutoRetry,
    int? DownloadThreads,
    bool Minimal = false
);
