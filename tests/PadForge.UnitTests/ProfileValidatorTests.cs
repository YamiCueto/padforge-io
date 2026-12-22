using PadForge.Application.Services;
using PadForge.Domain;

namespace PadForge.UnitTests;

public sealed class ProfileValidatorTests
{
    [Fact]
    public void Validate_ValidSwapProfile_HasNoErrorsOrConflicts()
    {
        var profile = new MappingProfile(
            "swap",
            "Swap",
            string.Empty,
            [
                new ButtonMappingRule(GamepadButtons.A, GamepadButtons.B),
                new ButtonMappingRule(GamepadButtons.B, GamepadButtons.A)
            ],
            [
                new TriggerMappingRule(TriggerSource.Left, TriggerTarget.Right),
                new TriggerMappingRule(TriggerSource.Right, TriggerTarget.Left)
            ]);

        var result = ProfileValidator.Validate(profile);

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
        Assert.Empty(result.Conflicts);
    }

    [Fact]
    public void Validate_MultipleSourcesTargetingSameButtonAndTrigger_DetectsConflicts()
    {
        var profile = new MappingProfile(
            "conflict",
            "Conflict",
            string.Empty,
            [
                new ButtonMappingRule(GamepadButtons.A, GamepadButtons.X),
                new ButtonMappingRule(GamepadButtons.B, GamepadButtons.X)
            ],
            [
                new TriggerMappingRule(TriggerSource.Left, TriggerTarget.Right),
                new TriggerMappingRule(TriggerSource.Right, TriggerTarget.Right)
            ]);

        var result = ProfileValidator.Validate(profile);

        Assert.True(result.IsValid);
        Assert.Equal(2, result.Conflicts.Count);
    }

    [Fact]
    public void Validate_EmptyNameAndId_ReportsErrors()
    {
        var profile = new MappingProfile("", "", "", [], []);

        var result = ProfileValidator.Validate(profile);

        Assert.False(result.IsValid);
        Assert.Equal(2, result.Errors.Count);
    }
}
