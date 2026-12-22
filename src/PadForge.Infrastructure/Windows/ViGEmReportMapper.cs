using Nefarius.ViGEm.Client.Targets;
using Nefarius.ViGEm.Client.Targets.Xbox360;
using PadForge.Domain;

namespace PadForge.Infrastructure.Windows;

public static class ViGEmReportMapper
{
    public static void ApplyToController(IXbox360Controller controller, GamepadState state)
    {
        ArgumentNullException.ThrowIfNull(controller);

        controller.ResetReport();

        var b = state.Buttons;
        if (b.HasFlag(GamepadButtons.DPadUp)) controller.SetButtonState(Xbox360Button.Up, true);
        if (b.HasFlag(GamepadButtons.DPadDown)) controller.SetButtonState(Xbox360Button.Down, true);
        if (b.HasFlag(GamepadButtons.DPadLeft)) controller.SetButtonState(Xbox360Button.Left, true);
        if (b.HasFlag(GamepadButtons.DPadRight)) controller.SetButtonState(Xbox360Button.Right, true);
        if (b.HasFlag(GamepadButtons.Start)) controller.SetButtonState(Xbox360Button.Start, true);
        if (b.HasFlag(GamepadButtons.Back)) controller.SetButtonState(Xbox360Button.Back, true);
        if (b.HasFlag(GamepadButtons.LeftThumb)) controller.SetButtonState(Xbox360Button.LeftThumb, true);
        if (b.HasFlag(GamepadButtons.RightThumb)) controller.SetButtonState(Xbox360Button.RightThumb, true);
        if (b.HasFlag(GamepadButtons.LeftShoulder)) controller.SetButtonState(Xbox360Button.LeftShoulder, true);
        if (b.HasFlag(GamepadButtons.RightShoulder)) controller.SetButtonState(Xbox360Button.RightShoulder, true);
        if (b.HasFlag(GamepadButtons.A)) controller.SetButtonState(Xbox360Button.A, true);
        if (b.HasFlag(GamepadButtons.B)) controller.SetButtonState(Xbox360Button.B, true);
        if (b.HasFlag(GamepadButtons.X)) controller.SetButtonState(Xbox360Button.X, true);
        if (b.HasFlag(GamepadButtons.Y)) controller.SetButtonState(Xbox360Button.Y, true);

        controller.SetSliderValue(Xbox360Slider.LeftTrigger, state.Triggers.Left);
        controller.SetSliderValue(Xbox360Slider.RightTrigger, state.Triggers.Right);
        controller.SetAxisValue(Xbox360Axis.LeftThumbX, state.Thumbsticks.LeftX);
        controller.SetAxisValue(Xbox360Axis.LeftThumbY, state.Thumbsticks.LeftY);
        controller.SetAxisValue(Xbox360Axis.RightThumbX, state.Thumbsticks.RightX);
        controller.SetAxisValue(Xbox360Axis.RightThumbY, state.Thumbsticks.RightY);
    }
}
