using System;

namespace StalkerGamma.Gui.Services.Mods;

/// <summary>
/// Whether Mod Organizer is open, for everything that edits its profile files. MO2 keeps
/// modlist.txt and its profiles in memory and writes them back when it closes or switches
/// profile, so a change made behind its back is silently undone.
/// </summary>
public sealed class Mo2Guard
{
    public const string RunningTitle = "Mod Organizer is open";

    public const string RunningMessage =
        "Close it to make changes here. It saves its own copy of your mods and profiles when it closes, so changes made now would be lost.";

    public Mo2Guard(GameProcessService processes)
        : this(() => processes.IsMo2Running) => processes.Changed += NotifyChanged;

    internal Mo2Guard(Func<bool> isMo2Running) => _isMo2Running = isMo2Running;

    public bool IsMo2Running => _isMo2Running();

    /// <summary>Raised on the UI thread when Mod Organizer opens or closes.</summary>
    public event Action? Changed;

    /// <exception cref="Mo2RunningException">Mod Organizer is open.</exception>
    public void ThrowIfRunning()
    {
        if (IsMo2Running)
        {
            throw new Mo2RunningException();
        }
    }

    internal void NotifyChanged() => Changed?.Invoke();

    private readonly Func<bool> _isMo2Running;
}

/// <summary>A write to Mod Organizer's files was refused because it is open.</summary>
public sealed class Mo2RunningException() : InvalidOperationException(Mo2Guard.RunningMessage);
