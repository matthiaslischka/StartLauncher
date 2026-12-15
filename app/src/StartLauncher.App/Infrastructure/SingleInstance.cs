namespace StartLauncher.App.Infrastructure;

/// <summary>
/// Single instance (§10): a named mutex plus a named event. A second launch signals the event (the first
/// instance shows its window) and exits.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private readonly Mutex _mutex;
    private readonly EventWaitHandle _activate;
    private readonly bool _owned;
    private RegisteredWaitHandle? _registration;

    private SingleInstance(Mutex mutex, EventWaitHandle activate, bool owned)
    {
        _mutex = mutex;
        _activate = activate;
        _owned = owned;
    }

    public bool IsFirstInstance => _owned;

    public static SingleInstance Acquire()
    {
        var mutex = new Mutex(initiallyOwned: true, AppEnvironment.InstanceName(AppEnvironment.SingleInstanceMutexName), out var createdNew);
        var owned = createdNew;
        if (!createdNew)
        {
            try
            {
                owned = mutex.WaitOne(0);
            }
            catch (AbandonedMutexException)
            {
                owned = true; // the previous owner died without releasing it
            }
        }
        var activate = new EventWaitHandle(false, EventResetMode.AutoReset,
            AppEnvironment.InstanceName(AppEnvironment.ActivateEventName));
        return new SingleInstance(mutex, activate, owned);
    }

    /// <summary>Second instance: ask the first one to come to the foreground.</summary>
    public void SignalFirstInstance()
    {
        // We were just started by the user, so we may hand our foreground right to the first instance.
        AllowSetForegroundWindow(AsfwAny);
        try { _activate.Set(); } catch (ObjectDisposedException) { }
    }

    private const int AsfwAny = -1;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);

    /// <summary>First instance: <paramref name="onActivate"/> runs on a thread-pool thread for every signal.</summary>
    public void ListenForActivation(Action onActivate)
    {
        _registration = ThreadPool.RegisterWaitForSingleObject(
            _activate, (_, _) => onActivate(), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    public void Dispose()
    {
        _registration?.Unregister(null);
        if (_owned)
        {
            try { _mutex.ReleaseMutex(); } catch (ApplicationException) { }
        }
        _mutex.Dispose();
        _activate.Dispose();
    }
}
