namespace EchoClip.Services;

/// <summary>
/// A per-user-session named mutex ensures one resident instance. A named event lets a
/// second launch ask the existing instance to open its palette.
/// </summary>
internal sealed class SingleInstanceCoordinator : IDisposable
{
    private readonly Mutex _mutex;
    private readonly EventWaitHandle _openEvent;
    private readonly Thread _listener;
    private readonly CancellationTokenSource _cancellation = new();
    private bool _disposed;

    private SingleInstanceCoordinator(Mutex mutex, EventWaitHandle openEvent)
    {
        _mutex = mutex;
        _openEvent = openEvent;
        _listener = new Thread(Listen)
        {
            IsBackground = true,
            Name = "EchoClip single-instance signal",
        };
        _listener.Start();
    }

    public event Action? OpenRequested;

    public static SingleInstanceCoordinator? TryAcquire(string key)
    {
        var mutexName = "Local\\EchoClip.Mutex." + key;
        var eventName = "Local\\EchoClip.Open." + key;
        var mutex = new Mutex(initiallyOwned: true, mutexName, out var createdNew);
        if (!createdNew)
        {
            mutex.Dispose();
            SignalExisting(eventName);
            return null;
        }

        EventWaitHandle? openEvent = null;
        try
        {
            openEvent = new EventWaitHandle(false, EventResetMode.AutoReset, eventName);
            return new SingleInstanceCoordinator(mutex, openEvent);
        }
        catch
        {
            openEvent?.Dispose();
            try
            {
                mutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // Not owned.
            }

            mutex.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _cancellation.Cancel();
        try
        {
            _openEvent.Set();
        }
        catch (ObjectDisposedException)
        {
            // The listener already exited.
        }

        _listener.Join(500);
        _openEvent.Dispose();
        try
        {
            _mutex.ReleaseMutex();
        }
        catch (ApplicationException)
        {
            // The mutex was not owned on this thread; closing the handle still releases it.
        }

        _mutex.Dispose();
        _cancellation.Dispose();
    }

    private static void SignalExisting(string eventName)
    {
        for (var attempt = 0; attempt < 30; attempt++)
        {
            try
            {
                using var existing = EventWaitHandle.OpenExisting(eventName);
                existing.Set();
                return;
            }
            catch (WaitHandleCannotBeOpenedException)
            {
                Thread.Sleep(40);
            }
            catch (UnauthorizedAccessException)
            {
                return;
            }
        }
    }

    private void Listen()
    {
        var handles = new WaitHandle[] { _openEvent, _cancellation.Token.WaitHandle };
        while (!_cancellation.IsCancellationRequested)
        {
            int index;
            try
            {
                index = WaitHandle.WaitAny(handles);
            }
            catch (ObjectDisposedException)
            {
                return;
            }

            if (index == 0 && !_cancellation.IsCancellationRequested)
            {
                try
                {
                    OpenRequested?.Invoke();
                }
                catch
                {
                    // The app's handler owns error reporting; keep the listener alive.
                }
            }
        }
    }
}
