using System.ComponentModel;
using System.Runtime.InteropServices;
using Axiom.Ide.Services.Graphics;
using Axiom.Ide.Services.Input;

namespace Axiom.Ide.Graphics;

internal sealed class NativeGraphicsScreenWindow : IDisposable
{
    private const int CwUseDefault = unchecked((int)0x80000000);
    private const int SwShowNormal = 1;
    private const int WsOverlappedWindow = 0x00CF0000;
    private const int WsVScroll = 0x00200000;
    private const int WsVisible = 0x10000000;
    private const int CsHRedraw = 0x0002;
    private const int CsVRedraw = 0x0001;
    private const int WmClose = 0x0010;
    private const int WmDestroy = 0x0002;
    private const int WmSize = 0x0005;
    private const int WmPaint = 0x000F;
    private const int WmVScroll = 0x0115;
    private const int WmMouseActivate = 0x0021;
    private const int IdcArrow = 32512;
    private const int WmKeyDown = 0x0100;
    private const int WmKeyUp = 0x0101;
    private const int WmChar = 0x0102;
    private const int WmSysKeyDown = 0x0104;
    private const int WmSysKeyUp = 0x0105;
    private const int WmSetFocus = 0x0007;
    private const int WmKillFocus = 0x0008;
    private const int WmSysCommand = 0x0112;
    private const int WmEnterMenuLoop = 0x0211;
    private const int WmExitMenuLoop = 0x0212;
    private const int ScKeyMenu = 0xF100;
    private const int WmCaptureChanged = 0x0215;
    private const int WmActivate = 0x0006;
    private const int WmActivateApp = 0x001C;
    private const int WmMouseMove = 0x0200;
    private const int WmLButtonDown = 0x0201;
    private const int WmLButtonUp = 0x0202;
    private const int WmRButtonDown = 0x0204;
    private const int WmRButtonUp = 0x0205;
    private const int WmMButtonDown = 0x0207;
    private const int WmMButtonUp = 0x0208;
    private const int WmMouseWheel = 0x020A;
    private const int WmDpiChanged = 0x02E0;
    private const int MaActivate = 1;
    private const int SizeMinimized = 1;
    private const int ErrorClassAlreadyExists = 1410;
    private const int SbVert = 1;
    private const int SbLineUp = 0;
    private const int SbLineDown = 1;
    private const int SbPageUp = 2;
    private const int SbPageDown = 3;
    private const int SbThumbPosition = 4;
    private const int SbThumbTrack = 5;
    private const int SbTop = 6;
    private const int SbBottom = 7;
    private const int SifRange = 0x0001;
    private const int SifPage = 0x0002;
    private const int SifPos = 0x0004;
    private const int SifTrackPos = 0x0010;
    private const int SwpNoZOrder = 0x0004;
    private const int SwpNoActivate = 0x0010;

    private static readonly string WindowClassName = "AxiomNativeScreenWindow";
    private static readonly WndProc StaticWndProc = DispatchWindowMessage;
    private static ushort s_windowClassAtom;

    private readonly GraphicsHostService _graphicsHost;
    private readonly IGraphicsWindowInputSink _inputSink;
    private Direct3D11SwapChainRenderer? _renderer;
    private readonly CanvasRenderSession? _gpuRenderer;
    private ScreenFramebufferSnapshot? _lastFrame;
    private bool _isVerticalScrollBarVisible;
    private int _clientWidth;
    private int _clientHeight;
    private int _capturedMouseButtons;
    private readonly Dictionary<int, string> _heldKeys = new();
    private bool _closed;
    private bool _disposed;
    private GCHandle _windowGcHandle;

