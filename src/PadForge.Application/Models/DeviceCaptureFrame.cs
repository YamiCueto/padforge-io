using PadForge.Domain;

namespace PadForge.Application.Models;

public sealed record DeviceCaptureFrame(
    DeviceDescriptor Descriptor,
    GamepadState State,
    bool IsConnected,
    long TimestampTicks,
    CaptureReadStatus ReadStatus = CaptureReadStatus.Valid,
    string? DiagnosticError = null,
    int ErrorHResult = 0,
    long ConnectionGeneration = 0);
