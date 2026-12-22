namespace PadForge.Domain;

public sealed record GamepadSample(
    DeviceIdentity Device,
    GamepadState State,
    bool IsConnected,
    long TimestampTicks);
