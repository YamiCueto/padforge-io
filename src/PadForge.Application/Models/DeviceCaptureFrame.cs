using PadForge.Domain;

namespace PadForge.Application.Models;

public sealed record DeviceCaptureFrame(
    DeviceDescriptor Descriptor,
    GamepadState State,
    bool IsConnected,
    long TimestampTicks);
