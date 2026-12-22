using PadForge.Application.Contracts;
using PadForge.Application.Models;
using PadForge.Application.Services;
using PadForge.Domain;
using PadForge.Infrastructure.Identity;
using PadForge.Infrastructure.Simulation;

namespace PadForge.IntegrationTests;

public sealed class DisconnectDuringEditingTests
{
    [Fact]
    public async Task DisconnectOfOneController_PreservesOtherControllersProfileAndOutput()
    {
        var pad1 = new DeviceDescriptor(
            @"USB\VID_045E&PID_028E\000000000001",
            @"USB\ROOT_HUB30\4&43afe80&0&0",
            "USB",
            "PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(2)",
            "000000000001",
            "045E",
            "028E",
            "xusb22.inf",
            "Pad 1",
            null);
        var pad2 = pad1 with
        {
            InstanceId = @"USB\VID_045E&PID_028E\5&230B0289&0&7",
            LocationPath = "PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(7)",
            SerialNumber = string.Empty,
            BusReportedDescription = "Pad 2"
        };

        var resolver = new PnPDeviceIdentityResolver();
        var key1 = resolver.Resolve(pad1).PersistentKey;
        var key2 = resolver.Resolve(pad2).PersistentKey;

        var source = new MutableSource(
        [
            new DeviceCaptureFrame(pad1, new GamepadState(GamepadButtons.A, new TriggerState(255, 0), ThumbstickState.Neutral), true, 1),
            new DeviceCaptureFrame(pad2, new GamepadState(GamepadButtons.X, new TriggerState(0, 200), ThumbstickState.Neutral), true, 1)
        ]);
        var sink = new SimulatedVirtualGamepadSink();
        var coordinator = new RemappingCoordinator(source, resolver, new DeterministicMappingEngine(), sink);

        coordinator.SetProfile(new MappingProfile("p1", "P1", key1, [new ButtonMappingRule(GamepadButtons.A, GamepadButtons.B)], []));
        coordinator.SetProfile(new MappingProfile("p2", "P2", key2, [new ButtonMappingRule(GamepadButtons.X, GamepadButtons.Y)], []));

        await coordinator.ProcessOnceAsync(CancellationToken.None);

        source.Frames =
        [
            new DeviceCaptureFrame(pad1, GamepadState.Neutral, false, 2),
            new DeviceCaptureFrame(pad2, new GamepadState(GamepadButtons.X, new TriggerState(0, 200), ThumbstickState.Neutral), true, 2)
        ];

        var snapshots = await coordinator.ProcessOnceAsync(CancellationToken.None);

        Assert.Equal(DeviceProcessingStatus.DisconnectedNeutralized, snapshots[0].Status);
        Assert.Equal(GamepadState.Neutral, sink.GetState(RemappingCoordinator.ToVirtualDeviceId(key1)));
        Assert.Equal("p1", snapshots[0].ProfileId);
        Assert.Equal(DeviceProcessingStatus.Mapped, snapshots[1].Status);
        Assert.Equal(GamepadButtons.Y, sink.GetState(RemappingCoordinator.ToVirtualDeviceId(key2)).Buttons);
        Assert.Equal("p2", snapshots[1].ProfileId);
    }

    private sealed class MutableSource(IReadOnlyList<DeviceCaptureFrame> initial) : IInputCaptureSource
    {
        public IReadOnlyList<DeviceCaptureFrame> Frames { get; set; } = initial;

        public Task<IReadOnlyList<DeviceCaptureFrame>> ReadFramesAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Frames);
    }
}
