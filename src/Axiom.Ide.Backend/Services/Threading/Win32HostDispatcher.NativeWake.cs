using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;

namespace Axiom.Ide.Services.Threading;

public sealed partial class Win32HostDispatcher
{
    private const uint WorkMessage = 0x8000 + 1;
    private const uint TimerMessage = 0x0113;
    private readonly string _windowClass = "Axiom.Dispatcher." + Guid.NewGuid().ToString("N");
    private WindowProcedure? _windowProcedure;
    private IntPtr _window, _module;
    private bool _workPosted;
    private long _armedDue = long.MaxValue;

    private void CreateWakeWindow()
    {
        _module = GetModuleHandle(null);
        _windowProcedure = WindowProc;
        var wc = new WindowClass { Procedure = _windowProcedure, Instance = _module, ClassName = _windowClass };
        if (RegisterClass(ref wc) == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
        _window = CreateWindowEx(0, _windowClass, null, 0, 0, 0, 0, 0, new IntPtr(-3), IntPtr.Zero, _module, IntPtr.Zero); // HWND_MESSAGE
        if (_window == IntPtr.Zero)
        {
            int error = Marshal.GetLastWin32Error();
            UnregisterClass(_windowClass, _module);
            throw new Win32Exception(error);
        }
    }

    // Called with _gate held. Posting precedes mutation: the owner cannot take
    // work until the lock is released, and a failed PostMessage cannot strand an Invoke.
    private void SignalWorkLocked()
    {
        if (_workPosted) return;
        if (!PostMessage(_window, WorkMessage, UIntPtr.Zero, IntPtr.Zero))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        _workPosted = true;
    }

    private void DisarmNativeTimerLocked()
    {
        if (_armedDue == long.MaxValue) return;
        KillTimer(_window, new UIntPtr(1));
        _armedDue = long.MaxValue;
    }

    private static bool HasPendingNativeInputOrPaint()
    {
        const uint mask = 0x0427; // QS_KEY | QS_MOUSE | QS_RAWINPUT | QS_PAINT
        return ((GetQueueStatus(mask) >> 16) & mask) != 0;
    }

    private void RefreshNativeTimerLocked()
    {
        long due = long.MaxValue;
        foreach (var timer in _timers)
            if (!timer.Pending) due = Math.Min(due, timer.Due);
        // Yield background work to already pending native input/paint, without
        // imposing a fixed delay on idle background invocations.
        if (_queues[2].Count != 0 && _queues[0].Count == 0 && _queues[1].Count == 0 && HasPendingNativeInputOrPaint())
            due = Math.Min(due, Stopwatch.GetTimestamp());
        if (due == _armedDue) return;
        DisarmNativeTimerLocked();
        if (due == long.MaxValue) return;
        uint delay = (uint)Math.Clamp(Math.Ceiling((due - Stopwatch.GetTimestamp()) * 1000.0 / Stopwatch.Frequency), 10, int.MaxValue);
        if (SetTimer(_window, new UIntPtr(1), delay, IntPtr.Zero) == UIntPtr.Zero)
            throw new Win32Exception(Marshal.GetLastWin32Error());
        _armedDue = due;
    }

    private void ScheduleNextLocked()
    {
        if (_shutdown) return;
        if (_queues[0].Count != 0 || _queues[1].Count != 0 ||
            (_queues[2].Count != 0 && !HasPendingNativeInputOrPaint())) SignalWorkLocked();
        RefreshNativeTimerLocked();
    }

    private IntPtr WindowProc(IntPtr hwnd, uint message, UIntPtr wParam, IntPtr lParam)
    {
        if (message != WorkMessage && (message != TimerMessage || wParam != new UIntPtr(1)))
            return DefWindowProc(hwnd, message, wParam, lParam);
        Work? work = null;
        bool dispatched = false;
        try
        {
            lock (_gate)
            {
                if (message == WorkMessage) _workPosted = false;
                else DisarmNativeTimerLocked();
                if (_shutdown) return IntPtr.Zero;
                long now = Stopwatch.GetTimestamp();
                foreach (var timer in _timers)
                    if (!timer.Pending && timer.Due <= now) timer.QueueDue();
                // Preserve priority among managed work, including in an external loop.
                int count = HasPendingNativeInputOrPaint() ? 2 : _queues.Length;
                for (int i = 0; i < count; i++)
                    if (_queues[i].TryDequeue(out work)) break;
                ScheduleNextLocked(); // before arbitrary/reentrant user work
            }
            try { if (work is not null) { dispatched = true; Execute(work.Run); } }
            finally { lock (_gate) ScheduleNextLocked(); }
        }
        catch (Exception error)
        {
            // Never propagate managed exceptions across the unmanaged WndProc boundary.
            if (!dispatched) work?.Reject?.Invoke();
            _fatal ??= ExceptionDispatchInfo.Capture(error);
            RequestShutdown();
        }
        return IntPtr.Zero;
    }

    private void DestroyWakeWindow()
    {
        if (_window == IntPtr.Zero) return;
        DestroyWindow(_window);
        _window = IntPtr.Zero;
        UnregisterClass(_windowClass, _module);
        GC.KeepAlive(_windowProcedure);
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate IntPtr WindowProcedure(IntPtr hwnd, uint message, UIntPtr wParam, IntPtr lParam);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WindowClass
    {
        public uint Style;
        public WindowProcedure Procedure;
        public int ClassExtra, WindowExtra;
        public IntPtr Instance, Icon, Cursor, Background;
        public string? MenuName;
        public string ClassName;
    }
    [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW")]
    private static extern IntPtr GetModuleHandle(string? name);
    [DllImport("user32.dll", EntryPoint = "RegisterClassW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClass(ref WindowClass wc);
    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(uint exStyle, string className, string? windowName, uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr parameter);
    [DllImport("user32.dll", EntryPoint = "DefWindowProcW")]
    private static extern IntPtr DefWindowProc(IntPtr hwnd, uint message, UIntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", EntryPoint = "PostMessageW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(IntPtr hwnd, uint message, UIntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")]
    private static extern uint GetQueueStatus(uint flags);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern UIntPtr SetTimer(IntPtr hwnd, UIntPtr id, uint milliseconds, IntPtr callback);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool KillTimer(IntPtr hwnd, UIntPtr id);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(IntPtr hwnd);
    [DllImport("user32.dll", EntryPoint = "UnregisterClassW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterClass(string className, IntPtr instance);
}
