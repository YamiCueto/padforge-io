using PadForge.Domain;

namespace PadForge.UnitTests;

public sealed class GamepadDomainModelTests
{
    [Fact]
    public void NeutralState_HasZeroedButtonsTriggersAndThumbsticks()
    {
        var neutral = GamepadState.Neutral;

        Assert.Equal(GamepadButtons.None, neutral.Buttons);
        Assert.Equal((byte)0, neutral.Triggers.Left);
        Assert.Equal((byte)0, neutral.Triggers.Right);
        Assert.Equal((short)0, neutral.Thumbsticks.LeftX);
        Assert.Equal((short)0, neutral.Thumbsticks.LeftY);
        Assert.Equal((short)0, neutral.Thumbsticks.RightX);
        Assert.Equal((short)0, neutral.Thumbsticks.RightY);
    }

    [Theory]
    [InlineData(DeviceOrigin.Unknown, DeviceIdentityKeyKind.LocationPath, "loc:USB(2)", false)]
    [InlineData(DeviceOrigin.Ambiguous, DeviceIdentityKeyKind.ValidatedSerial, "serial:045E:028E:ABC99", false)]
    [InlineData(DeviceOrigin.VirtualKnown, DeviceIdentityKeyKind.ValidatedSerial, "serial:045E:028E:ABC99", false)]
    [InlineData(DeviceOrigin.VirtualUnknown, DeviceIdentityKeyKind.LocationPath, "loc:USB(2)", false)]
    [InlineData(DeviceOrigin.Physical, DeviceIdentityKeyKind.None, "loc:USB(2)", false)]
    [InlineData(DeviceOrigin.Physical, DeviceIdentityKeyKind.LocationPath, "", false)]
    [InlineData(DeviceOrigin.Physical, DeviceIdentityKeyKind.LocationPath, "loc:USB(2)", true)]
    [InlineData(DeviceOrigin.Physical, DeviceIdentityKeyKind.ValidatedSerial, "serial:045E:028E:SN12345", true)]
    public void DeviceIdentity_IsEligibleForCapture_EnforcesPhysicalAndPersistentKey(
        DeviceOrigin origin,
        DeviceIdentityKeyKind keyKind,
        string key,
        bool expected)
    {
        var identity = new DeviceIdentity(key, keyKind, origin, "instance", "name");

        Assert.Equal(expected, identity.IsEligibleForCapture);
    }
}
