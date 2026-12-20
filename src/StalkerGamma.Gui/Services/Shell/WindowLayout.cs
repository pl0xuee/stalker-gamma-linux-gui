using System;
using System.Collections.Generic;
using Avalonia;
using StalkerGamma.Gui.Models;

namespace StalkerGamma.Gui.Services.Shell;

/// <summary>Where and how big to open the window.</summary>
/// <param name="Position">Top-left in screen pixels; null to centre it on the screen.</param>
public readonly record struct FittedPlacement(double Width, double Height, PixelPoint? Position, bool Maximized);

/// <summary>
/// Window and log pane geometry. Pure so the clamping can be tested without a screen: a saved
/// size from a bigger monitor, or a position on a monitor that's gone, must still open the
/// window fully visible.
/// </summary>
public static class WindowLayout
{
    public const double DefaultWidth = 1160;
    public const double DefaultHeight = 760;
    public const double MinWidth = 960;
    public const double MinHeight = 640;

    public const double LogPaneMinHeight = 120;
    public const double LogPaneDefaultHeight = 240;

    /// <summary>The log pane may take at most this share of the content column.</summary>
    public const double LogPaneMaxShare = 0.6;

    /// <summary>
    /// What the log pane leaves to the page above it: enough for the Mods page's header rows and
    /// a few rows of its list, which doesn't scroll as a page.
    /// </summary>
    public const double PageMinHeight = 520;

    /// <summary>
    /// The saved placement made to fit <paramref name="workingArea"/> (screen pixels, without
    /// panels and docks) at <paramref name="scaling"/>: sizes are clamped between the window
    /// minimum and the screen, and a saved position moves just enough to bring the window
    /// fully on screen.
    /// </summary>
    public static FittedPlacement Fit(WindowPlacement saved, PixelRect workingArea, double scaling)
    {
        if (scaling is <= 0 or double.NaN)
        {
            scaling = 1;
        }
        var screenWidth = workingArea.Width / scaling;
        var screenHeight = workingArea.Height / scaling;
        var width = FitLength(saved.Width, DefaultWidth, MinWidth, screenWidth);
        var height = FitLength(saved.Height, DefaultHeight, MinHeight, screenHeight);

        PixelPoint? position = null;
        if (saved is { X: { } x, Y: { } y })
        {
            var pixelWidth = (int)Math.Ceiling(width * scaling);
            var pixelHeight = (int)Math.Ceiling(height * scaling);
            position = new PixelPoint(
                ClampStart(x, pixelWidth, workingArea.X, workingArea.Width),
                ClampStart(y, pixelHeight, workingArea.Y, workingArea.Height)
            );
        }
        return new FittedPlacement(width, height, position, saved.Maximized);
    }

    /// <summary>
    /// The working area the saved window overlaps most, so it reopens on the monitor it was
    /// closed on; <paramref name="fallback"/> (the primary screen) when it overlaps none or has
    /// no saved position.
    /// </summary>
    public static PixelRect ChooseArea(IEnumerable<PixelRect> areas, WindowPlacement saved, double scaling, PixelRect fallback)
    {
        if (saved is not { X: { } x, Y: { } y })
        {
            return fallback;
        }
        var scale = scaling > 0 ? scaling : 1;
        var rect = new PixelRect(
            x,
            y,
            (int)Math.Ceiling((saved.Width ?? DefaultWidth) * scale),
            (int)Math.Ceiling((saved.Height ?? DefaultHeight) * scale)
        );
        var best = fallback;
        long bestOverlap = 0;
        foreach (var area in areas)
        {
            var overlap = area.Intersect(rect);
            long size = (long)overlap.Width * overlap.Height;
            if (size > bestOverlap)
            {
                best = area;
                bestOverlap = size;
            }
        }
        return best;
    }

    /// <summary>The log pane height kept between its minimum and <see cref="LogPaneMax"/>.</summary>
    public static double ClampLogPane(double height, double available)
    {
        if (double.IsNaN(height) || height <= 0)
        {
            height = LogPaneDefaultHeight;
        }
        return Math.Clamp(height, LogPaneMinHeight, LogPaneMax(available));
    }

    /// <summary>
    /// The tallest the log pane may be in a content column <paramref name="available"/> high: its
    /// share, less whatever the page needs to keep <see cref="PageMinHeight"/>, never under its minimum.
    /// </summary>
    public static double LogPaneMax(double available) =>
        Math.Max(LogPaneMinHeight, Math.Min(available * LogPaneMaxShare, available - PageMinHeight));

    private static double FitLength(double? saved, double fallback, double min, double screen)
    {
        var length = saved is { } value && double.IsFinite(value) && value > 0 ? value : fallback;
        if (!(screen > 0))
        {
            return Math.Max(length, min);
        }
        // A screen smaller than the minimum wins: a window bigger than the screen can't be used.
        return Math.Clamp(length, Math.Min(min, screen), screen);
    }

    private static int ClampStart(int start, int length, int areaStart, int areaLength)
    {
        var last = areaStart + Math.Max(0, areaLength - length);
        return Math.Clamp(start, areaStart, last);
    }
}
