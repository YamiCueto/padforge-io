using PadForge.Application.Models;

namespace PadForge.Application.Services;

public sealed class SnapshotPublisher
{
    private IReadOnlyList<DevicePipelineSnapshot> _latest = [];
    private long _version;

    public IReadOnlyList<DevicePipelineSnapshot> Current => Volatile.Read(ref _latest);

    public long Version => Volatile.Read(ref _version);

    public void Publish(IReadOnlyList<DevicePipelineSnapshot> snapshots)
    {
        IReadOnlyList<DevicePipelineSnapshot> immutable = snapshots.Count == 0
            ? []
            : snapshots.ToArray();
        Volatile.Write(ref _latest, immutable);
        Interlocked.Increment(ref _version);
    }

    public void Clear()
    {
        Volatile.Write(ref _latest, []);
        Interlocked.Increment(ref _version);
    }
}
