using PadForge.Application.Services;
using PadForge.Domain;

namespace PadForge.UnitTests;

public sealed class ControllerLayoutCatalogTests
{
    [Fact]
    public void Catalog_ContainsAllSevenPlannedLayoutsWithThreeFullyImplemented()
    {
        var layouts = ControllerLayoutCatalog.Layouts;

        Assert.Equal(7, layouts.Count);
        Assert.Equal(3, layouts.Count(l => l.IsFullyImplemented));
        Assert.All(layouts, l => Assert.False(l.SupportsPhysicalGuarantee));
        Assert.True(ControllerLayoutCatalog.Get(ControllerLayoutId.Xbox360).IsFullyImplemented);
        Assert.True(ControllerLayoutCatalog.Get(ControllerLayoutId.DualShock4).IsFullyImplemented);
        Assert.True(ControllerLayoutCatalog.Get(ControllerLayoutId.Generic).IsFullyImplemented);
    }

    [Theory]
    [InlineData(LogicalInput.A, "A", "Cruz")]
    [InlineData(LogicalInput.B, "B", "Círculo")]
    [InlineData(LogicalInput.X, "X", "Cuadrado")]
    [InlineData(LogicalInput.Y, "Y", "Triángulo")]
    [InlineData(LogicalInput.LeftShoulder, "LB", "L1")]
    [InlineData(LogicalInput.RightShoulder, "RB", "R1")]
    [InlineData(LogicalInput.LeftTrigger, "LT", "L2")]
    [InlineData(LogicalInput.RightTrigger, "RT", "R2")]
    [InlineData(LogicalInput.LeftThumb, "LS", "L3")]
    [InlineData(LogicalInput.RightThumb, "RS", "R3")]
    public void GetDisplayLabel_MatchesXboxAndPlayStationEquivalences(
        LogicalInput input,
        string expectedXbox,
        string expectedPlayStation)
    {
        Assert.Equal(expectedXbox, ControllerLayoutCatalog.GetDisplayLabel(input, ControllerLayoutId.Xbox360));
        Assert.Equal(expectedPlayStation, ControllerLayoutCatalog.GetDisplayLabel(input, ControllerLayoutId.DualShock4));
        Assert.Equal($"Xbox {expectedXbox} = PlayStation {expectedPlayStation}", ControllerLayoutCatalog.GetEquivalenceLabel(input));
    }

    [Fact]
    public void ChangingVisualLayout_DoesNotAlterMappingProfileRules()
    {
        var profile = new MappingProfile(
            "independence",
            "Independence",
            "loc:USB(2)",
            [new ButtonMappingRule(GamepadButtons.A, GamepadButtons.B)],
            [new TriggerMappingRule(TriggerSource.Left, TriggerTarget.Right, 10)]);

        var labelXbox = ControllerLayoutCatalog.GetDisplayLabel(LogicalInput.A, ControllerLayoutId.Xbox360);
        var labelDs4 = ControllerLayoutCatalog.GetDisplayLabel(LogicalInput.A, ControllerLayoutId.DualShock4);
        var labelGeneric = ControllerLayoutCatalog.GetDisplayLabel(LogicalInput.A, ControllerLayoutId.Generic);

        var engine = new DeterministicMappingEngine();
        var input = new GamepadState(GamepadButtons.A, new TriggerState(200, 0), ThumbstickState.Neutral);
        var output = engine.Apply(input, profile);

        Assert.NotEqual(labelXbox, labelDs4);
        Assert.NotEqual(labelDs4, labelGeneric);
        Assert.Equal(GamepadButtons.B, output.Buttons);
        Assert.Equal((byte)200, output.Triggers.Right);
    }

    [Theory]
    [InlineData(LogicalInput.A, ControllerLayoutId.Xbox360, "A")]
    [InlineData(LogicalInput.A, ControllerLayoutId.DualShock4, "×")]
    [InlineData(LogicalInput.B, ControllerLayoutId.DualSense, "○")]
    [InlineData(LogicalInput.X, ControllerLayoutId.DualShock4, "□")]
    [InlineData(LogicalInput.Y, ControllerLayoutId.DualShock4, "△")]
    [InlineData(LogicalInput.LeftTrigger, ControllerLayoutId.SwitchPro, "ZL")]
    [InlineData(LogicalInput.RightTrigger, ControllerLayoutId.SwitchPro, "ZR")]
    [InlineData(LogicalInput.A, ControllerLayoutId.Generic, "B1")]
    [InlineData(LogicalInput.Y, ControllerLayoutId.Generic, "B4")]
    [InlineData(LogicalInput.DPadUp, ControllerLayoutId.Xbox360, "▲")]
    public void GetShortSymbol_ReturnsExpectedSymbolForLayout(
        LogicalInput input,
        ControllerLayoutId layout,
        string expected)
    {
        Assert.Equal(expected, ControllerLayoutCatalog.GetShortSymbol(input, layout));
    }

    [Fact]
    public void GetShortSymbol_IsNonEmptyForEveryInputAndLayout()
    {
        foreach (var layout in ControllerLayoutCatalog.Layouts)
        {
            foreach (LogicalInput input in Enum.GetValues<LogicalInput>())
            {
                var symbol = ControllerLayoutCatalog.GetShortSymbol(input, layout.Id);
                Assert.False(string.IsNullOrWhiteSpace(symbol));
            }
        }
    }
}
