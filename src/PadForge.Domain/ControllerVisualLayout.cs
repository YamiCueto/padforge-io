namespace PadForge.Domain;

public sealed record ControllerVisualLayout(
    ControllerLayoutId Id,
    string DisplayName,
    string Family,
    bool IsFullyImplemented,
    bool SupportsPhysicalGuarantee);
