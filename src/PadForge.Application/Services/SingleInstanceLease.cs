namespace PadForge.Application.Services;

public sealed class SingleInstanceLease : IDisposable
{
    private readonly Mutex _mutex;
    private readonly EventWaitHandle? _activationSignal;
    private bool _ownsMutex;
    private bool _disposed;

    private SingleInstanceLease(Mutex mutex, EventWaitHandle? activationSignal, bool ownsMutex)
    {
        _mutex = mutex;
        _activationSignal = activationSignal;
        _ownsMutex = ownsMutex;
    }

    public bool IsPrimaryInstance => _ownsMutex;

    public static SingleInstanceLease TryAcquire(string namePrefix = "Local\\PADFORGE-IO")
    {
        var mutexName = $"{namePrefix}-SingleInstance";
        var signalName = $"{namePrefix}-ActivateSignal";
        var mutex = new Mutex(false, mutexName);
        var owns = false;

        try
        {
            owns = mutex.WaitOne(0, false);
        }
        catch (AbandonedMutexException)
        {
            owns = true;
        }

        if (!owns)
        {
            return new SingleInstanceLease(mutex, null, false);
        }

        EventWaitHandle? signal = null;
        if (OperatingSystem.IsWindows())
        {
            signal = new EventWaitHandle(false, EventResetMode.AutoReset, signalName);
        }

        return new SingleInstanceLease(mutex, signal, true);
    }

    public static bool SignalExistingInstance(string namePrefix = "Local\\PADFORGE-IO")
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            using var signal = EventWaitHandle.OpenExisting($"{namePrefix}-ActivateSignal");
            return signal.Set();
        }
        catch
        {
            return false;
        }
    }

    public Task WaitForActivationAsync(Action onActivated, CancellationToken cancellationToken)
    {
        if (!_ownsMutex || _activationSignal is null)
        {
            return Task.CompletedTask;
        }

        return Task.Run(() =>
        {
            WaitHandle[] handles = [_activationSignal, cancellationToken.WaitHandle];
            while (!cancellationToken.IsCancellationRequested)
            {
                var idx = WaitHandle.WaitAny(handles);
                if (idx == 0)
                {
                    onActivated();
                }
                else
                {
                    break;
                }
            }
        }, CancellationToken.None);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _activationSignal?.Dispose();

        if (_ownsMutex)
        {
            try
            {
                _mutex.ReleaseMutex();
            }
            catch
            {
            }

            _ownsMutex = false;
        }

        _mutex.Dispose();
    }
}
