using PadForge.Domain;
using PadForge.Infrastructure.Windows;

namespace PadForge.UnitTests;

public sealed class DirectHidReportDecoderTests
{
    [Fact]
    public void MapButtons_MapsStandardButtonsAndHatDirections()
    {
        ushort[] usages = [1, 3, 5, 8, 9];

        var buttons = DirectHidReportDecoder.MapButtons(usages, hatValue: 2);

        Assert.True(buttons.HasFlag(GamepadButtons.A));
        Assert.True(buttons.HasFlag(GamepadButtons.X));
        Assert.True(buttons.HasFlag(GamepadButtons.LeftShoulder));
        Assert.True(buttons.HasFlag(GamepadButtons.Start));
        Assert.True(buttons.HasFlag(GamepadButtons.LeftThumb));
        Assert.True(buttons.HasFlag(GamepadButtons.DPadUp));
        Assert.True(buttons.HasFlag(GamepadButtons.DPadRight));
        Assert.False(buttons.HasFlag(GamepadButtons.B));
    }

    [Theory]
    [InlineData(32768u, 0, 0)]
    [InlineData(65535u, 255, 0)]
    [InlineData(0u, 0, 255)]
    public void DecodeCombinedZTrigger_MapsNeutralLeftAndRightExtremes(uint rawZ, byte expectedLeft, byte expectedRight)
    {
        var triggers = DirectHidReportDecoder.DecodeCombinedZTrigger(rawZ);

        Assert.Equal(expectedLeft, triggers.Left);
        Assert.Equal(expectedRight, triggers.Right);
    }

    [Fact]
    public void DecodeSignedAxis_MapsCenterMinMaxAndInvert()
    {
        Assert.Equal((short)0, DirectHidReportDecoder.DecodeSignedAxis(32768, false));
        Assert.Equal(short.MinValue, DirectHidReportDecoder.DecodeSignedAxis(0, false));
        Assert.Equal(short.MaxValue, DirectHidReportDecoder.DecodeSignedAxis(65535, false));
        Assert.Equal(short.MaxValue, DirectHidReportDecoder.DecodeSignedAxis(0, true));
        Assert.Equal(short.MinValue, DirectHidReportDecoder.DecodeSignedAxis(65535, true));
    }
}
