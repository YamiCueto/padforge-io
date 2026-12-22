using System.Runtime.InteropServices;
using PadForge.Application.Models;

namespace PadForge.Infrastructure.Windows;

public sealed class XInputDiagnosticProbe
{
    public IReadOnlyList<XInputSlotSnapshot> ReadAllSlots()
    {
        if (!OperatingSystem.IsWindows())
        {
            return [];
        }

        var slots = new XInputSlotSnapshot[4];
        for (var i = 0; i < 4; i++)
        {
            var result = XInputGetState((uint)i, out var state);
            if (result == 0)
            {
                slots[i] = new XInputSlotSnapshot(
                    i,
                    true,
                    state.PacketNumber,
                    state.Gamepad.Buttons,
                    state.Gamepad.LeftTrigger,
                    state.Gamepad.RightTrigger,
                    state.Gamepad.LeftThumbX,
                    state.Gamepad.LeftThumbY,
                    state.Gamepad.RightThumbX,
                    state.Gamepad.RightThumbY);
            }
            else
            {
                slots[i] = new XInputSlotSnapshot(i, false, 0, 0, 0, 0, 0, 0, 0, 0);
            }
        }

        return slots;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputGamepad
    {
        public ushort Buttons;
        public byte LeftTrigger;
        public byte RightTrigger;
        public short LeftThumbX;
        public short LeftThumbY;
        public short RightThumbX;
        public short RightThumbY;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputState
    {
        public uint PacketNumber;
        public XInputGamepad Gamepad;
    }

    [DllImport("xinput1_4.dll")]
    private static extern uint XInputGetState(uint userIndex, out XInputState state);
}
