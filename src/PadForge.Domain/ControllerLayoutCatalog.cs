namespace PadForge.Domain;

public static class ControllerLayoutCatalog
{
    private static readonly ControllerVisualLayout[] AllLayouts =
    [
        new(ControllerLayoutId.Xbox360, "Xbox 360", "Xbox", true, false),
        new(ControllerLayoutId.DualShock4, "PlayStation DualShock 4", "PlayStation", true, false),
        new(ControllerLayoutId.Generic, "Gamepad genérico", "Generic", true, false),
        new(ControllerLayoutId.XboxOne, "Xbox One", "Xbox", false, false),
        new(ControllerLayoutId.XboxSeries, "Xbox Series X/S", "Xbox", false, false),
        new(ControllerLayoutId.DualSense, "PlayStation DualSense", "PlayStation", false, false),
        new(ControllerLayoutId.SwitchPro, "Nintendo Switch Pro", "Nintendo", false, false)
    ];

    public static IReadOnlyList<ControllerVisualLayout> Layouts => AllLayouts;

    public static ControllerVisualLayout Get(ControllerLayoutId id)
    {
        for (var i = 0; i < AllLayouts.Length; i++)
        {
            if (AllLayouts[i].Id == id)
            {
                return AllLayouts[i];
            }
        }

        return AllLayouts[0];
    }

    public static ControllerLayoutId ResolveRenderTemplate(ControllerLayoutId id) =>
        id switch
        {
            ControllerLayoutId.Xbox360 => ControllerLayoutId.Xbox360,
            ControllerLayoutId.XboxOne => ControllerLayoutId.Xbox360,
            ControllerLayoutId.XboxSeries => ControllerLayoutId.Xbox360,
            ControllerLayoutId.DualShock4 => ControllerLayoutId.DualShock4,
            ControllerLayoutId.DualSense => ControllerLayoutId.DualShock4,
            _ => ControllerLayoutId.Generic
        };

    public static string GetDisplayLabel(LogicalInput input, ControllerLayoutId layout)
    {
        var isPlayStation = layout is ControllerLayoutId.DualShock4 or ControllerLayoutId.DualSense;
        var isSwitch = layout == ControllerLayoutId.SwitchPro;
        var isGeneric = layout == ControllerLayoutId.Generic;

        if (isPlayStation)
        {
            return input switch
            {
                LogicalInput.A => "Cruz",
                LogicalInput.B => "Círculo",
                LogicalInput.X => "Cuadrado",
                LogicalInput.Y => "Triángulo",
                LogicalInput.LeftShoulder => "L1",
                LogicalInput.RightShoulder => "R1",
                LogicalInput.LeftTrigger => "L2",
                LogicalInput.RightTrigger => "R2",
                LogicalInput.LeftThumb => "L3",
                LogicalInput.RightThumb => "R3",
                LogicalInput.Back => "Share",
                LogicalInput.Start => "Options",
                LogicalInput.DPadUp => "D-Pad ↑",
                LogicalInput.DPadDown => "D-Pad ↓",
                LogicalInput.DPadLeft => "D-Pad ←",
                LogicalInput.DPadRight => "D-Pad →",
                _ => input.ToString()
            };
        }

        if (isSwitch)
        {
            return input switch
            {
                LogicalInput.A => "B",
                LogicalInput.B => "A",
                LogicalInput.X => "Y",
                LogicalInput.Y => "X",
                LogicalInput.LeftShoulder => "L",
                LogicalInput.RightShoulder => "R",
                LogicalInput.LeftTrigger => "ZL",
                LogicalInput.RightTrigger => "ZR",
                LogicalInput.LeftThumb => "L3",
                LogicalInput.RightThumb => "R3",
                LogicalInput.Back => "−",
                LogicalInput.Start => "+",
                LogicalInput.DPadUp => "D-Pad ↑",
                LogicalInput.DPadDown => "D-Pad ↓",
                LogicalInput.DPadLeft => "D-Pad ←",
                LogicalInput.DPadRight => "D-Pad →",
                _ => input.ToString()
            };
        }

        if (isGeneric)
        {
            return input switch
            {
                LogicalInput.A => "B1",
                LogicalInput.B => "B2",
                LogicalInput.X => "B3",
                LogicalInput.Y => "B4",
                LogicalInput.LeftShoulder => "LB",
                LogicalInput.RightShoulder => "RB",
                LogicalInput.LeftTrigger => "LT",
                LogicalInput.RightTrigger => "RT",
                LogicalInput.LeftThumb => "LS",
                LogicalInput.RightThumb => "RS",
                LogicalInput.Back => "Select",
                LogicalInput.Start => "Start",
                LogicalInput.DPadUp => "D-Pad ↑",
                LogicalInput.DPadDown => "D-Pad ↓",
                LogicalInput.DPadLeft => "D-Pad ←",
                LogicalInput.DPadRight => "D-Pad →",
                _ => input.ToString()
            };
        }

        return input switch
        {
            LogicalInput.A => "A",
            LogicalInput.B => "B",
            LogicalInput.X => "X",
            LogicalInput.Y => "Y",
            LogicalInput.LeftShoulder => "LB",
            LogicalInput.RightShoulder => "RB",
            LogicalInput.LeftTrigger => "LT",
            LogicalInput.RightTrigger => "RT",
            LogicalInput.LeftThumb => "LS",
            LogicalInput.RightThumb => "RS",
            LogicalInput.Back => "Back",
            LogicalInput.Start => "Start",
            LogicalInput.DPadUp => "D-Pad ↑",
            LogicalInput.DPadDown => "D-Pad ↓",
            LogicalInput.DPadLeft => "D-Pad ←",
            LogicalInput.DPadRight => "D-Pad →",
            _ => input.ToString()
        };
    }

