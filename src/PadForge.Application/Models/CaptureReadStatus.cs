namespace PadForge.Application.Models;

public enum CaptureReadStatus
{
    Valid = 0,
    Idle = 1,
    TransientError = 2,
    PersistentError = 3,
    Disconnected = 4,
    Recovered = 5
}
