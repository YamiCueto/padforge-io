namespace PadForge.Domain;

public enum DeviceOrigin
{
    Unknown = 0,
    Physical = 1,
    VirtualKnown = 2,
    VirtualUnknown = 3,
    Ambiguous = 4
}