    public static string GetShortSymbol(LogicalInput input, ControllerLayoutId layout)
    {
        var isPlayStation = layout is ControllerLayoutId.DualShock4 or ControllerLayoutId.DualSense;
        var isSwitch = layout == ControllerLayoutId.SwitchPro;
        var isGeneric = layout == ControllerLayoutId.Generic;

        if (isPlayStation)
        {
            return input switch
            {
                LogicalInput.A => "×",
                LogicalInput.B => "○",
                LogicalInput.X => "□",
                LogicalInput.Y => "△",
                LogicalInput.LeftShoulder => "L1",
                LogicalInput.RightShoulder => "R1",
                LogicalInput.LeftTrigger => "L2",
                LogicalInput.RightTrigger => "R2",
                LogicalInput.LeftThumb => "L3",
                LogicalInput.RightThumb => "R3",
                LogicalInput.Back => "Sh",
                LogicalInput.Start => "Op",
                LogicalInput.DPadUp => "▲",
                LogicalInput.DPadDown => "▼",
                LogicalInput.DPadLeft => "◀",
                LogicalInput.DPadRight => "▶",
                _ => input.ToString()
            };
        }

        if (isSwitch)
        {
            return input switch
            {
                LogicalInput.A => "B",
                LogicalInput.B => "A",
                LogicalInput.X => "Y",
                LogicalInput.Y => "X",
                LogicalInput.LeftShoulder => "L",
                LogicalInput.RightShoulder => "R",
                LogicalInput.LeftTrigger => "ZL",
                LogicalInput.RightTrigger => "ZR",
                LogicalInput.LeftThumb => "L3",
                LogicalInput.RightThumb => "R3",
                LogicalInput.Back => "−",
                LogicalInput.Start => "+",
                LogicalInput.DPadUp => "▲",
                LogicalInput.DPadDown => "▼",
                LogicalInput.DPadLeft => "◀",
                LogicalInput.DPadRight => "▶",
                _ => input.ToString()
            };
        }

        if (isGeneric)
        {
            return input switch
            {
                LogicalInput.A => "B1",
                LogicalInput.B => "B2",
                LogicalInput.X => "B3",
                LogicalInput.Y => "B4",
                LogicalInput.LeftShoulder => "LB",
                LogicalInput.RightShoulder => "RB",
                LogicalInput.LeftTrigger => "LT",
                LogicalInput.RightTrigger => "RT",
                LogicalInput.LeftThumb => "LS",
                LogicalInput.RightThumb => "RS",
                LogicalInput.Back => "Sel",
                LogicalInput.Start => "St",
                LogicalInput.DPadUp => "▲",
                LogicalInput.DPadDown => "▼",
                LogicalInput.DPadLeft => "◀",
                LogicalInput.DPadRight => "▶",
                _ => input.ToString()
            };
        }

        return input switch
        {
            LogicalInput.A => "A",
            LogicalInput.B => "B",
            LogicalInput.X => "X",
            LogicalInput.Y => "Y",
            LogicalInput.LeftShoulder => "LB",
            LogicalInput.RightShoulder => "RB",
            LogicalInput.LeftTrigger => "LT",
            LogicalInput.RightTrigger => "RT",
            LogicalInput.LeftThumb => "LS",
            LogicalInput.RightThumb => "RS",
            LogicalInput.Back => "Bk",
            LogicalInput.Start => "St",
            LogicalInput.DPadUp => "▲",
            LogicalInput.DPadDown => "▼",
            LogicalInput.DPadLeft => "◀",
            LogicalInput.DPadRight => "▶",
            _ => input.ToString()
        };
    }

    public static string GetEquivalenceLabel(LogicalInput input)
    {
        var xbox = GetDisplayLabel(input, ControllerLayoutId.Xbox360);
        var ps = GetDisplayLabel(input, ControllerLayoutId.DualShock4);
        return $"Xbox {xbox} = PlayStation {ps}";
    }

    public static GamepadButtons ToGamepadButton(LogicalInput input) =>
        input switch
        {
            LogicalInput.A => GamepadButtons.A,
            LogicalInput.B => GamepadButtons.B,
            LogicalInput.X => GamepadButtons.X,
            LogicalInput.Y => GamepadButtons.Y,
            LogicalInput.LeftShoulder => GamepadButtons.LeftShoulder,
            LogicalInput.RightShoulder => GamepadButtons.RightShoulder,
            LogicalInput.LeftThumb => GamepadButtons.LeftThumb,
            LogicalInput.RightThumb => GamepadButtons.RightThumb,
            LogicalInput.DPadUp => GamepadButtons.DPadUp,
            LogicalInput.DPadDown => GamepadButtons.DPadDown,
            LogicalInput.DPadLeft => GamepadButtons.DPadLeft,
            LogicalInput.DPadRight => GamepadButtons.DPadRight,
            LogicalInput.Back => GamepadButtons.Back,
            LogicalInput.Start => GamepadButtons.Start,
            _ => GamepadButtons.None
        };

    public static bool IsTrigger(LogicalInput input) =>
        input is LogicalInput.LeftTrigger or LogicalInput.RightTrigger;

    public static TriggerSource ToTriggerSource(LogicalInput input) =>
        input == LogicalInput.LeftTrigger ? TriggerSource.Left : TriggerSource.Right;

    public static TriggerTarget ToTriggerTarget(LogicalInput input) =>
        input == LogicalInput.LeftTrigger ? TriggerTarget.Left : TriggerTarget.Right;
}
