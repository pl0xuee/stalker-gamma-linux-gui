using StalkerGamma.Gui.Controls;
using StalkerGamma.Gui.Models;
using StalkerGamma.Gui.Services.Steam;
using StalkerGamma.Gui.ViewModels;

namespace StalkerGamma.Gui.Tests.Steam;

public sealed class SteamSetupViewModelHelpersTests
{
    [Theory]
    [InlineData(8, 8, "All 8 Windows components installed", StatusState.Ok)]
    [InlineData(0, 6, "No Windows components installed yet", StatusState.Warning)]
    [InlineData(4, 8, "4 of 8 Windows components installed", StatusState.Warning)]
    public void DescribeComponents_SaysHowManyAreIn(int installed, int total, string text, StatusState state)
    {
        Assert.Equal((text, state), SteamSetupViewModel.DescribeComponents(installed, total));
    }

    [Theory]
    [InlineData(true, "Automatic (DX11-AVX)")]
    [InlineData(false, "Automatic (DX11)")]
    public void RendererOptions_AutoSaysWhatItPicks(bool hasAvx, string auto)
    {
        var options = SteamSetupViewModel.RendererOptions(hasAvx);

        Assert.Equal(auto, options[0].Label);
        Assert.Equal(Enum.GetValues<DxVariant>(), options.Select(o => o.Variant));
    }

    [Fact]
    public void DescribeFailure_Timeout_KeepsItsOwnMessage()
    {
        var (title, message) = SteamSetupViewModel.DescribeFailure(
            "Steam setup didn't finish",
            new TimeoutException("Steam didn't close within 20 seconds.")
        );

        Assert.Equal("Steam setup didn't finish", title);
        Assert.Equal("Steam didn't close within 20 seconds.", message);
    }

    [Theory]
    [InlineData(StepState.Pending, StatusState.Pending)]
    [InlineData(StepState.Running, StatusState.Running)]
    [InlineData(StepState.Ok, StatusState.Ok)]
    [InlineData(StepState.Failed, StatusState.Failed)]
    [InlineData(StepState.Skipped, StatusState.Skipped)]
    [InlineData(StepState.Warning, StatusState.Warning)]
    public void SetupStep_MapsEveryState(StepState step, StatusState status)
    {
        Assert.Equal(status, SetupStep.ToStatus(step));
    }
}
