using System.Diagnostics;
using PadForge.Application.Models;

namespace PadForge.Application.Services;

public sealed class CaptureMetricsTracker
{
    private readonly double[] _intervalsMs;
    private readonly double _ticksToMs = 1000.0 / Stopwatch.Frequency;
    private readonly object _gate = new();
    private long _lastTimestamp;
    private long _totalSamples;
    private int _writeIndex;
    private int _count;

    public CaptureMetricsTracker(int windowSize = 512)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(windowSize, 2);
        _intervalsMs = new double[windowSize];
    }

    public void RecordSample(long stopwatchTimestamp)
    {
        lock (_gate)
        {
            if (_lastTimestamp != 0 && stopwatchTimestamp >= _lastTimestamp)
            {
                var intervalMs = (stopwatchTimestamp - _lastTimestamp) * _ticksToMs;
                _intervalsMs[_writeIndex] = intervalMs;
                _writeIndex = (_writeIndex + 1) % _intervalsMs.Length;
                if (_count < _intervalsMs.Length)
                {
                    _count++;
                }
            }

            _lastTimestamp = stopwatchTimestamp;
            _totalSamples++;
        }
    }

    public CaptureTimingMetrics GetSnapshot()
    {
        lock (_gate)
        {
            if (_count == 0)
            {
                return new CaptureTimingMetrics(_totalSamples, 0, 0, 0, 0, 0, 0);
            }

            var copy = new double[_count];
            Array.Copy(_intervalsMs, copy, _count);
            Array.Sort(copy);

            double sum = 0;
            for (var i = 0; i < copy.Length; i++)
            {
                sum += copy[i];
            }

            var avg = sum / copy.Length;
            var hz = avg > 0 ? 1000.0 / avg : 0;

            return new CaptureTimingMetrics(
                _totalSamples,
                hz,
                avg,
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
            _lastTimestamp = 0;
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
