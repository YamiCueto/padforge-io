namespace PadForge.Infrastructure.Windows;

public sealed record VirtualSinkLifecycleEvent(
    long TimestampTicks,
    string LogicalDeviceId,
    string Action,
    string Details);
