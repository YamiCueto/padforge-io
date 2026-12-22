namespace PadForge.Domain;

public readonly record struct GamepadState(
    GamepadButtons Buttons,
    TriggerState Triggers,
    ThumbstickState Thumbsticks)
{
    public static GamepadState Neutral => new(
        GamepadButtons.None,
        TriggerState.Neutral,
        ThumbstickState.Neutral);
}
