using PadForge.Application.Models;

namespace PadForge.Application.Services;

public sealed class DurationTracker
{
    private readonly double[] _samplesMs;
    private readonly object _gate = new();
    private long _totalSamples;
    private int _writeIndex;
    private int _count;

    public DurationTracker(int windowSize = 512)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(windowSize, 2);
        _samplesMs = new double[windowSize];
    }

    public void Record(double durationMs)
    {
        var clamped = durationMs < 0 ? 0 : durationMs;
        lock (_gate)
        {
            _samplesMs[_writeIndex] = clamped;
            _writeIndex = (_writeIndex + 1) % _samplesMs.Length;
            if (_count < _samplesMs.Length)
            {
                _count++;
            }

            _totalSamples++;
        }
    }

    public DurationMetricsSnapshot GetSnapshot()
    {
        lock (_gate)
        {
            if (_count == 0)
            {
                return DurationMetricsSnapshot.Empty;
            }

            var copy = new double[_count];
            Array.Copy(_samplesMs, copy, _count);
            Array.Sort(copy);

            double sum = 0;
            for (var i = 0; i < copy.Length; i++)
            {
                sum += copy[i];
            }

            return new DurationMetricsSnapshot(
                _totalSamples,
                sum / copy.Length,
                Percentile(copy, 0.50),
                Percentile(copy, 0.95),
                Percentile(copy, 0.99),
                copy[^1]);
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _totalSamples = 0;
            _writeIndex = 0;
            _count = 0;
        }
    }

    private static double Percentile(double[] sorted, double percentile)
    {
        var index = (int)Math.Clamp(Math.Floor((sorted.Length - 1) * percentile), 0, sorted.Length - 1);
        return sorted[index];
    }
}

public sealed class EngineMetrics
{
    private readonly CaptureMetricsTracker _cycleTracker = new();
    private readonly DurationTracker _inputReceive = new();
    private readonly DurationTracker _profileProcess = new();
    private readonly DurationTracker _sinkSubmit = new();
    private readonly DurationTracker _totalInternal = new();
    private long _processedCycles;
    private long _processedFrames;
    private long _droppedEvents;
    private long _errorCount;
    private long _retryCount;
    private long _neutralizeFailures;
    private string? _lastError;

    public void RecordCycle(long timestampTicks, int frameCount, double inputReceiveMs, double profileProcessMs, double sinkSubmitMs, double totalInternalMs)
    {
        _cycleTracker.RecordSample(timestampTicks);
        Interlocked.Increment(ref _processedCycles);
        Interlocked.Add(ref _processedFrames, frameCount);
        _inputReceive.Record(inputReceiveMs);
        _profileProcess.Record(profileProcessMs);
        _sinkSubmit.Record(sinkSubmitMs);
        _totalInternal.Record(totalInternalMs);
    }

    public void RecordError(string message)
    {
        Interlocked.Increment(ref _errorCount);
        Volatile.Write(ref _lastError, message);
    }

    public void RecordRetry() => Interlocked.Increment(ref _retryCount);

    public void RecordNeutralizeFailure(string message)
    {
        Interlocked.Increment(ref _neutralizeFailures);
        Interlocked.Increment(ref _errorCount);
        Volatile.Write(ref _lastError, message);
    }

    public void SetDroppedEvents(long droppedCount) => Volatile.Write(ref _droppedEvents, droppedCount);

    public EngineMetricsSnapshot GetSnapshot(EngineLifecycleState state) =>
        new(
            state,
            Volatile.Read(ref _processedCycles),
            Volatile.Read(ref _processedFrames),
            Volatile.Read(ref _droppedEvents),
            Volatile.Read(ref _errorCount),
            Volatile.Read(ref _retryCount),
            Volatile.Read(ref _neutralizeFailures),
            _cycleTracker.GetSnapshot().FrequencyHz,
            _inputReceive.GetSnapshot(),
            _profileProcess.GetSnapshot(),
            _sinkSubmit.GetSnapshot(),
            _totalInternal.GetSnapshot(),
            Volatile.Read(ref _lastError));

    public void Reset()
    {
        _cycleTracker.Reset();
        _inputReceive.Reset();
        _profileProcess.Reset();
        _sinkSubmit.Reset();
        _totalInternal.Reset();
        Interlocked.Exchange(ref _processedCycles, 0);
        Interlocked.Exchange(ref _processedFrames, 0);
        Interlocked.Exchange(ref _droppedEvents, 0);
        Interlocked.Exchange(ref _errorCount, 0);
        Interlocked.Exchange(ref _retryCount, 0);
        Interlocked.Exchange(ref _neutralizeFailures, 0);
        Volatile.Write(ref _lastError, null);
    }
}
