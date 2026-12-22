using PadForge.Application.Models;

namespace PadForge.Application.Contracts;

public interface IInputCaptureSource
{
    Task<IReadOnlyList<DeviceCaptureFrame>> ReadFramesAsync(CancellationToken cancellationToken);
}
