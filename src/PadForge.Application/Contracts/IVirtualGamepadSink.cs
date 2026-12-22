using PadForge.Domain;

namespace PadForge.Application.Contracts;

public interface IVirtualGamepadSink
{
    Task EnsureCreatedAsync(string logicalDeviceId, CancellationToken cancellationToken);

    Task SubmitAsync(string logicalDeviceId, GamepadState state, CancellationToken cancellationToken);

    Task NeutralizeAsync(string logicalDeviceId, CancellationToken cancellationToken);

    Task NeutralizeAllAsync(CancellationToken cancellationToken);

    Task RemoveAsync(string logicalDeviceId, CancellationToken cancellationToken);
}
