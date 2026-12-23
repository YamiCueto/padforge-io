namespace PadForge.Application.Services;

public sealed class SingleInstanceLease : IDisposable
{
    private readonly Mutex? _mutex;
    private readonly EventWaitHandle? _activationSignal;
    private readonly int _ownerThreadId;
    private Task _activationTask = Task.CompletedTask;
    private bool _ownsMutex;
    private bool _disposed;

    private SingleInstanceLease(Mutex? mutex, EventWaitHandle? activationSignal, bool ownsMutex, int ownerThreadId)
    {
        _mutex = mutex;
        _activationSignal = activationSignal;
        _ownsMutex = ownsMutex;
        _ownerThreadId = ownerThreadId;
    }

    public bool IsPrimaryInstance => _ownsMutex;

    public bool IsActivationTaskCompleted => _activationTask.IsCompleted;

    public string ScopeDescription => "Local\\ (ámbito limitado a la sesión actual de Windows; no cruza entre sesiones RDP/cambio rápido de usuario).";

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
            mutex.Dispose();
            return new SingleInstanceLease(null, null, false, -1);
        }

        EventWaitHandle? signal = null;
        if (OperatingSystem.IsWindows())
        {
            signal = new EventWaitHandle(false, EventResetMode.AutoReset, signalName);
        }

        return new SingleInstanceLease(mutex, signal, true, Environment.CurrentManagedThreadId);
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

        _activationTask = Task.Run(() =>
        {
            WaitHandle[] handles = [_activationSignal, cancellationToken.WaitHandle];
            while (!cancellationToken.IsCancellationRequested)
            {
                try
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
                catch (ObjectDisposedException)
                {
                    break;
                }
            }
        }, CancellationToken.None);

        return _activationTask;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        try
        {
            _activationTask.Wait(TimeSpan.FromSeconds(1));
        }
        catch
        {
        }

        _activationSignal?.Dispose();

        if (_ownsMutex && _mutex is not null)
        {
            if (Environment.CurrentManagedThreadId == _ownerThreadId)
            {
                try
                {
                    _mutex.ReleaseMutex();
                }
                catch (ApplicationException)
                {
                }
            }

            _ownsMutex = false;
        }

        _mutex?.Dispose();
    }
}
