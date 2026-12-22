using PadForge.Domain;

namespace PadForge.Application.Models;

public sealed record DevicePipelineSnapshot(
    DeviceIdentity Identity,
    GamepadState InputState,
    GamepadState OutputState,
    bool IsConnected,
    DeviceProcessingStatus Status,
    string? ProfileId,
    long TimestampTicks,
    DeviceDescriptor? SourceDescriptor = null);
