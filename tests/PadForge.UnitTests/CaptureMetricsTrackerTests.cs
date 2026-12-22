using System.Diagnostics;
using PadForge.Application.Services;

namespace PadForge.UnitTests;

public sealed class CaptureMetricsTrackerTests
{
    [Fact]
    public void GetSnapshot_ComputesExpectedFrequencyAndPercentiles()
    {
        var tracker = new CaptureMetricsTracker(windowSize: 16);
        var ticksPerMs = Stopwatch.Frequency / 1000.0;
        var baseTick = 10000L;

        tracker.RecordSample(baseTick);
        tracker.RecordSample(baseTick + (long)(8 * ticksPerMs));
        tracker.RecordSample(baseTick + (long)(16 * ticksPerMs));
        tracker.RecordSample(baseTick + (long)(24 * ticksPerMs));

        var snapshot = tracker.GetSnapshot();

        Assert.Equal(4, snapshot.TotalSamples);
        Assert.InRange(snapshot.AverageIntervalMs, 7.9, 8.1);
        Assert.InRange(snapshot.FrequencyHz, 123.0, 127.0);
        Assert.InRange(snapshot.P95IntervalMs, 7.9, 8.1);
        Assert.InRange(snapshot.MaxIntervalMs, 7.9, 8.1);
    }

    [Fact]
    public void Reset_ClearsSampleCountsAndIntervals()
    {
        var tracker = new CaptureMetricsTracker();
        tracker.RecordSample(1000);
        tracker.RecordSample(2000);

        tracker.Reset();
        var snapshot = tracker.GetSnapshot();

        Assert.Equal(0, snapshot.TotalSamples);
        Assert.Equal(0, snapshot.FrequencyHz);
        Assert.Equal(0, snapshot.MaxIntervalMs);
    }
}