    public NativeGraphicsScreenWindow(GraphicsHostService graphicsHost, IGraphicsWindowInputSink inputSink, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(graphicsHost);
        ArgumentNullException.ThrowIfNull(inputSink);

        _graphicsHost = graphicsHost;
        _inputSink = inputSink;
        _gpuRenderer = graphicsHost.GpuRenderer;
        RegisterWindowClass();

        var windowRect = new Rect
        {
            Left = 0,
            Top = 0,
            Right = graphicsHost.IsCanvasActive ? Math.Clamp(width, 800, 1600) : Math.Max(1, width),
            Bottom = graphicsHost.IsCanvasActive ? Math.Clamp(height, 600, 900) : Math.Max(1, height)
        };
        var windowStyle = WsOverlappedWindow | (_gpuRenderer is null ? WsVScroll : 0);
        AdjustWindowRectEx(ref windowRect, windowStyle, false, 0);
        var windowWidth = Math.Max(1, windowRect.Right - windowRect.Left);
        var windowHeight = Math.Max(1, windowRect.Bottom - windowRect.Top);
        var position = ResolveWindowPosition(graphicsHost.ScreenMode, windowWidth, windowHeight);

        Hwnd = CreateWindowEx(
            0,
            WindowClassName,
            graphicsHost.IsCanvasActive ? "Axiom CANVAS" : "Axiom SCREEN",
            windowStyle,
            position.X,
            position.Y,
            windowWidth,
            windowHeight,
            IntPtr.Zero,
            IntPtr.Zero,
            IntPtr.Zero,
            IntPtr.Zero);

        if (Hwnd == IntPtr.Zero)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Failed to create native SCREEN HWND.");
        }

