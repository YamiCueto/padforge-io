using PadForge.Domain;
using PadForge.Infrastructure.Windows;

namespace PadForge.UnitTests;

public sealed class GameInputStateMapperTests
{
    [Fact]
    public void ToGamepadState_MapsSimultaneousIndependentTriggersAndAllButtons()
    {
        const uint allMask =
            GameInputStateMapper.Menu
            | GameInputStateMapper.View
            | GameInputStateMapper.ButtonA
            | GameInputStateMapper.ButtonB
            | GameInputStateMapper.ButtonX
            | GameInputStateMapper.ButtonY
            | GameInputStateMapper.DPadUp
            | GameInputStateMapper.DPadDown
            | GameInputStateMapper.DPadLeft
            | GameInputStateMapper.DPadRight
            | GameInputStateMapper.LeftShoulder
            | GameInputStateMapper.RightShoulder
            | GameInputStateMapper.LeftThumbstick
            | GameInputStateMapper.RightThumbstick;

        var state = GameInputStateMapper.ToGamepadState(
            allMask,
            leftTrigger: 1.0f,
            rightTrigger: 1.0f,
            leftThumbX: -1.0f,
            leftThumbY: 1.0f,
            rightThumbX: 0.5f,
            rightThumbY: -0.5f);

        Assert.Equal((byte)255, state.Triggers.Left);
        Assert.Equal((byte)255, state.Triggers.Right);
        Assert.True(state.Buttons.HasFlag(GamepadButtons.Start));
        Assert.True(state.Buttons.HasFlag(GamepadButtons.Back));
        Assert.True(state.Buttons.HasFlag(GamepadButtons.A));
        Assert.True(state.Buttons.HasFlag(GamepadButtons.B));
        Assert.True(state.Buttons.HasFlag(GamepadButtons.X));
        Assert.True(state.Buttons.HasFlag(GamepadButtons.Y));
        Assert.True(state.Buttons.HasFlag(GamepadButtons.DPadUp));
        Assert.True(state.Buttons.HasFlag(GamepadButtons.DPadDown));
        Assert.True(state.Buttons.HasFlag(GamepadButtons.DPadLeft));
        Assert.True(state.Buttons.HasFlag(GamepadButtons.DPadRight));
        Assert.True(state.Buttons.HasFlag(GamepadButtons.LeftShoulder));
        Assert.True(state.Buttons.HasFlag(GamepadButtons.RightShoulder));
        Assert.True(state.Buttons.HasFlag(GamepadButtons.LeftThumb));
        Assert.True(state.Buttons.HasFlag(GamepadButtons.RightThumb));
        Assert.Equal((short)-32767, state.Thumbsticks.LeftX);
        Assert.Equal((short)32767, state.Thumbsticks.LeftY);
        Assert.InRange(state.Thumbsticks.RightX, (short)16380, (short)16390);
        Assert.InRange(state.Thumbsticks.RightY, (short)-16390, (short)-16380);
    }

    [Theory]
    [InlineData(0.0f, 0.0f, 0, 0)]
    [InlineData(0.5f, 1.0f, 128, 255)]
    [InlineData(1.2f, -0.3f, 255, 0)]
    public void ToGamepadState_ClampsAndRoundsIndependentTriggers(
        float left,
        float right,
        byte expectedLeft,
        byte expectedRight)
    {
        var state = GameInputStateMapper.ToGamepadState(0, left, right, 0, 0, 0, 0);

        Assert.Equal(expectedLeft, state.Triggers.Left);
        Assert.Equal(expectedRight, state.Triggers.Right);
    }

    [Theory]
    [InlineData(@"\\?\USB#VID_045E&PID_028E#000000000001#{ec87f1e3-c13b-4100-b5f7-8b84d54260cb}", @"USB\VID_045E&PID_028E\000000000001")]
    [InlineData(@"\\?\USB#VID_045E&PID_028E#5&230b0289&0&7#{ec87f1e3-c13b-4100-b5f7-8b84d54260cb}", @"USB\VID_045E&PID_028E\5&230B0289&0&7")]
    [InlineData("", "")]
    public void ExtractInstanceIdFromPnpPath_NormalizesPathCorrectly(string pnpPath, string expected)
    {
        var result = GameInputStateMapper.ExtractInstanceIdFromPnpPath(pnpPath);

        Assert.Equal(expected, result);
    }
}
