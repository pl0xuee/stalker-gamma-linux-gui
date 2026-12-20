using Avalonia;
using StalkerGamma.Gui.Models;
using StalkerGamma.Gui.Services.Shell;

namespace StalkerGamma.Gui.Tests.Shell;

public class WindowLayoutTests
{
    private static readonly PixelRect Screen = new(0, 0, 1920, 1050);

    [Fact]
    public void FirstRun_UsesTheDefaultSizeAndCentres()
    {
        var fitted = WindowLayout.Fit(new WindowPlacement(), Screen, 1);

        Assert.Equal(1160, fitted.Width);
        Assert.Equal(760, fitted.Height);
        Assert.Null(fitted.Position);
        Assert.False(fitted.Maximized);
    }

    [Fact]
    public void SavedPlacement_IsKeptWhenItFits()
    {
        var saved = new WindowPlacement { Width = 1300, Height = 900, X = 100, Y = 50, Maximized = true };

        var fitted = WindowLayout.Fit(saved, Screen, 1);

        Assert.Equal(new FittedPlacement(1300, 900, new PixelPoint(100, 50), true), fitted);
    }

    [Fact]
    public void TooSmall_GrowsToTheMinimum()
    {
        var fitted = WindowLayout.Fit(new WindowPlacement { Width = 400, Height = 300 }, Screen, 1);

        Assert.Equal(960, fitted.Width);
        Assert.Equal(640, fitted.Height);
    }

    [Fact]
    public void TooLarge_ShrinksToTheScreen()
    {
        var fitted = WindowLayout.Fit(new WindowPlacement { Width = 3000, Height = 2000 }, Screen, 1);

        Assert.Equal(1920, fitted.Width);
        Assert.Equal(1050, fitted.Height);
    }

    [Fact]
    public void ScreenSmallerThanTheMinimum_Wins()
    {
        var fitted = WindowLayout.Fit(new WindowPlacement(), new PixelRect(0, 0, 800, 600), 1);

        Assert.Equal(800, fitted.Width);
        Assert.Equal(600, fitted.Height);
    }

    [Fact]
    public void Scaling_ConvertsTheScreenToWindowUnits()
    {
        var fitted = WindowLayout.Fit(new WindowPlacement { Width = 2000, Height = 1200 }, new PixelRect(0, 0, 2560, 1440), 2);

        Assert.Equal(1280, fitted.Width);
        Assert.Equal(720, fitted.Height);
    }

    [Fact]
    public void OffScreenPosition_MovesBackOntoTheScreen()
    {
        var saved = new WindowPlacement { Width = 1000, Height = 700, X = 1800, Y = -200 };

        var fitted = WindowLayout.Fit(saved, Screen, 1);

        Assert.Equal(new PixelPoint(920, 0), fitted.Position);
    }

    [Fact]
    public void Position_StaysInsideAnOffsetWorkingArea()
    {
        var area = new PixelRect(1920, 30, 1920, 1050);
        var saved = new WindowPlacement { Width = 1000, Height = 700, X = 0, Y = 0 };

        var fitted = WindowLayout.Fit(saved, area, 1);

        Assert.Equal(new PixelPoint(1920, 30), fitted.Position);
    }

    [Fact]
    public void Position_AccountsForScaling()
    {
        var saved = new WindowPlacement { Width = 1000, Height = 700, X = 2000, Y = 1000 };

        var fitted = WindowLayout.Fit(saved, new PixelRect(0, 0, 2560, 1440), 2);

        Assert.Equal(new PixelPoint(560, 40), fitted.Position);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(0)]
    [InlineData(-5)]
    public void BrokenSizes_FallBackToTheDefault(double size)
    {
        var fitted = WindowLayout.Fit(new WindowPlacement { Width = size, Height = size }, Screen, 1);

        Assert.Equal(1160, fitted.Width);
        Assert.Equal(760, fitted.Height);
    }

    [Fact]
    public void ChooseArea_PicksTheMonitorTheWindowWasOn()
    {
        var left = new PixelRect(0, 0, 1920, 1080);
        var right = new PixelRect(1920, 0, 2560, 1440);
        var saved = new WindowPlacement { Width = 1160, Height = 760, X = 2200, Y = 100 };

        Assert.Equal(right, WindowLayout.ChooseArea([left, right], saved, 1, left));
    }

    [Fact]
    public void ChooseArea_FallsBackWithoutAPositionOrOverlap()
    {
        var left = new PixelRect(0, 0, 1920, 1080);
        var right = new PixelRect(1920, 0, 2560, 1440);

        Assert.Equal(left, WindowLayout.ChooseArea([left, right], new WindowPlacement(), 1, left));
        Assert.Equal(
            left,
            WindowLayout.ChooseArea([left, right], new WindowPlacement { X = 9000, Y = 9000 }, 1, left)
        );
    }

    [Theory]
    [InlineData(240, 760, 240)]
    [InlineData(50, 760, 120)]
    [InlineData(600, 700, 180)]
    [InlineData(600, 1000, 480)]
    [InlineData(240, 640, 120)]
    [InlineData(double.NaN, 760, 240)]
    [InlineData(0, 760, 240)]
    [InlineData(300, 100, 120)]
    public void LogPane_StaysBetweenItsMinimumAndWhatThePageNeeds(double height, double available, double expected) =>
        Assert.Equal(expected, WindowLayout.ClampLogPane(height, available), 3);
}
