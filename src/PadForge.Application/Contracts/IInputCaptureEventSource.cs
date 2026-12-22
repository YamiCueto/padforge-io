namespace PadForge.Application.Contracts;

public interface IInputCaptureEventSource
{
    event Action? FrameAvailable;

    long DroppedEventCount { get; }
}
