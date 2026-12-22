namespace PadForge.Domain;

public sealed record DeviceDescriptor(
    string InstanceId,
    string ParentInstanceId,
    string EnumeratorName,
    string LocationPath,
    string SerialNumber,
    string VendorId,
    string ProductId,
    string DriverInfPath,
    string BusReportedDescription,
    int? XInputSlotHint,
    string ContainerId = "",
    IReadOnlyList<string>? AncestorInstanceIds = null,
    string DevicePath = "");
