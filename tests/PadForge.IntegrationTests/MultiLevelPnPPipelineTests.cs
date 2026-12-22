using PadForge.Application.Contracts;
using PadForge.Application.Models;
using PadForge.Application.Services;
using PadForge.Domain;
using PadForge.Infrastructure.Identity;
using PadForge.Infrastructure.Simulation;

namespace PadForge.IntegrationTests;

public sealed class MultiLevelPnPPipelineTests
{
    [Fact]
    public async Task Pipeline_MapsPhysicalHidChildrenAndRejectsVirtualChildWithSameVidPid()
    {
        var physicalHid = new DeviceDescriptor(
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
        var virtualHid = new DeviceDescriptor(
            "HID\\VID_045E&PID_028E&IG_02\\7&VIRTUAL&0&0000",
            "USB\\VID_045E&PID_028E&IG_02\\6&VIRTUAL&0&02",
            "HID",
            string.Empty,
            string.Empty,
            "045E",
            "028E",
            "oem227.inf",
            "Controller",
            null,
            "{99999999-9999-9999-9999-999999999999}",
            [
                "USB\\VID_045E&PID_028E&IG_02\\6&VIRTUAL&0&02",
                "USB\\VID_045E&PID_028E\\1&431A56F&1&00000001",
                "ROOT\\SYSTEM\\0004"
            ]);

        var source = new StaticSource(
        [
            new DeviceCaptureFrame(physicalHid, new GamepadState(GamepadButtons.A, new TriggerState(200, 0), ThumbstickState.Neutral), true, 100),
            new DeviceCaptureFrame(virtualHid, new GamepadState(GamepadButtons.B, new TriggerState(255, 255), ThumbstickState.Neutral), true, 100)
        ]);
        var resolver = new PnPDeviceIdentityResolver();
        var sink = new SimulatedVirtualGamepadSink();
        var coordinator = new RemappingCoordinator(source, resolver, new DeterministicMappingEngine(), sink);

        var snapshots = await coordinator.ProcessOnceAsync(CancellationToken.None);

        Assert.Equal(2, snapshots.Count);
        Assert.Equal(DeviceProcessingStatus.Mapped, snapshots[0].Status);
        Assert.Equal(DeviceProcessingStatus.IgnoredVirtual, snapshots[1].Status);
        Assert.Equal("{12FC67DD-46EC-5AA9-BA18-DA76CEECFBF1}", snapshots[0].Identity.ContainerId);
        Assert.NotNull(snapshots[0].SourceDescriptor);
        Assert.Single(sink.ActiveDeviceIds);
    }

    private sealed class StaticSource(IReadOnlyList<DeviceCaptureFrame> frames) : IInputCaptureSource
    {
        public Task<IReadOnlyList<DeviceCaptureFrame>> ReadFramesAsync(CancellationToken cancellationToken) =>
            Task.FromResult(frames);
    }
}
