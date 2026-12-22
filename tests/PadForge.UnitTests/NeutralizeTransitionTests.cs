using PadForge.Application.Contracts;
using PadForge.Application.Models;
using PadForge.Application.Services;
using PadForge.Domain;
using PadForge.Infrastructure.Identity;
using PadForge.Infrastructure.Simulation;

namespace PadForge.UnitTests;

public sealed class NeutralizeTransitionTests
{
    [Fact]
    public async Task Coordinator_NeutralizesOnlyOncePerDisconnectAndReArmsOnReconnect()
    {
        var pad = new DeviceDescriptor(
            @"USB\VID_045E&PID_028E\A9F4K2M8",
            @"USB\ROOT_HUB30\4&43afe80&0&0",
            "USB",
            "PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(2)",
            "A9F4K2M8",
            "045E",
            "028E",
            "xusb22.inf",
            "Pad 1",
            null);

        var source = new ToggleSource([new DeviceCaptureFrame(pad, new GamepadState(GamepadButtons.A, TriggerState.Neutral, ThumbstickState.Neutral), true, 1)]);
        var sink = new SimulatedVirtualGamepadSink();
        var coordinator = new RemappingCoordinator(source, new PnPDeviceIdentityResolver(), new DeterministicMappingEngine(), sink);

        await coordinator.ProcessOnceAsync(CancellationToken.None);
        Assert.Equal(0, sink.NeutralizeCount);

        source.Frames = [new DeviceCaptureFrame(pad, GamepadState.Neutral, false, 2)];
        await coordinator.ProcessOnceAsync(CancellationToken.None);
        await coordinator.ProcessOnceAsync(CancellationToken.None);
        await coordinator.ProcessOnceAsync(CancellationToken.None);

        Assert.Equal(1, sink.NeutralizeCount);

        source.Frames = [new DeviceCaptureFrame(pad, new GamepadState(GamepadButtons.B, TriggerState.Neutral, ThumbstickState.Neutral), true, 3)];
        await coordinator.ProcessOnceAsync(CancellationToken.None);

        source.Frames = [];
        await coordinator.ProcessOnceAsync(CancellationToken.None);
        await coordinator.ProcessOnceAsync(CancellationToken.None);

        Assert.Equal(2, sink.NeutralizeCount);
    }

    private sealed class ToggleSource(IReadOnlyList<DeviceCaptureFrame> initial) : IInputCaptureSource
    {
        public IReadOnlyList<DeviceCaptureFrame> Frames { get; set; } = initial;

        public Task<IReadOnlyList<DeviceCaptureFrame>> ReadFramesAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Frames);
    }
}
