using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.ExceptionServices;
using Axiom.Ide.Services.Input;

namespace Axiom.Ide.Services.Threading;

/// <summary>Single-owner dispatcher with a reentrant Win32 message pump.</summary>
public sealed partial class Win32HostDispatcher : IHostDispatcher, IInputWaitScheduler, IDisposable
{
    private readonly Thread _owner = Thread.CurrentThread;
    private readonly object _gate = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly Queue<Work>[] _queues = [new(), new(), new()];
    private readonly HashSet<HostTimer> _timers = [];
    private bool _shutdown, _disposed;
    private int _depth;
    private ExceptionDispatchInfo? _fatal;
    private sealed record Work(Action Run, Action? Reject = null);

    public Win32HostDispatcher(bool supportsDeferredRefresh = true)
    {
        SupportsDeferredRefresh = supportsDeferredRefresh;
        try { CreateWakeWindow(); }
        catch { _wake.Dispose(); throw; }
    }

    public bool SupportsDeferredRefresh { get; }
    public event Action<Exception>? UnhandledException;
    public bool CheckAccess() => ReferenceEquals(Thread.CurrentThread, _owner);

    public void Invoke(Action action, HostDispatchPriority priority = HostDispatchPriority.Send)
    {
        ArgumentNullException.ThrowIfNull(action);
        _ = Index(priority);
        if (CheckAccess()) { ThrowIfStopped(); action(); return; }
        var result = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Enqueue(new Work(() =>
        {
            try { action(); result.TrySetResult(); }
            catch (Exception error) { result.TrySetException(error); }
        }, () => result.TrySetException(new InvalidOperationException("Host dispatcher stopped."))), priority);
        result.Task.GetAwaiter().GetResult();
    }

    public T Invoke<T>(Func<T> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        T result = default!;
        Invoke(() => { result = action(); });
        return result;
    }

    public void Post(Action action, HostDispatchPriority priority = HostDispatchPriority.Normal)
    {
        ArgumentNullException.ThrowIfNull(action);
        Enqueue(new Work(action), priority);
    }

    private static int Index(HostDispatchPriority priority) => priority switch
    {
        HostDispatchPriority.Send => 0,
        HostDispatchPriority.Normal => 1,
        HostDispatchPriority.Background => 2,
        _ => throw new ArgumentOutOfRangeException(nameof(priority))
    };

    private void Enqueue(Work work, HostDispatchPriority priority)
    {
        lock (_gate)
        {
            ThrowIfStopped();
            int index = Index(priority);
            SignalWorkLocked();
            _queues[index].Enqueue(work);
        }
    }

