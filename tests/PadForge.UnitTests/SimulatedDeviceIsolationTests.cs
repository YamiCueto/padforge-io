using PadForge.Domain;
using PadForge.Infrastructure.Simulation;

namespace PadForge.UnitTests;

public sealed class SimulatedDeviceIsolationTests
{
    [Fact]
    public async Task IsolateAsync_EligiblePhysicalDevice_SucceedsAndTracksState()
    {
        var isolation = new SimulatedDeviceIsolation();
        var identity = new DeviceIdentity(
            "loc:PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(2)",
            DeviceIdentityKeyKind.LocationPath,
            DeviceOrigin.Physical,
            "USB\\VID_045E&PID_028E\\000000000001",
            "Pad 1");

        var result = await isolation.IsolateAsync(identity, CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.True(await isolation.IsIsolatedAsync(identity, CancellationToken.None));

        await isolation.ReleaseAsync(identity, CancellationToken.None);
        Assert.False(await isolation.IsIsolatedAsync(identity, CancellationToken.None));
    }

    [Fact]
    public async Task IsolateAsync_VirtualOrAmbiguousDevice_IsRejected()
    {
        var isolation = new SimulatedDeviceIsolation();
        var virtualIdentity = new DeviceIdentity(
            string.Empty,
            DeviceIdentityKeyKind.None,
            DeviceOrigin.VirtualKnown,
            "USB\\VID_045E&PID_028E\\1&431A56F&1&00000001",
            "Virtual Pad");

        var result = await isolation.IsolateAsync(virtualIdentity, CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.False(await isolation.IsIsolatedAsync(virtualIdentity, CancellationToken.None));
    }
}
