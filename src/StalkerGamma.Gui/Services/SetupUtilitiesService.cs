using System;
using System.IO;
using LibSevenZip;

namespace StalkerGamma.Gui.Services;

/// <summary>
/// Vendored from stalker-gamma-cli/Services/SetupUtilitiesService.cs: points the engine at the
/// bundled 7-Zip library next to the executable (resources/7z.so).
/// </summary>
public class SetupUtilitiesService
{
    public void Setup()
    {
        SevenZipLibrary.LibraryPath = Path.Join(
            ResourcesPath,
            OperatingSystem.IsWindows() ? "7z.dll" : "7z.so"
        );
    }

    private static readonly string ResourcesPath = Path.Join(
        Path.GetDirectoryName(AppContext.BaseDirectory),
        "resources"
    );
}
