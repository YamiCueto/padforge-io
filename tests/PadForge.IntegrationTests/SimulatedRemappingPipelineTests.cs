using PadForge.Application.Contracts;
using PadForge.Application.Models;
using PadForge.Application.Services;
using PadForge.Domain;
using PadForge.Infrastructure.Identity;
using PadForge.Infrastructure.Simulation;

namespace PadForge.IntegrationTests;

public sealed class SimulatedRemappingPipelineTests
{
    [Fact]
    public async Task Pipeline_MapsTwoPhysicalControllersIndependently()
    {
        var pad1 = PhysicalDescriptor("USB\\VID_045E&PID_028E\\000000000001", "PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(2)", "000000000001", 0);
        var pad2 = PhysicalDescriptor("USB\\VID_045E&PID_028E\\5&230B0289&0&7", "PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(7)", string.Empty, 1);

        var source = new ScriptedCaptureSource(
        [
            new DeviceCaptureFrame(pad1, new GamepadState(GamepadButtons.A, new TriggerState(255, 0), ThumbstickState.Neutral), true, 1),
            new DeviceCaptureFrame(pad2, new GamepadState(GamepadButtons.X, new TriggerState(0, 200), ThumbstickState.Neutral), true, 1)
        ]);
        var sink = new SimulatedVirtualGamepadSink();
        var resolver = new PnPDeviceIdentityResolver();
        var coordinator = new RemappingCoordinator(source, resolver, new DeterministicMappingEngine(), sink);

        var pad1Key = resolver.Resolve(pad1).PersistentKey;
        var pad2Key = resolver.Resolve(pad2).PersistentKey;

        coordinator.SetProfile(new MappingProfile(
            "pad1-swap",
            "Swap Pad 1",
            pad1Key,
            [new ButtonMappingRule(GamepadButtons.A, GamepadButtons.B)],
            [new TriggerMappingRule(TriggerSource.Left, TriggerTarget.Right)]));

        var snapshots = await coordinator.ProcessOnceAsync(CancellationToken.None);

        Assert.Equal(2, snapshots.Count);
        Assert.Equal(DeviceProcessingStatus.Mapped, snapshots[0].Status);
        Assert.Equal(DeviceProcessingStatus.Mapped, snapshots[1].Status);
        Assert.Equal(GamepadButtons.B, sink.GetState(RemappingCoordinator.ToVirtualDeviceId(pad1Key)).Buttons);
        Assert.Equal((byte)255, sink.GetState(RemappingCoordinator.ToVirtualDeviceId(pad1Key)).Triggers.Right);
        Assert.Equal(GamepadButtons.X, sink.GetState(RemappingCoordinator.ToVirtualDeviceId(pad2Key)).Buttons);
        Assert.Equal((byte)200, sink.GetState(RemappingCoordinator.ToVirtualDeviceId(pad2Key)).Triggers.Right);
    }

    [Fact]
    public async Task Pipeline_IgnoresVirtualAndAmbiguousDevicesSharingVidPid()
    {
        var virtualPad = new DeviceDescriptor(
            "USB\\VID_045E&PID_028E\\1&431A56F&1&00000001",
            "ROOT\\SYSTEM\\0004",
            "ROOT",
            string.Empty,
            string.Empty,
            "045E",
            "028E",
            "oem227.inf",
            "Virtual Controller",
            0);
        var ambiguousPad = new DeviceDescriptor(
            "USB\\VID_045E&PID_028E\\AMBIGUOUS",
            string.Empty,
            "UNKNOWN",
            string.Empty,
            string.Empty,
            "045E",
            "028E",
            string.Empty,
            "Ambiguous Controller",
            1);

        var source = new ScriptedCaptureSource(
        [
            new DeviceCaptureFrame(virtualPad, new GamepadState(GamepadButtons.Y, new TriggerState(255, 255), ThumbstickState.Neutral), true, 1),
            new DeviceCaptureFrame(ambiguousPad, new GamepadState(GamepadButtons.A, new TriggerState(255, 255), ThumbstickState.Neutral), true, 1)
        ]);
        var sink = new SimulatedVirtualGamepadSink();
        var coordinator = new RemappingCoordinator(source, new PnPDeviceIdentityResolver(), new DeterministicMappingEngine(), sink);

        var snapshots = await coordinator.ProcessOnceAsync(CancellationToken.None);

        Assert.Equal(DeviceProcessingStatus.IgnoredVirtual, snapshots[0].Status);
        Assert.Equal(DeviceProcessingStatus.IgnoredAmbiguous, snapshots[1].Status);
        Assert.Empty(sink.ActiveDeviceIds);
    }

