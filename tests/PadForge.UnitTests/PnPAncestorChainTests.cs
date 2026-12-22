using PadForge.Domain;
using PadForge.Infrastructure.Identity;

namespace PadForge.UnitTests;

public sealed class PnPAncestorChainTests
{
    private readonly PnPDeviceIdentityResolver _resolver = new();

    [Fact]
    public void Resolve_HidChildWithPhysicalUsbRootHubAncestor_IsPhysicalAndPropagatesContainerId()
    {
        var descriptor = new DeviceDescriptor(
            "HID\\VID_045E&PID_028E&IG_00\\7&350BB584&0&0000",
            "USB\\VID_045E&PID_028E&IG_00\\6&242E8720&2&00",
            "HID",
            "PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(2)",
            "000000000001",
            "045E",
            "028E",
            "xusb22.inf",
            "XBOX 360 For Windows",
            null,
            "{12FC67DD-46EC-5AA9-BA18-DA76CEECFBF1}",
            [
                "USB\\VID_045E&PID_028E&IG_00\\6&242E8720&2&00",
                "USB\\VID_045E&PID_028E\\000000000001",
                "USB\\ROOT_HUB30\\4&43afe80&0&0"
            ]);

        var identity = _resolver.Resolve(descriptor);

        Assert.Equal(DeviceOrigin.Physical, identity.Origin);
        Assert.Equal(DeviceIdentityKeyKind.LocationPath, identity.KeyKind);
        Assert.Equal("{12FC67DD-46EC-5AA9-BA18-DA76CEECFBF1}", identity.ContainerId);
        Assert.True(identity.IsEligibleForCapture);
    }

    [Theory]
    [InlineData("ROOT\\SYSTEM\\0004")]
    [InlineData("ROOT\\SYSTEM\\0002")]
    [InlineData("ROOT\\USB\\0001")]
    [InlineData("ROOT\\USB\\0000")]
    [InlineData("SWD\\SYNTHETICGAMEPADENUM\\SYNTHETICGAMEPAD0")]
    public void Resolve_HidChildWithVirtualRootAncestor_IsRejectedAsVirtualKnown(string rootAncestor)
    {
        var descriptor = new DeviceDescriptor(
            "HID\\VID_045E&PID_028E&IG_02\\7&AAA&0&0000",
            "USB\\VID_045E&PID_028E&IG_02\\6&BBB&0&02",
            "HID",
            "PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(9)",
            "REALSERIAL99",
            "045E",
            "028E",
            "xusb22.inf",
            "Controller",
            null,
            "{00000000-0000-0000-0000-000000000001}",
            [
                "USB\\VID_045E&PID_028E&IG_02\\6&BBB&0&02",
                "USB\\VID_045E&PID_028E\\1&431A56F&1&00000001",
                rootAncestor
            ]);

        var identity = _resolver.Resolve(descriptor);

        Assert.Equal(DeviceOrigin.VirtualKnown, identity.Origin);
        Assert.False(identity.IsEligibleForCapture);
    }

    [Fact]
    public void Resolve_OwnedVirtualAncestor_IsRejectedAsVirtualKnown()
    {
        const string virtualParent = "USB\\VID_045E&PID_028E\\OWNED_BUS_CHILD_1";
        _resolver.RegisterOwnedVirtualDevice(virtualParent);

        var descriptor = new DeviceDescriptor(
            "HID\\VID_045E&PID_028E&IG_03\\7&CCC&0&0000",
            "USB\\VID_045E&PID_028E&IG_03\\6&DDD&0&03",
            "HID",
            "PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(5)",
            "REAL1234",
            "045E",
            "028E",
            "xusb22.inf",
            "Owned Virtual",
            null,
            "{11111111-1111-1111-1111-111111111111}",
            [
                "USB\\VID_045E&PID_028E&IG_03\\6&DDD&0&03",
                virtualParent,
                "USB\\ROOT_HUB30\\4&43afe80&0&0"
            ]);

        var identity = _resolver.Resolve(descriptor);

        Assert.Equal(DeviceOrigin.VirtualKnown, identity.Origin);
        Assert.False(identity.IsEligibleForCapture);
    }
}
