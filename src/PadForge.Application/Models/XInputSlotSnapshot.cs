namespace PadForge.Application.Models;

public sealed record XInputSlotSnapshot(
    int SlotIndex,
    bool IsConnected,
    uint PacketNumber,
    ushort Buttons,
    byte LeftTrigger,
    byte RightTrigger,
    short LeftThumbX,
    short LeftThumbY,
    short RightThumbX,
    short RightThumbY);
