using System;
using System.Threading;

namespace Haki.Shell;

/// <summary>Keeps one copy running. A second launch signals the first copy to show its window, then exits. Owned by App, process P1. Taken from the UIUX template.</summary>
public sealed class SingleInstanceGate : IDisposable
{
    private readonly Mutex _mutex;
    private readonly EventWaitHandle? _showSignal;
    private readonly string _showName;
    private volatile bool _disposed;

    /// <summary>True when this process is the first copy.</summary>
    public bool IsFirst { get; }

    /// <summary>Raised on a background thread when another launch asks this copy to show.</summary>
    public event EventHandler? ShowRequested;

    public SingleInstanceGate(string appName)
    {
        _showName = $@"Local\{appName}.Show";
        _mutex = new Mutex(true, $@"Local\{appName}.Instance", out bool created);
        IsFirst = created;

        if (created)
        {
            _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, _showName);
            var listener = new Thread(Listen) { IsBackground = true, Name = "SingleInstanceGate" };
            listener.Start();
        }
    }

    private void Listen()
    {
        while (!_disposed)
        {
            try
            {
                _showSignal!.WaitOne();
            }
            catch (ObjectDisposedException)
            {
                return;
            }

            if (_disposed)
            {
                return;
            }
            ShowRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Tells the first copy to show its window.</summary>
    public void SignalFirst()
    {
        try
        {
            using EventWaitHandle first = EventWaitHandle.OpenExisting(_showName);
            first.Set();
        }
        catch (WaitHandleCannotBeOpenedException)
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

        if (_showSignal is not null)
        {
            _showSignal.Set();
            _showSignal.Dispose();
        }

        if (IsFirst)
        {
            try
            {
                _mutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
            }
        }
        _mutex.Dispose();
    }
}
