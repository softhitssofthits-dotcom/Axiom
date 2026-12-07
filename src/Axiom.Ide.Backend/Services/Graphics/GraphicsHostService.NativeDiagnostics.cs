using Axiom.Ide.Graphics;
using System.Runtime.InteropServices;

namespace Axiom.Ide.Services.Graphics;

// Bounded local diagnostic metadata only. No character messages, text, file paths,
// raw key streams or global keyboard hooks. All access belongs to the window dispatcher.
public sealed record NativeGraphicsDiagnostic(long TickMs, string EventName, string WindowHandle,
    int NativeMessage, int? VirtualKey, int? ScanCode, bool? Extended, bool? ContextAlt,
    bool Shift, bool Ctrl, bool Alt, bool Foreground, int KeyboardLayout,
    long? HandlerDurationMs, ScreenRenderDiagnostics? Render, int? MouseButtons = null);

public sealed record NativeGraphicsDiagnosticBatch(NativeGraphicsDiagnostic[] Entries, int Dropped);

public sealed partial class GraphicsHostService
{
    internal const int NativeDiagnosticCapacity = 128;
    private readonly Queue<NativeGraphicsDiagnostic> _nativeDiagnostics = new();
    private bool _nativeDiagnosticsEnabled;
    private int _nativeDiagnosticsDropped;
    private long _nativeDiagnosticsSampleUntil, _nativeDiagnosticsNextSample;

    public void SetNativeDiagnosticsEnabled(bool enabled)
    {
        _nativeDiagnostics.Clear();
        _nativeDiagnosticsDropped = 0;
        _nativeDiagnosticsSampleUntil = _nativeDiagnosticsNextSample = 0;
        _nativeDiagnosticsEnabled = enabled;
    }

    internal void RecordNativeDiagnostic(IntPtr hwnd, string eventName, int message,
        int? virtualKey = null, IntPtr lParam = default, long? handlerDurationMs = null, int? mouseButtons = null)
    {
        if (!_nativeDiagnosticsEnabled) return;
        var now = Environment.TickCount64;
        if (virtualKey.HasValue)
        {
            _nativeDiagnosticsSampleUntil = now + 2000;
            if (_nativeDiagnosticsNextSample < now) _nativeDiagnosticsNextSample = now + 250;
        }
        if (_nativeDiagnostics.Count >= NativeDiagnosticCapacity)
        {
            _nativeDiagnostics.Dequeue();
            _nativeDiagnosticsDropped++;
        }
        var bits = (long)lParam;
        _nativeDiagnostics.Enqueue(new NativeGraphicsDiagnostic(now, eventName, hwnd.ToInt64().ToString(),
            message, virtualKey, virtualKey.HasValue ? (int)((bits >> 16) & 0xFF) : null,
            virtualKey.HasValue ? (bits & (1L << 24)) != 0 : null,
            virtualKey.HasValue ? (bits & (1L << 29)) != 0 : null,
            _inputState.IsKeyDown("SHIFT"), _inputState.IsKeyDown("CTRL"), _inputState.IsKeyDown("ALT"),
            hwnd != IntPtr.Zero && hwnd == DiagnosticForegroundWindow(),
            (int)(DiagnosticKeyboardLayout(0).ToInt64() & 0xFFFF),
            handlerDurationMs, _gpuRenderer?.ReadScreenRenderDiagnostics(), mouseButtons));
    }

    public NativeGraphicsDiagnosticBatch? DrainNativeDiagnostics()
    {
        if (!_nativeDiagnosticsEnabled) return null;
        var now = Environment.TickCount64;
        if (ScreenWindowHandle != IntPtr.Zero && now <= _nativeDiagnosticsSampleUntil &&
            now >= _nativeDiagnosticsNextSample)
        {
            _nativeDiagnosticsNextSample = now + 250;
            RecordNativeDiagnostic(ScreenWindowHandle, "render.sample", 0);
        }
        if (_nativeDiagnostics.Count == 0 && _nativeDiagnosticsDropped == 0) return null;
        var batch = new NativeGraphicsDiagnosticBatch(_nativeDiagnostics.ToArray(), _nativeDiagnosticsDropped);
        _nativeDiagnostics.Clear();
        _nativeDiagnosticsDropped = 0;
        return batch;
    }

    [DllImport("user32.dll", EntryPoint = "GetForegroundWindow")]
    private static extern IntPtr DiagnosticForegroundWindow();
    [DllImport("user32.dll", EntryPoint = "GetKeyboardLayout")]
    private static extern IntPtr DiagnosticKeyboardLayout(uint threadId);
}
