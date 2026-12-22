namespace PadForge.Application.Models;

public enum DeviceProcessingStatus
{
    IgnoredAmbiguous = 0,
    IgnoredVirtual = 1,
    Mapped = 2,
    DisconnectedNeutralized = 3,
    ErrorNeutralized = 4,
    TransientErrorHeld = 5
}
