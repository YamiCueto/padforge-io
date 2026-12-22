using System.Diagnostics;
using PadForge.Application.Contracts;
using PadForge.Application.Models;
using PadForge.Domain;

namespace PadForge.Infrastructure.Simulation;

public sealed class SimulatedInputCaptureSource : IInputCaptureSource
{
    private readonly List<SimulatedSlot> _slots =
    [
        new(
            new DeviceDescriptor(
                "USB\\VID_045E&PID_028E\\000000000001",
                "USB\\ROOT_HUB30\\4&43afe80&0&0",
                "USB",
                "PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(2)",
                "000000000001",
                "045E",
                "028E",
                "xusb22.inf",
                "Simulated Physical Controller 1",
                0),
            isConnected: true,
            phaseOffset: 0),
        new(
            new DeviceDescriptor(
                "USB\\VID_045E&PID_028E\\5&230B0289&0&7",
                "USB\\ROOT_HUB30\\4&43afe80&0&0",
                "USB",
                "PCIROOT(80)#PCI(1400)#USBROOT(0)#USB(7)",
                string.Empty,
                "045E",
                "028E",
                "xusb22.inf",
                "Simulated Physical Controller 2",
                1),
            isConnected: true,
            phaseOffset: 4)
    ];

    private int _tick;

    public void SetConnected(int slotIndex, bool isConnected)
    {
        if (slotIndex >= 0 && slotIndex < _slots.Count)
        {
            _slots[slotIndex].IsConnected = isConnected;
        }
    }

    public bool IsConnected(int slotIndex) =>
        slotIndex >= 0 && slotIndex < _slots.Count && _slots[slotIndex].IsConnected;

    public Task<IReadOnlyList<DeviceCaptureFrame>> ReadFramesAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var timestamp = Stopwatch.GetTimestamp();
        var currentTick = Interlocked.Increment(ref _tick);
        var frames = new List<DeviceCaptureFrame>(_slots.Count);

        foreach (var slot in _slots)
        {
            var state = slot.IsConnected
                ? GenerateState(currentTick + slot.PhaseOffset, slot.PhaseOffset == 0)
                : GamepadState.Neutral;

            frames.Add(new DeviceCaptureFrame(slot.Descriptor, state, slot.IsConnected, timestamp));
        }

        return Task.FromResult<IReadOnlyList<DeviceCaptureFrame>>(frames);
    }

    private static GamepadState GenerateState(int step, bool primary)
    {
        var cycle = step % 8;
        var buttons = cycle switch
        {
            0 => GamepadButtons.A,
            1 => GamepadButtons.A | GamepadButtons.RightShoulder,
            2 => GamepadButtons.B,
            3 => GamepadButtons.X,
            4 => GamepadButtons.Y,
            5 => GamepadButtons.DPadUp,
            6 => GamepadButtons.Start,
            _ => GamepadButtons.None
        };

        var leftTrigger = (byte)((step * (primary ? 32 : 20)) % 256);
        var rightTrigger = (byte)((255 - leftTrigger));
        var angle = step * 0.35;
        var lx = (short)(Math.Sin(angle) * 28000);
        var ly = (short)(Math.Cos(angle) * 28000);
        var rx = (short)(Math.Cos(angle * 0.5) * 18000);
        var ry = (short)(Math.Sin(angle * 0.5) * 18000);

        return new GamepadState(
            buttons,
            new TriggerState(leftTrigger, rightTrigger),
            new ThumbstickState(lx, ly, rx, ry));
    }

    private sealed class SimulatedSlot(DeviceDescriptor descriptor, bool isConnected, int phaseOffset)
    {
        public DeviceDescriptor Descriptor { get; } = descriptor;

        public bool IsConnected { get; set; } = isConnected;

        public int PhaseOffset { get; } = phaseOffset;
    }
}
