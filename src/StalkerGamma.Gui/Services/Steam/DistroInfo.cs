using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace StalkerGamma.Gui.Services.Steam;

public enum DistroFamily
{
    SteamOS,
    Bazzite,
    Arch,
    Fedora,
    Debian,
    Other,
}

/// <summary>
/// The Linux distribution from /etc/os-release, so install hints name the right package
/// manager. SteamOS and Bazzite come first: they report ID_LIKE arch and fedora but have
/// read-only system folders, so packages there come from the software center.
/// </summary>
public sealed record DistroInfo(string Id, IReadOnlyList<string> IdLike, string Name)
{
    public const string FlatpakInstallCommand = "flatpak install flathub com.github.Matoking.protontricks";

    public static DistroInfo Read()
    {
        foreach (var path in new[] { "/etc/os-release", "/usr/lib/os-release" })
        {
            try
            {
                return Parse(File.ReadAllText(path));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return new DistroInfo("linux", [], "Linux");
    }

    public static DistroInfo Parse(string osRelease)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var raw in osRelease.Split('\n'))
        {
            var line = raw.Trim();
            var eq = line.IndexOf('=');
            if (line.StartsWith('#') || eq <= 0)
            {
                continue;
            }
            values[line[..eq]] = line[(eq + 1)..].Trim().Trim('"', '\'');
        }
        var id = values.GetValueOrDefault("ID", "linux").ToLowerInvariant();
        var like = values
            .GetValueOrDefault("ID_LIKE", "")
            .ToLowerInvariant()
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var name = values.GetValueOrDefault("NAME") ?? values.GetValueOrDefault("PRETTY_NAME") ?? id;
        return new DistroInfo(id, like, name);
    }

    public DistroFamily Family =>
        Is("steamos") ? DistroFamily.SteamOS
        : Is("bazzite") ? DistroFamily.Bazzite
        : Is("arch") ? DistroFamily.Arch
        : Is("fedora") ? DistroFamily.Fedora
        : Is("debian") || Is("ubuntu") ? DistroFamily.Debian
        : DistroFamily.Other;

    /// <summary>The command that installs protontricks here, or null where the software center is the way.</summary>
    public string? ProtontricksInstallCommand =>
        Family switch
        {
            DistroFamily.SteamOS or DistroFamily.Bazzite => null,
            DistroFamily.Arch => "sudo pacman -S protontricks",
            DistroFamily.Fedora => "sudo dnf install protontricks",
            _ => FlatpakInstallCommand,
        };

    /// <summary>One sentence saying how to install protontricks.</summary>
    public string ProtontricksInstallHint =>
        ProtontricksInstallCommand is null
            ? "Install Protontricks from Discover, then press Check again."
            : "Install it with the command below, then press Check again.";

    /// <summary>The command that installs winetricks and cabextract, which native protontricks needs.</summary>
    public string WinetricksInstallCommand =>
        Family switch
        {
            DistroFamily.Arch => "sudo pacman -S winetricks cabextract",
            DistroFamily.Fedora => "sudo dnf install winetricks cabextract",
            DistroFamily.Debian => "sudo apt install winetricks cabextract",
            _ => FlatpakInstallCommand,
        };

    private bool Is(string family) => Id == family || IdLike.Contains(family);
}