        _windowGcHandle = GCHandle.Alloc(this);
        try
        {
            SetWindowLongPtr(Hwnd, -21, GCHandle.ToIntPtr(_windowGcHandle));
            ShowScrollBar(Hwnd, SbVert, false);
            (_clientWidth, _clientHeight) = GetClientSize(Hwnd);
            if (_gpuRenderer is not null) _gpuRenderer.AttachWindow(Hwnd, _clientWidth, _clientHeight);
            else _renderer = new Direct3D11SwapChainRenderer(Hwnd, _clientWidth, _clientHeight);
        }
        catch
        {
            SetWindowLongPtr(Hwnd, -21, IntPtr.Zero);
            if (_windowGcHandle.IsAllocated)
            {
                _windowGcHandle.Free();
            }

            DestroyWindow(Hwnd);
            throw;
        }
    }

    public event EventHandler? ClosingByUser;
    public event EventHandler? Closed;

    public IntPtr Hwnd { get; private set; }
    public bool IsVisible => Hwnd != IntPtr.Zero && IsWindowVisible(Hwnd);

    private static (int X, int Y) ResolveWindowPosition(int screenMode, int windowWidth, int windowHeight)
    {
        // SCREEN 10 выбирает монитор по окну IDE; окно должно появиться
        // на этом мониторе, а не на том, который выбрала бы система.
        if (screenMode == 10 &&
            ScreenModeSizeProvider.TryGetTargetWorkArea(out var left, out var top, out var workWidth, out var workHeight))
        {
            var x = left + Math.Max(0, (workWidth - windowWidth) / 2);
            var y = top + Math.Max(0, (workHeight - windowHeight) / 2);
            return (x, y);
        }

        return (CwUseDefault, CwUseDefault);
    }

    public void Show()
    {
        ShowWindow(Hwnd, SwShowNormal);
        // Первый ShowWindow может использовать SW_HIDE из STARTUPINFO скрытого
        // служебного процесса Electron. Следующий вызов явно показывает SCREEN.
        if (!IsVisible) ShowWindow(Hwnd, SwShowNormal);
        UpdateWindow(Hwnd);
        Activate();
    }

    public void Activate()
    {
        if (_closed || Hwnd == IntPtr.Zero) return;
        // Объединение очередей ввода через AttachThreadInput превращает смену
        // активности в ожидание чужого оконного потока и может остановить запуск.
        SetForegroundWindow(Hwnd);
        SetFocus(Hwnd);
    }

    public void PresentFrame(ScreenFramebufferSnapshot? frame)
    {
        if (frame is null || _closed)
        {
            return;
        }

        _lastFrame = frame;
        UpdateVerticalScrollBar();
        _renderer?.PresentFrame(frame);
    }

    public void Close()
    {
        if (_closed)
        {
            return;
        }

        DestroyWindow(Hwnd);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Close();
        GC.SuppressFinalize(this);
    }

    ~NativeGraphicsScreenWindow()
    {
        if (_windowGcHandle.IsAllocated)
        {
            _windowGcHandle.Free();
        }
    }

    private IntPtr WindowProc(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam)
    {
        switch (message)
        {
            case WmClose:
                _graphicsHost.RecordNativeDiagnostic(hwnd, "window.close-request", message);
                ClosingByUser?.Invoke(this, EventArgs.Empty);
                DestroyWindow(hwnd);
                return IntPtr.Zero;

            case WmDestroy:
                _graphicsHost.RecordNativeDiagnostic(hwnd, "window.destroy", message);
                HandleDestroyed();
                return IntPtr.Zero;

            case WmSize:
                if ((int)wParam != SizeMinimized)
                {
                    HandleResize(GetLowWord(lParam), GetHighWord(lParam));
                }

                return IntPtr.Zero;

            case WmPaint:
                HandlePaint();
                return IntPtr.Zero;

            case WmVScroll:
                HandleVerticalScroll(GetLowWord(wParam));
                return IntPtr.Zero;

            case WmMouseActivate:
                SetFocus(Hwnd);
                return new IntPtr(MaActivate);

            case WmKeyDown:
                if (IgnoreAltGrCompanion(hwnd, message, (int)wParam, lParam)) return IntPtr.Zero;
                HandleKeyDown((int)wParam, lParam);
                RecordModifierDiagnostic(hwnd, "modifier.down", message, (int)wParam, lParam);
                return IntPtr.Zero;

            case WmKeyUp:
                if (IgnoreAltGrCompanion(hwnd, message, (int)wParam, lParam)) return IntPtr.Zero;
                HandleKeyUp((int)wParam, lParam);
                RecordModifierDiagnostic(hwnd, "modifier.up", message, (int)wParam, lParam);
                return IntPtr.Zero;

            case WmSysKeyDown:
            case WmSysKeyUp:
                if (IgnoreAltGrCompanion(hwnd, message, (int)wParam, lParam)) return IntPtr.Zero;
                if (message == WmSysKeyDown) HandleKeyDown((int)wParam, lParam);
                else HandleKeyUp((int)wParam, lParam);
                RecordModifierDiagnostic(hwnd, message == WmSysKeyDown ? "modifier.down" : "modifier.up",
                    message, (int)wParam, lParam);
                var systemKeyStart = Environment.TickCount64;
                var systemKeyResult = DefWindowProc(hwnd, message, wParam, lParam);
                RecordModifierDiagnostic(hwnd, "modifier.system-return", message, (int)wParam, lParam,
                    Environment.TickCount64 - systemKeyStart);
                return systemKeyResult;

            case WmSysCommand when ((int)wParam & 0xFFF0) == ScKeyMenu && lParam == IntPtr.Zero:
                // A bare Alt/F10 activates a menu loop even though SCREEN/CANVAS has
                // no application menu. That modal loop consumes subsequent key input.
                // Keep explicit menu accelerators (e.g. Alt+Space) and other commands.
                _graphicsHost.RecordNativeDiagnostic(hwnd, "menu.key-command-suppressed", message);
                return IntPtr.Zero;

            case WmSysCommand when ((int)wParam & 0xFFF0) == ScKeyMenu:
                _graphicsHost.RecordNativeDiagnostic(hwnd, "menu.key-command", message);
                var menuStart = Environment.TickCount64;
                var menuResult = DefWindowProc(hwnd, message, wParam, lParam);
                _graphicsHost.RecordNativeDiagnostic(hwnd, "menu.key-command-return", message,
                    handlerDurationMs: Environment.TickCount64 - menuStart);
                return menuResult;

            case WmEnterMenuLoop:
            case WmExitMenuLoop:
                _graphicsHost.RecordNativeDiagnostic(hwnd,
                    message == WmEnterMenuLoop ? "menu.enter" : "menu.exit", message);
                return DefWindowProc(hwnd, message, wParam, lParam);

            case WmChar:
                HandleChar((char)(int)wParam);
                return IntPtr.Zero;

            case WmSetFocus:
                _graphicsHost.RecordNativeDiagnostic(hwnd, "window.focus", message);
                return DefWindowProc(hwnd, message, wParam, lParam);

            case WmKillFocus:
                ResetHeldInput();
                _graphicsHost.RecordNativeDiagnostic(hwnd, "window.blur", message);
                return IntPtr.Zero;

            case WmActivate:
                if (GetLowWord(wParam) == 0) ResetHeldInput();
                _graphicsHost.RecordNativeDiagnostic(hwnd,
                    GetLowWord(wParam) == 0 ? "window.deactivate" : "window.activate", message);
                return DefWindowProc(hwnd, message, wParam, lParam);

            case WmActivateApp:
                if (wParam == IntPtr.Zero) ResetHeldInput();
                return DefWindowProc(hwnd, message, wParam, lParam);

            case WmCaptureChanged:
                // Repeated SetCapture may notify even when this window keeps capture.
                if (lParam != hwnd && _capturedMouseButtons != 0) ResetHeldInput();
                RecordMouseDiagnostic(hwnd, message, lParam == hwnd ? "mouse.capture-retained" : "mouse.capture-changed");
                return IntPtr.Zero;

            case WmDpiChanged:
                HandleDpiChanged(lParam);
                return IntPtr.Zero;

            case WmMouseMove:
                // Наведение не должно отбирать клавиатурный фокус у IDE.
                // Фокус передаётся при открытии, клике и WM_MOUSEACTIVATE.
                if (TryResolveMousePosition(GetX(lParam), GetY(lParam), out var moveX, out var moveY))
                {
                    _inputSink.PublishMouseMove(moveX, moveY);
                }
                return IntPtr.Zero;

            case WmLButtonDown:
                HandleMouseButton(lParam, 1, down: true);
                RecordMouseDiagnostic(hwnd, message, "mouse.button-down");
                return IntPtr.Zero;

            case WmLButtonUp:
                HandleMouseButton(lParam, 1, down: false);
                RecordMouseDiagnostic(hwnd, message, "mouse.button-up");
                return IntPtr.Zero;

            case WmRButtonDown:
                HandleMouseButton(lParam, 2, down: true);
                RecordMouseDiagnostic(hwnd, message, "mouse.button-down");
                return IntPtr.Zero;

            case WmRButtonUp:
                HandleMouseButton(lParam, 2, down: false);
                RecordMouseDiagnostic(hwnd, message, "mouse.button-up");
                return IntPtr.Zero;

            case WmMButtonDown:
                HandleMouseButton(lParam, 3, down: true);
                RecordMouseDiagnostic(hwnd, message, "mouse.button-down");
                return IntPtr.Zero;

            case WmMButtonUp:
                HandleMouseButton(lParam, 3, down: false);
                RecordMouseDiagnostic(hwnd, message, "mouse.button-up");
                return IntPtr.Zero;

            case WmMouseWheel:
                // Колесо не активирует окно и не создаёт событие, если
                // указатель находится в чёрном поле вне кадра.
                if (TryResolveMousePositionFromScreenPoint(lParam, out var wheelX, out var wheelY))
                {
                    _inputSink.PublishMouseWheel(GetWheelDelta(wParam), wheelX, wheelY);
                }
                return IntPtr.Zero;

            default:
                return DefWindowProc(hwnd, message, wParam, lParam);
        }
    }

    // Scan code and the extended-key bit identify the physical key even when
    // left/right modifiers or main/numpad digits share a logical Axiom name.
    // Messages without a scan code use their virtual key as a fallback.
    private static int PhysicalKeyId(int virtualKey, IntPtr lParam)
    {
        var scan = (int)(((long)lParam >> 16) & 0x1FF);
        return (scan & 0xFF) == 0 ? virtualKey : 0x10000 | scan;
    }

    private void RecordModifierDiagnostic(IntPtr hwnd, string eventName, int message, int virtualKey,
        IntPtr lParam, long? durationMs = null)
    {
        if (virtualKey is not (0x10 or 0x11 or 0x12 or >= 0xA0 and <= 0xA5)) return;
        // Repeated key-down messages are not new physical transitions.
        if (message is WmKeyDown or WmSysKeyDown && ((long)lParam & (1L << 30)) != 0) return;
        _graphicsHost.RecordNativeDiagnostic(hwnd, eventName, message, virtualKey, lParam, durationMs);
    }

    // Windows represents AltGr as a paired left-Ctrl/right-Alt sequence.
    // Inspect only the next queued message for this window; do not remove it.
    // Matching the native timestamp and direction avoids suppressing ordinary
    // Ctrl and Alt chords with independently timed transitions.
    internal static bool IsAltGrCompanion(int message, int key, IntPtr bits, uint time,
        int nextMessage, int nextKey, IntPtr nextBits, uint nextTime)
    {
        if (key != 0x11 || ((long)bits & (1L << 24)) != 0 ||
            nextKey != 0x12 || ((long)nextBits & (1L << 24)) == 0 || time != nextTime)
            return false;
        return (message is WmKeyDown or WmSysKeyDown && nextMessage is WmKeyDown or WmSysKeyDown) ||
               (message is WmKeyUp or WmSysKeyUp && nextMessage is WmKeyUp or WmSysKeyUp);
    }

    private bool IgnoreAltGrCompanion(IntPtr hwnd, int message, int key, IntPtr bits)
    {
        if (key != 0x11 || ((long)bits & (1L << 24)) != 0) return false;
        var time = unchecked((uint)GetMessageTime());
        if (!PeekMessage(out var next, hwnd, WmKeyDown, WmSysKeyUp, 0) || next.Hwnd != hwnd ||
            !IsAltGrCompanion(message, key, bits, time, (int)next.Message, (int)next.WParam,
                next.LParam, next.Time)) return false;
        _graphicsHost.RecordNativeDiagnostic(hwnd, "modifier.altgr-companion-suppressed",
            message, key, bits);
        return true;
    }

    private void HandleKeyDown(int virtualKey, IntPtr lParam)
    {
        if (TryMapVirtualKey(virtualKey, out var keyName))
        {
            var physicalKey = PhysicalKeyId(virtualKey, lParam);
            if (_heldKeys.TryGetValue(physicalKey, out var previous) && previous != keyName)
                ReleasePhysicalKey(physicalKey);
            _heldKeys[physicalKey] = keyName;
            _inputSink.SetKeyDown(keyName);
            if (!_inputSink.IsWaitingForInput && ShouldEnqueueKeyDown(virtualKey))
            {
                _inputSink.EnqueueKey(keyName);
            }
        }
    }

    private void HandleKeyUp(int virtualKey, IntPtr lParam) =>
        ReleasePhysicalKey(PhysicalKeyId(virtualKey, lParam));

    private void ReleasePhysicalKey(int physicalKey)
    {
        if (_heldKeys.Remove(physicalKey, out var keyName) && !_heldKeys.ContainsValue(keyName))
            _inputSink.SetKeyUp(keyName);
    }

    private void HandleChar(char character)
    {
        if (character == '\r')
        {
            if (_inputSink.IsWaitingForInput)
            {
                _inputSink.SubmitInput();
            }

            return;
        }

        if (character == '\b')
        {
            if (_inputSink.IsWaitingForInput)
            {
                _inputSink.BackspaceInputCharacter();
            }

            return;
        }

        if (_inputSink.IsWaitingForInput)
        {
            _inputSink.AppendInputCharacter(character);
        }
        else if (ShouldEnqueueChar(character))
        {
            _inputSink.EnqueueKey(character.ToString());
        }
    }

    private void ResetHeldInput()
    {
        foreach (var key in _heldKeys.Values.Distinct()) _inputSink.SetKeyUp(key);
        _heldKeys.Clear();
        var buttons = _capturedMouseButtons;
        _capturedMouseButtons = 0;
        // Потеря фокуса или захвата публикует синтетическое отпускание:
        // обработчик ON MOUSE(..., "UP") не остаётся в ожидании события,
        // которое уже не придёт.
        for (var button = 1; button <= 3; button++)
        {
            if ((buttons & GetMouseButtonMask(button)) != 0)
            {
                _inputSink.PublishMouseButtonReleaseKeepPosition(button);
            }
        }

        if (buttons != 0 && GetCapture() == Hwnd) ReleaseCapture();
    }

    private void HandleMouseButton(IntPtr lParam, int button, bool down)
    {
        // Явный клик может активировать окно; наведение и колесо — нет.
        SetFocus(Hwnd);
        var hasMappedPosition = TryResolveMousePosition(GetX(lParam), GetY(lParam), out var mouseX, out var mouseY);
        var buttonMask = GetMouseButtonMask(button);

        if (down)
        {
            if (!hasMappedPosition)
            {
                return;
            }

            // Keep the existing capture while additional buttons are pressed.
            if (GetCapture() != Hwnd) SetCapture(Hwnd);
            _capturedMouseButtons |= buttonMask;
            _inputSink.PublishMouseButtonPress(button, mouseX, mouseY);
            return;
        }

        var wasCaptured = (_capturedMouseButtons & buttonMask) != 0;
        _capturedMouseButtons &= ~buttonMask;
        // Поздний WM_*BUTTONUP после синтетического отпускания не создаёт
        // второе событие.
        if (wasCaptured)
        {
            if (hasMappedPosition)
            {
                _inputSink.PublishMouseButtonRelease(button, mouseX, mouseY);
            }
            else
            {
                _inputSink.PublishMouseButtonReleaseKeepPosition(button);
            }
        }

        if (_capturedMouseButtons == 0 && GetCapture() == Hwnd)
        {
            ReleaseCapture();
        }
    }

    private void RecordMouseDiagnostic(IntPtr hwnd, int message, string eventName) =>
        _graphicsHost.RecordNativeDiagnostic(hwnd, eventName, message, mouseButtons: _capturedMouseButtons);

    private static int GetMouseButtonMask(int button) => button switch
    {
        1 => 0b001,
        2 => 0b010,
        3 => 0b100,
        _ => 0
    };

    private bool TryResolveMousePositionFromScreenPoint(IntPtr lParam, out int mouseX, out int mouseY)
    {
        var point = new Point
        {
            X = GetX(lParam),
            Y = GetY(lParam)
        };

        if (ScreenToClient(Hwnd, ref point))
        {
            return TryResolveMousePosition(point.X, point.Y, out mouseX, out mouseY);
        }

        mouseX = -1;
        mouseY = -1;
        _inputSink.SetMousePosition(-1, -1);
        return false;
    }

    private bool TryResolveMousePosition(int clientX, int clientY, out int mouseX, out int mouseY)
    {
        var frameWidth = _lastFrame?.Width ?? _graphicsHost.ScreenWidth;
        var frameHeight = _lastFrame?.Height ?? _graphicsHost.ScreenHeight;
        if (frameWidth <= 0 || frameHeight <= 0)
        {
            frameWidth = _clientWidth;
            frameHeight = _clientHeight;
        }

        if (!TryMapClientPointToFramebuffer(clientX, clientY, _clientWidth, _clientHeight, frameWidth, frameHeight, out mouseX, out mouseY))
        {
            mouseX = -1;
            mouseY = -1;
            _inputSink.SetMousePosition(-1, -1);
            return false;
        }

        return true;
    }

    internal static bool TryMapClientPointToFramebuffer(
        int clientX,
        int clientY,
        int clientWidth,
        int clientHeight,
        int framebufferWidth,
        int framebufferHeight,
        out int framebufferX,
        out int framebufferY)
    {
        framebufferX = -1;
        framebufferY = -1;

        if (clientWidth <= 0 ||
            clientHeight <= 0 ||
            framebufferWidth <= 0 ||
            framebufferHeight <= 0)
        {
            return false;
        }

        var scale = Math.Min((double)clientWidth / framebufferWidth, (double)clientHeight / framebufferHeight);
        var scaledWidth = Math.Max(1, (int)Math.Floor(framebufferWidth * scale));
        var scaledHeight = Math.Max(1, (int)Math.Floor(framebufferHeight * scale));
        var offsetX = (clientWidth - scaledWidth) / 2;
        var offsetY = (clientHeight - scaledHeight) / 2;

        if (clientX < offsetX ||
            clientY < offsetY ||
            clientX >= offsetX + scaledWidth ||
            clientY >= offsetY + scaledHeight)
        {
            return false;
        }

        framebufferX = (clientX - offsetX) * framebufferWidth / scaledWidth;
        framebufferY = (clientY - offsetY) * framebufferHeight / scaledHeight;
        return true;
    }

    private void HandleVerticalScroll(int request)
    {
        if (!_graphicsHost.TryGetScreenTextScrollState(out var state) || !state.HasOverflow)
        {
            return;
        }

        var currentPosition = state.FirstVisibleRow - 1;
        var targetPosition = request switch
        {
            SbLineUp => currentPosition - 1,
            SbLineDown => currentPosition + 1,
            SbPageUp => currentPosition - state.VisibleRows,
            SbPageDown => currentPosition + state.VisibleRows,
            SbTop => 0,
            SbBottom => state.MaxFirstVisibleRow - 1,
            SbThumbPosition or SbThumbTrack => GetScrollTrackPosition(currentPosition),
            _ => currentPosition
        };

        _graphicsHost.SetScreenTextFirstVisibleRow(targetPosition + 1);
    }

    private int GetScrollTrackPosition(int fallbackPosition)
    {
        var info = new ScrollInfo
        {
            cbSize = (uint)Marshal.SizeOf<ScrollInfo>(),
            fMask = SifTrackPos
        };

        return GetScrollInfo(Hwnd, SbVert, ref info)
            ? info.nTrackPos
            : fallbackPosition;
    }

    private void UpdateVerticalScrollBar()
    {
        var showVerticalScrollBar = _graphicsHost.TryGetScreenTextScrollState(out var state) && state.HasOverflow;
        SetVerticalScrollBarVisible(showVerticalScrollBar);

        if (!showVerticalScrollBar)
        {
            return;
        }

        var info = new ScrollInfo
        {
            cbSize = (uint)Marshal.SizeOf<ScrollInfo>(),
            fMask = SifRange | SifPage | SifPos,
            nMin = 0,
            nMax = state.TotalRows - 1,
            nPage = (uint)state.VisibleRows,
            nPos = state.FirstVisibleRow - 1
        };

        SetScrollInfo(Hwnd, SbVert, ref info, true);
    }

    private void SetVerticalScrollBarVisible(bool visible)
    {
        if (_isVerticalScrollBarVisible == visible)
        {
            return;
        }

        ShowScrollBar(Hwnd, SbVert, visible);
        _isVerticalScrollBarVisible = visible;
        ResizeRendererToCurrentClientSize();
    }

    private void ResizeRendererToCurrentClientSize()
    {
        var (width, height) = GetClientSize(Hwnd);
        if (width == _clientWidth && height == _clientHeight)
        {
            return;
        }

        _clientWidth = width;
        _clientHeight = height;
        _gpuRenderer?.Resize(width, height);
        _renderer?.Resize(width, height);
    }

    private void HandleDpiChanged(IntPtr lParam)
    {
        // lParam указывает на RECT рекомендуемого размера в новых DPI-единицах.
        // Размер окна и клиентской области пересчитываются, чтобы
        // client-to-framebuffer продолжал работать в физических пикселях.
        if (lParam == IntPtr.Zero)
        {
            return;
        }

        var suggested = Marshal.PtrToStructure<Rect>(lParam);
        var width = Math.Max(1, suggested.Right - suggested.Left);
        var height = Math.Max(1, suggested.Bottom - suggested.Top);
        SetWindowPos(Hwnd, IntPtr.Zero, suggested.Left, suggested.Top, width, height,
            SwpNoZOrder | SwpNoActivate);
        ResizeRendererToCurrentClientSize();
    }

    private void HandleResize(int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            return;
        }

        _clientWidth = width;
        _clientHeight = height;
        _gpuRenderer?.Resize(width, height);
        _renderer?.Resize(width, height);
        if (_lastFrame is not null)
        {
            _renderer?.PresentFrame(_lastFrame);
        }
    }

    private void HandlePaint()
    {
        ValidateRect(Hwnd, IntPtr.Zero);
        _gpuRenderer?.Repaint();
        if (_lastFrame is not null)
        {
            _renderer?.PresentFrame(_lastFrame);
        }
    }

    private void HandleDestroyed()
    {
        if (_closed)
        {
            return;
        }

        _closed = true;
        try
        {
            ResetHeldInput();
            if (_capturedMouseButtons != 0)
            {
                ReleaseCapture();
            }

            _capturedMouseButtons = 0;
            _gpuRenderer?.DetachWindow();
            _renderer?.Dispose();
            _renderer = null;
        }
        finally
        {
            if (_windowGcHandle.IsAllocated)
            {
                _windowGcHandle.Free();
            }

            Hwnd = IntPtr.Zero;
            Closed?.Invoke(this, EventArgs.Empty);
        }
    }

    private static void RegisterWindowClass()
    {
        if (s_windowClassAtom != 0)
        {
            return;
        }

        var windowClass = new WndClass
        {
            style = CsHRedraw | CsVRedraw,
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(StaticWndProc),
            hInstance = IntPtr.Zero,
            hCursor = LoadCursor(IntPtr.Zero, new IntPtr(IdcArrow)),
            lpszClassName = WindowClassName
        };

        s_windowClassAtom = RegisterClass(ref windowClass);
        if (s_windowClassAtom == 0)
        {
            var error = Marshal.GetLastWin32Error();
            if (error != ErrorClassAlreadyExists)
            {
                throw new Win32Exception(error, "Failed to register native SCREEN window class.");
            }

            s_windowClassAtom = 1;
        }
    }

    private static IntPtr DispatchWindowMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam)
    {
        var userData = GetWindowLongPtr(hwnd, -21);
        if (userData != IntPtr.Zero)
        {
            var handle = GCHandle.FromIntPtr(userData);
            if (handle.Target is NativeGraphicsScreenWindow window)
            {
                return window.WindowProc(hwnd, message, wParam, lParam);
            }
        }

        return DefWindowProc(hwnd, message, wParam, lParam);
    }

    private static bool TryMapVirtualKey(int virtualKey, out string keyName)
    {
        keyName = virtualKey switch
        {
            0x25 => "LEFT",
            0x26 => "UP",
            0x27 => "RIGHT",
            0x28 => "DOWN",
            0x1B => "ESC",
            0x0D => "ENTER",
            0x08 => "BACKSPACE",
            0x09 => "TAB",
            0x20 => "SPACE",
            0x2E => "DELETE",
            0x2D => "INSERT",
            0x24 => "HOME",
            0x23 => "END",
            0x21 => "PAGEUP",
            0x22 => "PAGEDOWN",
            0x10 or 0xA0 or 0xA1 => "SHIFT",
            0x11 or 0xA2 or 0xA3 => "CTRL",
            0x12 or 0xA4 or 0xA5 => "ALT",
            >= 0x30 and <= 0x39 => ((char)virtualKey).ToString(),
            >= 0x41 and <= 0x5A => ((char)virtualKey).ToString(),
            >= 0x60 and <= 0x69 => ((char)('0' + virtualKey - 0x60)).ToString(),
            >= 0x70 and <= 0x7B => $"F{virtualKey - 0x70 + 1}",
            _ => string.Empty
        };

        return keyName.Length != 0;
    }

    internal static bool ShouldEnqueueKeyDown(int virtualKey) =>
        virtualKey is not (>= 0x30 and <= 0x39) and not (>= 0x41 and <= 0x5A)
            and not (>= 0x60 and <= 0x69) and not (0x10 or 0x11 or 0x12)
            and not (>= 0xA0 and <= 0xA5);

    internal static bool ShouldEnqueueChar(char character) =>
        !char.IsControl(character) && character != ' ';

    private static short GetX(IntPtr lParam) => unchecked((short)((long)lParam & 0xFFFF));

    private static short GetY(IntPtr lParam) => unchecked((short)(((long)lParam >> 16) & 0xFFFF));

    private static int GetWheelDelta(IntPtr wParam) => unchecked((short)(((long)wParam >> 16) & 0xFFFF));

    private static int GetLowWord(IntPtr value) => unchecked((short)((long)value & 0xFFFF));

    private static int GetHighWord(IntPtr value) => unchecked((short)(((long)value >> 16) & 0xFFFF));

    private static (int Width, int Height) GetClientSize(IntPtr hwnd)
    {
        if (!GetClientRect(hwnd, out var rect))
        {
            return (1, 1);
        }

        return (Math.Max(1, rect.Right - rect.Left), Math.Max(1, rect.Bottom - rect.Top));
    }

    private delegate IntPtr WndProc(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClass
    {
        public int style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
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

    [DllImport("user32.dll")]
    private static extern int GetMessageTime();

    [DllImport("user32.dll", EntryPoint = "PeekMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PeekMessage(out NativeMessage message, IntPtr hwnd,
        uint min, uint max, uint flags);

    [StructLayout(LayoutKind.Sequential)]
    private struct ScrollInfo
    {
        public uint cbSize;
        public int fMask;
        public int nMin;
        public int nMax;
        public uint nPage;
        public int nPos;
        public int nTrackPos;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClass(ref WndClass lpWndClass);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(int dwExStyle, string lpClassName, string lpWindowName, int dwStyle, int x, int y, int nWidth, int nHeight, IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool AdjustWindowRectEx(ref Rect lpRect, int dwStyle, bool bMenu, int dwExStyle);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, int flags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetClientRect(IntPtr hWnd, out Rect lpRect);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool UpdateWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr SetFocus(IntPtr hWnd);

    [DllImport("user32.dll", EntryPoint = "LoadCursorW")]
    private static extern IntPtr LoadCursor(IntPtr instance, IntPtr name);

    [DllImport("user32.dll")]
    private static extern IntPtr GetCapture();

    [DllImport("user32.dll")]
    private static extern IntPtr SetCapture(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern bool ScreenToClient(IntPtr hWnd, ref Point point);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr DefWindowProc(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ValidateRect(IntPtr hWnd, IntPtr lpRect);

    [DllImport("user32.dll")]
    private static extern bool ShowScrollBar(IntPtr hWnd, int wBar, bool bShow);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetScrollInfo(IntPtr hWnd, int nBar, ref ScrollInfo lpsi);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetScrollInfo(IntPtr hWnd, int nBar, ref ScrollInfo lpsi, bool redraw);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    private static IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr value) =>
        IntPtr.Size == 8
            ? SetWindowLongPtr64(hWnd, nIndex, value)
            : new IntPtr(SetWindowLong32(hWnd, nIndex, value.ToInt32()));

    private static IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex) =>
        IntPtr.Size == 8
            ? GetWindowLongPtr64(hWnd, nIndex)
            : new IntPtr(GetWindowLong32(hWnd, nIndex));
}