    [Fact]
    public async Task Pipeline_DisconnectNeutralizesVirtualOutputAndReconnectSurvivesXInputSlotShift()
    {
        var pad = PhysicalDescriptor("USB\\VID_045E&PID_028E\\A9F4K2M8", "PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(2)", "A9F4K2M8", 0);
        var source = new ScriptedCaptureSource(
        [
            new DeviceCaptureFrame(pad, new GamepadState(GamepadButtons.A, new TriggerState(255, 0), new ThumbstickState(5000, -5000, 0, 0)), true, 1)
        ]);
        var sink = new SimulatedVirtualGamepadSink();
        var resolver = new PnPDeviceIdentityResolver();
        var coordinator = new RemappingCoordinator(source, resolver, new DeterministicMappingEngine(), sink);
        var persistentKey = resolver.Resolve(pad).PersistentKey;
        var virtualId = RemappingCoordinator.ToVirtualDeviceId(persistentKey);

        coordinator.SetProfile(new MappingProfile(
            "swap-ab",
            "Swap",
            persistentKey,
            [new ButtonMappingRule(GamepadButtons.A, GamepadButtons.B)],
            []));

        await coordinator.ProcessOnceAsync(CancellationToken.None);
        Assert.Equal(GamepadButtons.B, sink.GetState(virtualId).Buttons);

        source.Frames =
        [
            new DeviceCaptureFrame(pad, new GamepadState(GamepadButtons.A, new TriggerState(255, 0), ThumbstickState.Neutral), false, 2)
        ];
        var disconnectedSnapshots = await coordinator.ProcessOnceAsync(CancellationToken.None);

        Assert.Equal(DeviceProcessingStatus.DisconnectedNeutralized, disconnectedSnapshots[0].Status);
        Assert.Equal(GamepadState.Neutral, sink.GetState(virtualId));

        var reconnectedPad = pad with { XInputSlotHint = 3 };
        source.Frames =
        [
            new DeviceCaptureFrame(reconnectedPad, new GamepadState(GamepadButtons.A, new TriggerState(128, 0), ThumbstickState.Neutral), true, 3)
        ];
        var reconnectedSnapshots = await coordinator.ProcessOnceAsync(CancellationToken.None);

        Assert.Equal(DeviceProcessingStatus.Mapped, reconnectedSnapshots[0].Status);
        Assert.Equal(persistentKey, reconnectedSnapshots[0].Identity.PersistentKey);
        Assert.Equal(GamepadButtons.B, sink.GetState(virtualId).Buttons);
        Assert.Equal((byte)128, sink.GetState(virtualId).Triggers.Left);
    }

    [Fact]
    public async Task Pipeline_MissingDeviceOnNextTick_NeutralizesExistingVirtualOutput()
    {
        var pad = PhysicalDescriptor("USB\\VID_045E&PID_028E\\A9F4K2M8", "PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(2)", "A9F4K2M8", 0);
        var source = new ScriptedCaptureSource(
        [
            new DeviceCaptureFrame(pad, new GamepadState(GamepadButtons.X, new TriggerState(200, 100), ThumbstickState.Neutral), true, 1)
        ]);
        var sink = new SimulatedVirtualGamepadSink();
        var resolver = new PnPDeviceIdentityResolver();
        var coordinator = new RemappingCoordinator(source, resolver, new DeterministicMappingEngine(), sink);
        var virtualId = RemappingCoordinator.ToVirtualDeviceId(resolver.Resolve(pad).PersistentKey);

        await coordinator.ProcessOnceAsync(CancellationToken.None);
        Assert.Equal(GamepadButtons.X, sink.GetState(virtualId).Buttons);

        source.Frames = [];
        await coordinator.ProcessOnceAsync(CancellationToken.None);

        Assert.Equal(GamepadState.Neutral, sink.GetState(virtualId));
        Assert.Equal(1, sink.NeutralizeCount);
    }

    private static DeviceDescriptor PhysicalDescriptor(
        string instanceId,
        string locationPath,
        string serialNumber,
        int slotHint) =>
        new(
            instanceId,
            "USB\\ROOT_HUB30\\4&43afe80&0&0",
            "USB",
            locationPath,
            serialNumber,
            "045E",
            "028E",
            "xusb22.inf",
            "Simulated Physical Pad",
            slotHint);

    private sealed class ScriptedCaptureSource(IReadOnlyList<DeviceCaptureFrame> initialFrames) : IInputCaptureSource
    {
        public IReadOnlyList<DeviceCaptureFrame> Frames { get; set; } = initialFrames;

        public Task<IReadOnlyList<DeviceCaptureFrame>> ReadFramesAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Frames);
    }
}
