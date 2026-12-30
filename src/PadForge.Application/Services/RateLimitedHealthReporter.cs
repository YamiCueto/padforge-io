using System.Diagnostics;

namespace PadForge.Application.Services;

public sealed class RateLimitedHealthReporter : IDisposable
{
    private readonly TimeSpan _interval;
    private readonly TimeSpan _errorLogCooldown;
    private readonly TimeSpan _stopTimeout;
    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);
    private readonly Func<string, CancellationToken, Task> _emitSnapshotAsync;
    private readonly Action<long, Exception> _onErrorRateLimited;
    private CancellationTokenSource? _sessionCts;
    private Task? _loopTask;
    private string _activeSessionTag = string.Empty;
    private long _activeGeneration;
    private long _errorCount;
    private long _lastErrorReportTick;
    private bool _disposed;

    public RateLimitedHealthReporter(
        TimeSpan interval,
        Func<string, CancellationToken, Task> emitSnapshotAsync,
        Action<long, Exception> onErrorRateLimited,
        TimeSpan? errorLogCooldown = null,
        TimeSpan? stopTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(emitSnapshotAsync);
        ArgumentNullException.ThrowIfNull(onErrorRateLimited);
        _interval = interval <= TimeSpan.Zero ? TimeSpan.FromSeconds(30) : interval;
        _emitSnapshotAsync = emitSnapshotAsync;
        _onErrorRateLimited = onErrorRateLimited;
        _errorLogCooldown = errorLogCooldown ?? TimeSpan.FromMinutes(5);
        _stopTimeout = stopTimeout ?? TimeSpan.FromSeconds(3);
    }

    public long ErrorCount => Interlocked.Read(ref _errorCount);

    public string ActiveSessionTag => Volatile.Read(ref _activeSessionTag);

    public bool IsRunning => _loopTask is { IsCompleted: false };

    public async Task StartAsync(string sessionTag, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await StopInternalAsync().ConfigureAwait(false);

            var generation = Interlocked.Increment(ref _activeGeneration);
            var cts = new CancellationTokenSource();
            _sessionCts = cts;
            Volatile.Write(ref _activeSessionTag, sessionTag);
            Interlocked.Exchange(ref _errorCount, 0);
            Interlocked.Exchange(ref _lastErrorReportTick, 0);
            var token = cts.Token;
            _loopTask = Task.Run(() => RunAsync(generation, sessionTag, token), CancellationToken.None);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async Task StopAsync()
    {
        await _lifecycleGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            await StopInternalAsync().ConfigureAwait(false);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    private async Task StopInternalAsync()
    {
        Interlocked.Increment(ref _activeGeneration);
        var cts = _sessionCts;
        var task = _loopTask;
        _sessionCts = null;
        _loopTask = null;
        Volatile.Write(ref _activeSessionTag, string.Empty);

        if (cts is not null)
        {
            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        if (task is not null)
        {
            try
            {
                await task.WaitAsync(_stopTimeout).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
            }
            catch (OperationCanceledException)
            {
            }
        }

        cts?.Dispose();
    }

    private async Task RunAsync(long generation, string sessionTag, CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(_interval);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                if (cancellationToken.IsCancellationRequested || Volatile.Read(ref _activeGeneration) != generation)
                {
                    break;
                }

                try
                {
                    await _emitSnapshotAsync(sessionTag, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    if (Volatile.Read(ref _activeGeneration) != generation || cancellationToken.IsCancellationRequested)
                    {
                        break;
                    }

                    var count = Interlocked.Increment(ref _errorCount);
                    var now = Stopwatch.GetTimestamp();
                    var last = Interlocked.Read(ref _lastErrorReportTick);
                    var cooldownTicks = (long)(_errorLogCooldown.TotalSeconds * Stopwatch.Frequency);
                    if (last == 0 || now - last >= cooldownTicks)
                    {
                        if (Interlocked.CompareExchange(ref _lastErrorReportTick, now, last) == last)
                        {
                            try
                            {
                                _onErrorRateLimited(count, ex);
                            }
                            catch
                            {
                            }
                        }
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        StopAsync().GetAwaiter().GetResult();
        _lifecycleGate.Dispose();
    }
}
