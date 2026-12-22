using PadForge.Domain;

namespace PadForge.Infrastructure.Windows;

public static class DirectHidReportDecoder
{
    public static GamepadButtons MapButtons(ReadOnlySpan<ushort> usages, int hatValue)
    {
        var buttons = GamepadButtons.None;

        for (var i = 0; i < usages.Length; i++)
        {
            buttons |= usages[i] switch
            {
                1 => GamepadButtons.A,
                2 => GamepadButtons.B,
                3 => GamepadButtons.X,
                4 => GamepadButtons.Y,
                5 => GamepadButtons.LeftShoulder,
                6 => GamepadButtons.RightShoulder,
                7 => GamepadButtons.Back,
                8 => GamepadButtons.Start,
                9 => GamepadButtons.LeftThumb,
                10 => GamepadButtons.RightThumb,
                _ => GamepadButtons.None
            };
        }

        buttons |= hatValue switch
        {
            1 => GamepadButtons.DPadUp,
            2 => GamepadButtons.DPadUp | GamepadButtons.DPadRight,
            3 => GamepadButtons.DPadRight,
            4 => GamepadButtons.DPadDown | GamepadButtons.DPadRight,
            5 => GamepadButtons.DPadDown,
            6 => GamepadButtons.DPadDown | GamepadButtons.DPadLeft,
            7 => GamepadButtons.DPadLeft,
            8 => GamepadButtons.DPadUp | GamepadButtons.DPadLeft,
            _ => GamepadButtons.None
        };

        return buttons;
    }

    public static TriggerState DecodeCombinedZTrigger(uint rawZAxis)
    {
        var z = (int)Math.Clamp(rawZAxis, 0u, 65535u);
        const int center = 32768;
        var delta = z - center;

        if (delta > 128)
        {
            var left = (byte)Math.Clamp((delta * 255) / 32640, 0, 255);
            return new TriggerState(left, 0);
        }

        if (delta < -128)
        {
            var right = (byte)Math.Clamp(((-delta) * 255) / 32640, 0, 255);
            return new TriggerState(0, right);
        }

        return TriggerState.Neutral;
    }

    public static short DecodeSignedAxis(uint rawValue, bool invert)
    {
        var centered = (int)Math.Clamp(rawValue, 0u, 65535u) - 32768;
        if (invert)
        {
            centered = -centered - 1;
        }

        return (short)Math.Clamp(centered, short.MinValue, short.MaxValue);
    }
}
