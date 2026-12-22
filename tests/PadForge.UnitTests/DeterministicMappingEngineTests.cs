using PadForge.Application.Services;
using PadForge.Domain;

namespace PadForge.UnitTests;

public sealed class DeterministicMappingEngineTests
{
    private readonly DeterministicMappingEngine _engine = new();

    [Fact]
    public void Apply_IdentityProfile_PreservesStateUnchanged()
    {
        var input = new GamepadState(
            GamepadButtons.A | GamepadButtons.LeftShoulder,
            new TriggerState(120, 255),
            new ThumbstickState(1000, -2000, 3000, -4000));
        var profile = MappingProfile.Identity("id", "Identity", "loc:USB(2)");

        var output = _engine.Apply(input, profile);

        Assert.Equal(input, output);
    }

    [Fact]
    public void Apply_ButtonSwap_SwapsMappedButtonsAndPreservesUnmapped()
    {
        var input = new GamepadState(
            GamepadButtons.A | GamepadButtons.X,
            TriggerState.Neutral,
            ThumbstickState.Neutral);
        var profile = new MappingProfile(
            "swap",
            "Swap A/B",
            "loc:USB(2)",
            [
                new ButtonMappingRule(GamepadButtons.A, GamepadButtons.B),
                new ButtonMappingRule(GamepadButtons.B, GamepadButtons.A)
            ],
            []);

        var output = _engine.Apply(input, profile);

        Assert.Equal(GamepadButtons.B | GamepadButtons.X, output.Buttons);
    }

    [Fact]
    public void Apply_TriggerSwapWithThreshold_RespectsThresholdAndPreservesThumbsticks()
    {
        var input = new GamepadState(
            GamepadButtons.None,
            new TriggerState(50, 255),
            new ThumbstickState(111, 222, 333, 444));
        var profile = new MappingProfile(
            "triggers",
            "Swap Triggers",
            "loc:USB(2)",
            [],
            [
                new TriggerMappingRule(TriggerSource.Left, TriggerTarget.Right, ActivationThreshold: 100),
                new TriggerMappingRule(TriggerSource.Right, TriggerTarget.Left, ActivationThreshold: 10)
            ]);

        var output = _engine.Apply(input, profile);

        Assert.Equal((byte)255, output.Triggers.Left);
        Assert.Equal((byte)0, output.Triggers.Right);
        Assert.Equal(input.Thumbsticks, output.Thumbsticks);
    }
}
