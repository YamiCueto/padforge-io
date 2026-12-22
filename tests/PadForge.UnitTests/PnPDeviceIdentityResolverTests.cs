using PadForge.Domain;
using PadForge.Infrastructure.Identity;

namespace PadForge.UnitTests;

public sealed class PnPDeviceIdentityResolverTests
{
    private readonly PnPDeviceIdentityResolver _resolver = new();

    [Fact]
    public void Resolve_PhysicalWithValidSerial_UsesValidatedSerialKey()
    {
        var descriptor = new DeviceDescriptor(
            "USB\\VID_045E&PID_028E\\A9F4K2M8",
            "USB\\ROOT_HUB30\\4&43afe80&0&0",
            "USB",
            "PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(2)",
            "A9F4K2M8",
            "045E",
            "028E",
            "xusb22.inf",
            "XBOX 360 For Windows",
            0);

        var identity = _resolver.Resolve(descriptor);

        Assert.Equal(DeviceOrigin.Physical, identity.Origin);
        Assert.Equal(DeviceIdentityKeyKind.ValidatedSerial, identity.KeyKind);
        Assert.Equal("serial:045E:028E:A9F4K2M8", identity.PersistentKey);
        Assert.True(identity.IsEligibleForCapture);
    }

    [Fact]
    public void Resolve_PhysicalWithSuspiciousPlaceholderSerial_FallsBackToLocationPath()
    {
        var descriptor = new DeviceDescriptor(
            "USB\\VID_045E&PID_028E\\000000000001",
            "USB\\ROOT_HUB30\\4&43afe80&0&0",
            "USB",
            "PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(2)",
            "000000000001",
            "045E",
            "028E",
            "xusb22.inf",
            "XBOX 360 For Windows",
            0);

        var identity = _resolver.Resolve(descriptor);

        Assert.Equal(DeviceOrigin.Physical, identity.Origin);
        Assert.Equal(DeviceIdentityKeyKind.LocationPath, identity.KeyKind);
        Assert.Equal("loc:PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(2)", identity.PersistentKey);
        Assert.True(identity.IsEligibleForCapture);
    }

    [Fact]
    public void Resolve_PhysicalWithoutSerialAcrossDifferentPorts_ProducesDifferentLocationKeys()
    {
        var port2 = new DeviceDescriptor(
            "USB\\VID_045E&PID_028E\\5&230B0289&0&2",
            "USB\\ROOT_HUB30\\4&43afe80&0&0",
            "USB",
            "PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(2)",
            string.Empty,
            "045E",
            "028E",
            "xusb22.inf",
            "XBOX 360 For Windows",
            0);
        var port7 = port2 with
        {
            InstanceId = "USB\\VID_045E&PID_028E\\5&230B0289&0&7",
            LocationPath = "PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(7)",
            XInputSlotHint = 1
        };

        var id2 = _resolver.Resolve(port2);
        var id7 = _resolver.Resolve(port7);

        Assert.True(id2.IsEligibleForCapture);
        Assert.True(id7.IsEligibleForCapture);
        Assert.NotEqual(id2.PersistentKey, id7.PersistentKey);
    }

    [Theory]
    [InlineData("ROOT\\SYSTEM\\0004", "oem227.inf", "ROOT")]
    [InlineData("ROOT\\SYSTEM\\0002", "oem99.inf", "ROOT")]
    [InlineData("ROOT\\USB\\0001", "oem174.inf", "ROOT")]
    [InlineData("ROOT\\USB\\0000", "oem188.inf", "ROOT")]
    [InlineData("SWD\\SYNTHETICGAMEPADENUM\\SYNTHETICGAMEPAD0", "oem33.inf", "SWD")]
    public void Resolve_VirtualParentWithSameVidPid_ClassifiesAsVirtualKnownAndBlocksCapture(
        string parentId,
        string infPath,
        string enumerator)
    {
        var descriptor = new DeviceDescriptor(
            "USB\\VID_045E&PID_028E\\1&431A56F&1&00000001",
            parentId,
            enumerator,
            string.Empty,
            string.Empty,
            "045E",
            "028E",
            infPath,
            "Controller",
            0);

        var identity = _resolver.Resolve(descriptor);

        Assert.Equal(DeviceOrigin.VirtualKnown, identity.Origin);
        Assert.False(identity.IsEligibleForCapture);
    }

    [Fact]
    public void Resolve_OwnedVirtualInstanceId_ClassifiesAsVirtualKnown()
    {
        const string instanceId = "USB\\VID_045E&PID_028E\\OWNED_VIRTUAL_01";
        _resolver.RegisterOwnedVirtualDevice(instanceId);

        var descriptor = new DeviceDescriptor(
            instanceId,
            "USB\\ROOT_HUB30\\4&43afe80&0&0",
            "USB",
            "PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(9)",
            "REAL9999",
            "045E",
            "028E",
            "xusb22.inf",
            "Virtual Pad",
            2);

        var identity = _resolver.Resolve(descriptor);

        Assert.Equal(DeviceOrigin.VirtualKnown, identity.Origin);
        Assert.False(identity.IsEligibleForCapture);
    }

    [Fact]
    public void Resolve_MissingOrUnknownParent_ClassifiesAsAmbiguousAndBlocksCapture()
    {
        var descriptor = new DeviceDescriptor(
            "USB\\VID_045E&PID_028E\\UNKNOWN",
            string.Empty,
            "UNKNOWN",
            string.Empty,
            "REAL1234",
            "045E",
            "028E",
            "xusb22.inf",
            "Unknown Controller",
            0);

        var identity = _resolver.Resolve(descriptor);

        Assert.Equal(DeviceOrigin.Ambiguous, identity.Origin);
        Assert.False(identity.IsEligibleForCapture);
    }

    [Fact]
    public void Resolve_PhysicalWithoutSerialAndLocation_RemainsIneligible()
    {
        var descriptor = new DeviceDescriptor(
            "USB\\VID_045E&PID_028E\\NO_KEY",
            "USB\\ROOT_HUB30\\4&43afe80&0&0",
            "USB",
            string.Empty,
            string.Empty,
            "045E",
            "028E",
            "xusb22.inf",
            "No Key Controller",
            0);

        var identity = _resolver.Resolve(descriptor);

        Assert.Equal(DeviceOrigin.Physical, identity.Origin);
        Assert.Equal(DeviceIdentityKeyKind.None, identity.KeyKind);
        Assert.False(identity.IsEligibleForCapture);
    }
}
