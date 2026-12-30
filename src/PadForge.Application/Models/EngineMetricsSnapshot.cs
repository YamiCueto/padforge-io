namespace PadForge.Application.Models;

public readonly record struct DurationMetricsSnapshot(
    long SampleCount,
    double AverageMs,
    double P50Ms,
    double P95Ms,
    double P99Ms,
    double MaxMs)
{
    public static DurationMetricsSnapshot Empty => new(0, 0, 0, 0, 0, 0);
}

public sealed record EngineMetricsSnapshot(
    EngineLifecycleState State,
    long ProcessedCycles,
    long ProcessedFrames,
    long DroppedEvents,
    long ErrorCount,
    long RetryCount,
    long NeutralizeFailures,
    double CycleFrequencyHz,
    DurationMetricsSnapshot InputReceive,
    DurationMetricsSnapshot ProfileProcess,
    DurationMetricsSnapshot SinkSubmit,
    DurationMetricsSnapshot TotalInternal,
    string? LastError,
    long EffectiveSubmits = 0,
    long SkippedUnchangedSubmits = 0,
    long VirtualInitializations = 0,
    long NeutralizationsSucceeded = 0,
    long VirtualRemovalsAfterFailure = 0,
    long SubmitErrors = 0)
{
    public static EngineMetricsSnapshot Empty => new(
        EngineLifecycleState.Stopped,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        DurationMetricsSnapshot.Empty,
        DurationMetricsSnapshot.Empty,
        DurationMetricsSnapshot.Empty,
        DurationMetricsSnapshot.Empty,
        null);
}
