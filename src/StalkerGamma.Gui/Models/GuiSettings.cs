using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using StalkerGamma.Gui.Services;

namespace StalkerGamma.Gui.Models;

/// <summary>
/// GUI-only preferences, kept in ~/.config/stalker-gamma/gui-settings.json next to (not inside)
/// the CLI's settings.json. Written with mode 0600 because it can hold a ModDB browser cookie.
/// </summary>
public sealed class GuiSettings
{
    /// <summary>Base URL of a stalker-gamma-cli-server that fetches ModDB links; null = download directly.</summary>
    public string? StalkerGammaServerUrl { get; set; }

    /// <summary>cf_clearance cookie copied from a browser, used to get past ModDB's browser check.</summary>
    public string? ModDbCookie { get; set; }

    /// <summary>User-Agent of the browser the cookie came from; ModDB checks they match.</summary>
    public string? ModDbUserAgent { get; set; }

    public bool CheckUpdatesOnStartup { get; set; } = true;

    public DateTimeOffset? LastGammaCheckUtc { get; set; }

    public int? LastGammaPendingCount { get; set; }

    public DateTimeOffset? LastAppCheckUtc { get; set; }

    /// <summary>The newer app release the last check found; null when it found none.</summary>
    public string? AvailableAppVersion { get; set; }

    public string? AvailableAppReleaseUrl { get; set; }

    /// <summary>That release's AppImage and checksum, so Settings can offer the update straight away.</summary>
    public string? AvailableAppAssetUrl { get; set; }

    public string? AvailableAppAssetSha256 { get; set; }

    /// <summary>App release the user chose to skip; no banner for it again.</summary>
    public string? DismissedAppVersion { get; set; }

    /// <summary>Desktop notification when a long operation finishes.</summary>
    public bool NotifyOnFinish { get; set; } = true;

    public WindowPlacement Window { get; set; } = new();

    public double LogPaneHeight { get; set; } = 240;

    public bool LogPaneOpen { get; set; }

    public bool InstallAdvancedExpanded { get; set; }

    /// <summary>Null = decide from the monitor's aspect ratio.</summary>
    public bool? UltrawideCardExpanded { get; set; }

    public bool DesktopIntegrationOffered { get; set; }

    /// <summary>Null = the default folder next to GAMMA.</summary>
    public string? BackupFolder { get; set; }

    public int BackupKeep { get; set; } = 10;

    public bool BackupBeforeUpdate { get; set; } = true;

    public InstallRunOptions? LastInstallOptions { get; set; }

    public UpdateRunOptions? LastUpdateOptions { get; set; }

    /// <summary>Steam shortcut choices per GAMMA install, keyed by the full GAMMA path.</summary>
    public Dictionary<string, SteamProfileChoice> Steam { get; set; } = [];

    /// <summary>Keys written by a newer version of the app, kept on save.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

public sealed class WindowPlacement
{
    public double? Width { get; set; }

    public double? Height { get; set; }

    public int? X { get; set; }

    public int? Y { get; set; }

    public bool Maximized { get; set; }
}

[JsonConverter(typeof(JsonStringEnumConverter<SteamLaunchMode>))]
public enum SteamLaunchMode
{
    /// <summary>Open MO2 so the player can pick a profile and press Run.</summary>
    Mo2Window,

    /// <summary>Start the game through MO2 without showing its window.</summary>
    StraightIn,
}

[JsonConverter(typeof(JsonStringEnumConverter<DxVariant>))]
public enum DxVariant
{
    Auto,
    Dx11Avx,
    Dx11,
    Dx10Avx,
    Dx10,
}

public sealed record SteamProfileChoice
{
    public string AppName { get; init; } = Services.Steam.SteamIntegrationService.DefaultAppName;

    /// <summary>Proton build's internal name, e.g. "GE-Proton9-20"; null = best available.</summary>
    public string? CompatToolInternalName { get; init; }

    /// <summary>Steam account (userdata folder) the shortcut belongs to; null = most recent.</summary>
    public string? SteamUserId { get; init; }

    public SteamLaunchMode LaunchMode { get; init; } = SteamLaunchMode.Mo2Window;

    public DxVariant DxVariant { get; init; } = DxVariant.Auto;

    public bool GameMode { get; init; }

    public bool MangoHud { get; init; }

    public bool ProtonLog { get; init; }

    public string? ExtraLaunchOptions { get; init; }

    /// <summary>Also install dx8vb and quartz into the prefix ("extra compatibility components").</summary>
    /// <remarks>
    /// A setter, not init: the JSON source generator sets every missing init-only property to its
    /// default, which would turn this off for choices saved before it existed.
    /// </remarks>
    public bool ExtraComponents { get; set; } = true;
}

[JsonSerializable(typeof(GuiSettings))]
[JsonSourceGenerationOptions(WriteIndented = true)]
public partial class GuiSettingsCtx : JsonSerializerContext;