    private void ThrowIfStopped()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_shutdown) throw new InvalidOperationException("Host dispatcher stopped.");
    }

    private void RequireOwner()
    {
        if (!CheckAccess()) throw new InvalidOperationException("Host dispatcher owner required.");
    }

    public void Run()
    {
        RequireOwner();
        if (_depth != 0) throw new InvalidOperationException("Host loop is already running.");
        Pump(() => false);
    }

    public void RequestShutdown()
    {
        RequireOwner();
        lock (_gate)
        {
            if (_shutdown) return;
            _shutdown = true;
            foreach (var queue in _queues)
                while (queue.TryDequeue(out var work)) work.Reject?.Invoke();
            _timers.Clear();
            DisarmNativeTimerLocked();
            _wake.Set();
        }
    }

    public IInputWaitFrame CreateFrame()
    {
        RequireOwner(); ThrowIfStopped();
        return new InputFrame(this);
    }

    private sealed class InputFrame(Win32HostDispatcher owner) : IInputWaitFrame
    {
        private int _complete;
        public void Wait() => owner.Pump(() => Volatile.Read(ref _complete) != 0);
        public void Complete()
        {
            Interlocked.Exchange(ref _complete, 1);
            lock (owner._gate) { if (!owner._disposed) owner._wake.Set(); }
        }
    }

    public IHostTimer CreateTimer(TimeSpan interval, HostDispatchPriority priority, Action tick)
    {
        ArgumentNullException.ThrowIfNull(tick);
        _ = Index(priority);
        if (interval <= TimeSpan.Zero || interval.TotalMilliseconds > int.MaxValue) throw new ArgumentOutOfRangeException(nameof(interval));
        return new HostTimer(this, interval, priority, tick);
    }

    private sealed class HostTimer(Win32HostDispatcher owner, TimeSpan interval, HostDispatchPriority priority, Action tick) : IHostTimer
    {
        private readonly long _period = Math.Max(1L, (long)(interval.TotalSeconds * Stopwatch.Frequency));
        private bool _active, _pending;
        private long _generation;
        public long Due { get; private set; }
        public bool Pending => _pending;
        public void Start()
        {
            lock (owner._gate)
            {
                owner.ThrowIfStopped();
                if (_active) return;
                owner.SignalWorkLocked();
                _active = true; _pending = false; _generation++;
                Due = Stopwatch.GetTimestamp() + _period;
                owner._timers.Add(this);
            }
        }
        public void Stop()
        {
            lock (owner._gate)
            {
                _active = false; _pending = false; _generation++;
                owner._timers.Remove(this);
                if (!owner._disposed && !owner._shutdown) owner.SignalWorkLocked();
            }
        }
        public void QueueDue()
        {
            _pending = true;
            long generation = _generation;
            owner._queues[Index(priority)].Enqueue(new Work(() =>
            {
                lock (owner._gate)
                    if (!_active || _generation != generation) return;
                try { tick(); }
                finally
                {
                    lock (owner._gate)
                    {
                        if (_active && _generation == generation)
                        {
                            _pending = false;
                            Due = Stopwatch.GetTimestamp() + _period;
                        }
                    }
                }
            }));
        }
    }

    private void Pump(Func<bool> complete)
    {
        RequireOwner();
        ObjectDisposedException.ThrowIf(_disposed, this);
        _depth++;
        try
        {
            // Keep the SafeWaitHandle alive for the entire (possibly nested) wait.
            IntPtr[] handles = [_wake.SafeWaitHandle.DangerousGetHandle()];
            while (!_shutdown && !complete())
            {
                if (PeekMessage(out var message, IntPtr.Zero, 0, 0, 1))
                {
                    if (message.Message == 0x0012) { RequestShutdown(); continue; } // WM_QUIT
                    TranslateMessage(ref message);
                    DispatchMessage(ref message);
                    continue;
                }
                if (_shutdown || complete()) break;
                uint result = MsgWaitForMultipleObjectsEx(1, handles, uint.MaxValue, 0x04FF, 0x0004); // QS_ALLINPUT | MWMO_INPUTAVAILABLE
                if (result == uint.MaxValue) throw new Win32Exception(Marshal.GetLastWin32Error());
            }
        }
        finally { _depth--; }
        _fatal?.Throw();
    }

    private void Execute(Action action)
    {
        try { action(); }
        catch (Exception error)
        {
            if (UnhandledException is not { } handler) throw;
            handler(error);
        }
    }

    public void Dispose()
    {
        RequireOwner();
        if (_disposed) return;
        if (_depth != 0) throw new InvalidOperationException("Cannot dispose an active host loop.");
        RequestShutdown();
        lock (_gate) { _disposed = true; _wake.Dispose(); }
        DestroyWakeWindow();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeMessage
    {
        public IntPtr Hwnd;
        public uint Message;
        public UIntPtr WParam;
        public IntPtr LParam;
        public uint Time;
        public int X, Y;
        public uint Private;
    }
    [DllImport("user32.dll", EntryPoint = "PeekMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PeekMessage(out NativeMessage message, IntPtr hwnd, uint min, uint max, uint remove);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TranslateMessage(ref NativeMessage message);
    [DllImport("user32.dll", EntryPoint = "DispatchMessageW")]
    private static extern IntPtr DispatchMessage(ref NativeMessage message);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint MsgWaitForMultipleObjectsEx(uint count, IntPtr[] handles, uint milliseconds, uint wakeMask, uint flags);
}
