using PadForge.Application.Contracts;
using PadForge.Application.Models;
using PadForge.Application.Services;
using PadForge.Domain;
using PadForge.Infrastructure.Identity;
using PadForge.Infrastructure.Simulation;
using PadForge.Infrastructure.Windows;

namespace PadForge.IntegrationTests;

public sealed class GameInputIdentityPipelineTests
{
    [Fact]
    public async Task Pipeline_AcceptsPhysicalGameInputSimultaneousTriggersAndRejectsVirtualFamily()
    {
        var physical = new DeviceDescriptor(
            @"USB\VID_045E&PID_028E\000000000001",
            @"USB\ROOT_HUB30\4&43afe80&0&0",
            "USB",
            "PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(2)",
            "000000000001",
            "045E",
            "028E",
            "xusb22.inf",
            "Controlador de Xbox 360 para Windows",
            null,
            "{12FC67DD-46EC-5AA9-BA18-DA76CEECFBF1}",
            [@"USB\ROOT_HUB30\4&43afe80&0&0"],
            @"\\?\USB#VID_045E&PID_028E#000000000001#{ec87f1e3-c13b-4100-b5f7-8b84d54260cb}");

        var virtualPad = new DeviceDescriptor(
            @"USB\VID_045E&PID_028E\VIRTUAL_01",
            @"ROOT\SYSTEM\GAMEINPUT_VIRTUAL",
            "ROOT",
            string.Empty,
            string.Empty,
            "045E",
            "028E",
            "oem99.inf",
            "Virtual Pad",
            null,
            "{99999999-9999-9999-9999-999999999999}",
            [@"ROOT\SYSTEM\GAMEINPUT_VIRTUAL"]);

        var simultaneousState = GameInputStateMapper.ToGamepadState(
            GameInputStateMapper.ButtonA,
            leftTrigger: 1.0f,
            rightTrigger: 1.0f,
            leftThumbX: 0,
            leftThumbY: 0,
            rightThumbX: 0,
            rightThumbY: 0);

        var source = new StaticSource(
        [
            new DeviceCaptureFrame(physical, simultaneousState, true, 10),
            new DeviceCaptureFrame(virtualPad, simultaneousState, true, 10)
        ]);
        var sink = new SimulatedVirtualGamepadSink();
        var resolver = new PnPDeviceIdentityResolver();
        var coordinator = new RemappingCoordinator(source, resolver, new DeterministicMappingEngine(), sink);

        var snapshots = await coordinator.ProcessOnceAsync(CancellationToken.None);

        Assert.Equal(2, snapshots.Count);
        Assert.Equal(DeviceProcessingStatus.Mapped, snapshots[0].Status);
        Assert.Equal((byte)255, snapshots[0].OutputState.Triggers.Left);
        Assert.Equal((byte)255, snapshots[0].OutputState.Triggers.Right);
        Assert.Equal(DeviceProcessingStatus.IgnoredVirtual, snapshots[1].Status);
        Assert.Single(sink.ActiveDeviceIds);
    }

    private sealed class StaticSource(IReadOnlyList<DeviceCaptureFrame> frames) : IInputCaptureSource
    {
        public Task<IReadOnlyList<DeviceCaptureFrame>> ReadFramesAsync(CancellationToken cancellationToken) =>
            Task.FromResult(frames);
    }
}
