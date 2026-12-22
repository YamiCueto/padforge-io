using PadForge.Application.Services;
using PadForge.Domain;
using PadForge.Infrastructure.Windows;

namespace PadForge.Desktop.Services;

public sealed class VirtualLabService
{
    public const string ExperimentalVirtual1 = "virtual:exp-pad-1";
    public const string ExperimentalVirtual2 = "virtual:exp-pad-2";

    private readonly ViGEmVirtualGamepadSink _sink;

    public VirtualLabService(ViGEmVirtualGamepadSink sink)
    {
        _sink = sink;
    }

    public IReadOnlyList<string> ActiveDeviceIds => _sink.ActiveDeviceIds;

    public long SubmitCount => _sink.SubmitCount;

    public async Task<string> CreateAsync(string virtualId, CancellationToken cancellationToken = default)
    {
        try
        {
            await _sink.EnsureCreatedAsync(virtualId, cancellationToken).ConfigureAwait(false);
            return $"ViGEmBus experimental activos: {_sink.ActiveDeviceIds.Count} [{string.Join(", ", _sink.ActiveDeviceIds)}]";
        }
        catch (Exception ex)
        {
            return $"Error creando virtual '{virtualId}': {ex.Message}";
        }
    }

    public async Task<string> EmitSyntheticTestAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var ids = _sink.ActiveDeviceIds;
            if (ids.Contains(ExperimentalVirtual1))
            {
                await _sink.SubmitAsync(
                    ExperimentalVirtual1,
                    new GamepadState(GamepadButtons.A | GamepadButtons.LeftShoulder, new TriggerState(255, 0), new ThumbstickState(20000, 0, 0, 0)),
                    cancellationToken).ConfigureAwait(false);
            }

            if (ids.Contains(ExperimentalVirtual2))
            {
                await _sink.SubmitAsync(
                    ExperimentalVirtual2,
                    new GamepadState(GamepadButtons.Y | GamepadButtons.RightShoulder, new TriggerState(0, 255), new ThumbstickState(0, 0, -20000, 12000)),
                    cancellationToken).ConfigureAwait(false);
            }

            return ids.Count == 0
                ? "ViGEmBus experimental: no hay mandos virtuales creados."
                : $"Test sintético emitido a {SpanishText.FormatVirtualControllers(ids.Count)}.";
        }
        catch (Exception ex)
        {
            return $"Error emitiendo test sintético: {ex.Message}";
        }
    }

    public async Task<string> NeutralizeAllAsync(CancellationToken cancellationToken = default)
    {
        await _sink.NeutralizeAllAsync(cancellationToken).ConfigureAwait(false);
        return $"ViGEmBus experimental neutralizados ({_sink.ActiveDeviceIds.Count} activos).";
    }

    public async Task<string> RemoveLabVirtualsAsync(CancellationToken cancellationToken = default)
    {
        await _sink.RemoveAsync(ExperimentalVirtual1, cancellationToken).ConfigureAwait(false);
        await _sink.RemoveAsync(ExperimentalVirtual2, cancellationToken).ConfigureAwait(false);
        return $"ViGEmBus experimental: dispositivos de laboratorio eliminados ({_sink.ActiveDeviceIds.Count} activos).";
    }

    public async Task<string> RemoveAllVirtualsAsync(CancellationToken cancellationToken = default)
    {
        await _sink.RemoveAllAsync(cancellationToken).ConfigureAwait(false);
        return "ViGEmBus experimental: todos los dispositivos virtuales eliminados (0 activos).";
    }

    public string FormatLifecycleLog(int count = 8)
    {
        var events = _sink.RecentEvents.TakeLast(count)
            .Select(e => $"[{e.Action}] {e.LogicalDeviceId}: {e.Details}")
            .ToArray();
        return events.Length == 0 ? "Sin eventos experimentales aún." : string.Join(Environment.NewLine, events);
    }
}
