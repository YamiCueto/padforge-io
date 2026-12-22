namespace PadForge.Application.Models;

public readonly record struct CaptureTimingMetrics(
    long TotalSamples,
    double FrequencyHz,
    double AverageIntervalMs,
    double P50IntervalMs,
    double P95IntervalMs,
    double P99IntervalMs,
    double MaxIntervalMs)
{
    public static CaptureTimingMetrics Empty => new(0, 0, 0, 0, 0, 0, 0);
}
