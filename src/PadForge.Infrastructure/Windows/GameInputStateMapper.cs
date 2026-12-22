using PadForge.Domain;

namespace PadForge.Infrastructure.Windows;

public static class GameInputStateMapper
{
    public const uint Menu = 0x00000001;
    public const uint View = 0x00000002;
    public const uint ButtonA = 0x00000004;
    public const uint ButtonB = 0x00000008;
    public const uint ButtonX = 0x00000010;
    public const uint ButtonY = 0x00000020;
    public const uint DPadUp = 0x00000040;
    public const uint DPadDown = 0x00000080;
    public const uint DPadLeft = 0x00000100;
    public const uint DPadRight = 0x00000200;
    public const uint LeftShoulder = 0x00000400;
    public const uint RightShoulder = 0x00000800;
    public const uint LeftThumbstick = 0x00001000;
    public const uint RightThumbstick = 0x00002000;

    public static GamepadState ToGamepadState(
        uint buttonsMask,
        float leftTrigger,
        float rightTrigger,
        float leftThumbX,
        float leftThumbY,
        float rightThumbX,
        float rightThumbY)
    {
        var buttons = GamepadButtons.None;

        if ((buttonsMask & Menu) != 0) buttons |= GamepadButtons.Start;
        if ((buttonsMask & View) != 0) buttons |= GamepadButtons.Back;
        if ((buttonsMask & ButtonA) != 0) buttons |= GamepadButtons.A;
        if ((buttonsMask & ButtonB) != 0) buttons |= GamepadButtons.B;
        if ((buttonsMask & ButtonX) != 0) buttons |= GamepadButtons.X;
        if ((buttonsMask & ButtonY) != 0) buttons |= GamepadButtons.Y;
        if ((buttonsMask & DPadUp) != 0) buttons |= GamepadButtons.DPadUp;
        if ((buttonsMask & DPadDown) != 0) buttons |= GamepadButtons.DPadDown;
        if ((buttonsMask & DPadLeft) != 0) buttons |= GamepadButtons.DPadLeft;
        if ((buttonsMask & DPadRight) != 0) buttons |= GamepadButtons.DPadRight;
        if ((buttonsMask & LeftShoulder) != 0) buttons |= GamepadButtons.LeftShoulder;
        if ((buttonsMask & RightShoulder) != 0) buttons |= GamepadButtons.RightShoulder;
        if ((buttonsMask & LeftThumbstick) != 0) buttons |= GamepadButtons.LeftThumb;
        if ((buttonsMask & RightThumbstick) != 0) buttons |= GamepadButtons.RightThumb;

        var triggers = new TriggerState(
            ToTriggerByte(leftTrigger),
            ToTriggerByte(rightTrigger));

        var sticks = new ThumbstickState(
            ToStickAxis(leftThumbX),
            ToStickAxis(leftThumbY),
            ToStickAxis(rightThumbX),
            ToStickAxis(rightThumbY));

        return new GamepadState(buttons, triggers, sticks);
    }

    public static string ExtractInstanceIdFromPnpPath(string? pnpPath)
    {
        if (string.IsNullOrWhiteSpace(pnpPath))
        {
            return string.Empty;
        }

        var trimmed = pnpPath.Trim();
        if (trimmed.StartsWith(@"\\?\", StringComparison.Ordinal))
        {
            trimmed = trimmed[4..];
        }

        var guidStart = trimmed.LastIndexOf("#{", StringComparison.Ordinal);
        if (guidStart > 0)
        {
            trimmed = trimmed[..guidStart];
        }

        return trimmed.Replace('#', '\\').ToUpperInvariant();
    }

    public static byte ToTriggerByte(float value) =>
        (byte)Math.Clamp((int)Math.Round(value * 255.0f), 0, 255);

    public static short ToStickAxis(float value) =>
        (short)Math.Clamp((int)Math.Round(value * 32767.0f), short.MinValue, short.MaxValue);
}
