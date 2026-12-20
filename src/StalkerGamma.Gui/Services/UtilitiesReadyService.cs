using System;
using LibSevenZip;

namespace StalkerGamma.Gui.Services;

/// <summary>Checks the native libraries an engine operation needs before it starts.</summary>
public interface IUtilitiesReady
{
    (bool IsReady, string Reason) Check();
}

/// <summary>
/// Vendored from stalker-gamma-cli/Utilities/UtilitiesReady.cs: checks the native 7-Zip library
/// loads. libcurl-impersonate is only loaded when a ModDB request goes through curl, so a missing
/// one fails that request with the reason instead. unzip and tar are no longer used.
/// </summary>
public class UtilitiesReadyService : IUtilitiesReady
{
    public (bool IsReady, string Reason) Check()
    {
        try
        {
            SevenZipLibrary.Load();
            return (true, "");
        }
        catch (Exception e)
        {
            return (
                false,
                $"""
                7z: Not Ready ({e.Message})
                Install 7-Zip 23 or later, or set {SetupUtilitiesService.SevenZipPathVariable} to its 7z library
                """
            );
        }
    }
}
