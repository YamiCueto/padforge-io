using System.Collections.Concurrent;
using PadForge.Application.Contracts;
using PadForge.Domain;

namespace PadForge.Infrastructure.Simulation;

public sealed class SimulatedVirtualGamepadSink : IVirtualGamepadSink
{
    private readonly ConcurrentDictionary<string, GamepadState> _states = new(StringComparer.Ordinal);
    private int _neutralizeCount;

    public int NeutralizeCount => Volatile.Read(ref _neutralizeCount);

    public IReadOnlyCollection<string> ActiveDeviceIds => _states.Keys.ToArray();

    public GamepadState GetState(string logicalDeviceId) =>
        _states.TryGetValue(logicalDeviceId, out var state) ? state : GamepadState.Neutral;

    public Task EnsureCreatedAsync(string logicalDeviceId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _states.TryAdd(logicalDeviceId, GamepadState.Neutral);
        return Task.CompletedTask;
    }

    public Task SubmitAsync(string logicalDeviceId, GamepadState state, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _states[logicalDeviceId] = state;
        return Task.CompletedTask;
    }

    public Task NeutralizeAsync(string logicalDeviceId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _states[logicalDeviceId] = GamepadState.Neutral;
        Interlocked.Increment(ref _neutralizeCount);
        return Task.CompletedTask;
    }

    public Task NeutralizeAllAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var key in _states.Keys)
        {
            _states[key] = GamepadState.Neutral;
            Interlocked.Increment(ref _neutralizeCount);
        }

        return Task.CompletedTask;
    }

    public Task RemoveAsync(string logicalDeviceId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _states.TryRemove(logicalDeviceId, out _);
        return Task.CompletedTask;
    }
}
