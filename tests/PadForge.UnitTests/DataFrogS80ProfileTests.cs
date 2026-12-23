using PadForge.Application.Services;
using PadForge.Domain;

namespace PadForge.UnitTests;

public sealed class DataFrogS80ProfileTests
{
    private static MappingProfile GetProfile() =>
        DefaultProfilesFactory.CreateSeedProfiles()
            .Single(p => p.ProfileId == DefaultProfilesFactory.DataFrogS80EFootballProfileId);

    [Theory]
    [InlineData(GamepadButtons.X, GamepadButtons.Y)]
    [InlineData(GamepadButtons.Y, GamepadButtons.X)]
    [InlineData(GamepadButtons.A, GamepadButtons.B)]
    [InlineData(GamepadButtons.B, GamepadButtons.A)]
    public void IndividualFaceButtons_SwapWithoutCascade(GamepadButtons input, GamepadButtons expected)
    {
        var engine = new DeterministicMappingEngine();
        var profile = GetProfile();

        var output = engine.Apply(new GamepadState(input, TriggerState.Neutral, ThumbstickState.Neutral), profile);

        Assert.Equal(expected, output.Buttons);
    }

    [Theory]
    [InlineData(GamepadButtons.X | GamepadButtons.Y, GamepadButtons.Y | GamepadButtons.X)]
    [InlineData(GamepadButtons.A | GamepadButtons.B, GamepadButtons.B | GamepadButtons.A)]
    [InlineData(GamepadButtons.A | GamepadButtons.X, GamepadButtons.B | GamepadButtons.Y)]
    [InlineData(GamepadButtons.B | GamepadButtons.Y, GamepadButtons.A | GamepadButtons.X)]
    [InlineData(GamepadButtons.A | GamepadButtons.B | GamepadButtons.X | GamepadButtons.Y, GamepadButtons.A | GamepadButtons.B | GamepadButtons.X | GamepadButtons.Y)]
    public void SimultaneousFaceButtons_ApplyAtomicallyWithoutCascade(GamepadButtons input, GamepadButtons expected)
    {
        var engine = new DeterministicMappingEngine();
        var profile = GetProfile();

        var output = engine.Apply(new GamepadState(input, TriggerState.Neutral, ThumbstickState.Neutral), profile);

        Assert.Equal(expected, output.Buttons);
    }

    [Fact]
    public void NonFaceControls_TriggersAndThumbsticks_RemainUnchanged()
    {
        var engine = new DeterministicMappingEngine();
        var profile = GetProfile();
        var nonFace = GamepadButtons.LeftShoulder | GamepadButtons.RightShoulder
            | GamepadButtons.Start | GamepadButtons.Back
            | GamepadButtons.LeftThumb | GamepadButtons.RightThumb
            | GamepadButtons.DPadUp | GamepadButtons.DPadDown | GamepadButtons.DPadLeft | GamepadButtons.DPadRight;
        var triggers = new TriggerState(190, 255);
        var sticks = new ThumbstickState(12345, -23456, 30000, -15000);

        var output = engine.Apply(new GamepadState(nonFace | GamepadButtons.X | GamepadButtons.A, triggers, sticks), profile);

        Assert.Equal(nonFace | GamepadButtons.Y | GamepadButtons.B, output.Buttons);
        Assert.Equal(triggers, output.Triggers);
        Assert.Equal(sticks, output.Thumbsticks);
    }

    [Fact]
    public void SwitchProVisualLabels_StayDistinctFromXboxLogicalInputs_AndNeverAlterRules()
    {
        var profile = GetProfile();
        var engine = new DeterministicMappingEngine();

        Assert.Equal("B", ControllerLayoutCatalog.GetDisplayLabel(LogicalInput.A, ControllerLayoutId.SwitchPro));
        Assert.Equal("A", ControllerLayoutCatalog.GetDisplayLabel(LogicalInput.B, ControllerLayoutId.SwitchPro));
        Assert.Equal("Y", ControllerLayoutCatalog.GetDisplayLabel(LogicalInput.X, ControllerLayoutId.SwitchPro));
        Assert.Equal("X", ControllerLayoutCatalog.GetDisplayLabel(LogicalInput.Y, ControllerLayoutId.SwitchPro));

        Assert.Equal("A", ControllerLayoutCatalog.GetDisplayLabel(LogicalInput.A, ControllerLayoutId.Xbox360));
        Assert.Equal("B", ControllerLayoutCatalog.GetDisplayLabel(LogicalInput.B, ControllerLayoutId.Xbox360));
        Assert.Equal("X", ControllerLayoutCatalog.GetDisplayLabel(LogicalInput.X, ControllerLayoutId.Xbox360));
        Assert.Equal("Y", ControllerLayoutCatalog.GetDisplayLabel(LogicalInput.Y, ControllerLayoutId.Xbox360));

        var result = engine.Apply(new GamepadState(GamepadButtons.X, TriggerState.Neutral, ThumbstickState.Neutral), profile);
        Assert.Equal(GamepadButtons.Y, result.Buttons);
        Assert.Equal("Data Frog S80 - eFootball", profile.Name);
        Assert.Equal(4, profile.ButtonRules.Count);
        Assert.Empty(profile.TriggerRules);
    }
}
