using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using AzumiFloat.Windows.Data;
using AzumiFloat.Windows.Interop;

namespace AzumiFloat.Windows.Services;

public sealed class WindowController : IDisposable
{
    private const int HotkeyToggleId = 0xA101;
    private const int HotkeyQuickAddId = 0xA102;
    private const int SnapThresholdPx = 16;
    private const int ResizeBorderPx = 6;

    private readonly Window _window;
    private readonly Func<FloatMode> _getMode;
    private readonly Func<bool> _getAutoHideOnFullscreen;
    private readonly DispatcherTimer _fullscreenTimer;

    private IntPtr _hwnd;
    private HwndSource? _hwndSource;
    private bool _isHiddenByFullscreen;
    private bool _allowActivation;

    public event Action? ToggleHotkeyPressed;
    public event Action? QuickAddHotkeyPressed;
    public event Action<double, double, double, double, string>? PositionChanged;

    public WindowController(Window window, Func<FloatMode> getMode, Func<bool> getAutoHideOnFullscreen)
    {
        _window = window;
        _getMode = getMode;
        _getAutoHideOnFullscreen = getAutoHideOnFullscreen;

        _window.SourceInitialized += OnSourceInitialized;
        _window.Deactivated += OnDeactivated;

        _fullscreenTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _fullscreenTimer.Tick += CheckFullscreenState;
    }

    public void StartMonitoring() => _fullscreenTimer.Start();

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(_window).Handle;
        _hwndSource = HwndSource.FromHwnd(_hwnd);
        _hwndSource?.AddHook(WndProc);

        ApplyToolAndNoActivateStyles(noActivate: true);

        // Register global hotkeys: Ctrl+Alt+T (toggle) and Ctrl+Alt+N (quick add)
        NativeMethods.RegisterHotKey(_hwnd, HotkeyToggleId,
            NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT | NativeMethods.MOD_NOREPEAT, 0x54); // 'T'
        NativeMethods.RegisterHotKey(_hwnd, HotkeyQuickAddId,
            NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT | NativeMethods.MOD_NOREPEAT, 0x4E); // 'N'
    }

    public void ApplyToolAndNoActivateStyles(bool noActivate)
    {
        if (_hwnd == IntPtr.Zero) return;
        var style = NativeMethods.GetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        style |= NativeMethods.WS_EX_TOOLWINDOW;
        if (noActivate)
        {
            style |= NativeMethods.WS_EX_NOACTIVATE;
        }
        else
        {
            style &= ~NativeMethods.WS_EX_NOACTIVATE;
        }
        NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(style));
    }

    public void SetTopMost(bool topMost)
    {
        _window.Topmost = topMost;
        if (_hwnd == IntPtr.Zero) return;
        NativeMethods.SetWindowPos(
            _hwnd,
            topMost ? NativeMethods.HWND_TOPMOST : NativeMethods.HWND_NOTOPMOST,
            0, 0, 0, 0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
    }

    public void EnsureActivatedForInput()
    {
        if (_allowActivation && _window.IsActive) return;
        ActivateForEditing();
    }

    public void ActivateForEditing()
    {
        _allowActivation = true;
        ApplyToolAndNoActivateStyles(noActivate: false);
        _window.Show();
        _window.Activate();
        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.SetForegroundWindow(_hwnd);
        }
    }

    private void OnDeactivated(object? sender, EventArgs e)
    {
        if (_allowActivation)
        {
            _allowActivation = false;
            ApplyToolAndNoActivateStyles(noActivate: true);
        }
    }

    public string SnapToMonitorEdges(bool persist = true)
    {
        if (_hwnd == IntPtr.Zero) return "Right";

        var workArea = GetCurrentMonitorWorkAreaDip();
        var side = (_window.Left + _window.Width / 2) < (workArea.Left + workArea.Width / 2) ? "Left" : "Right";

        if (_getMode() == FloatMode.Docked)
        {
            // Flush against left or right monitor edge
            _window.Left = side == "Left" ? workArea.Left : workArea.Right - _window.Width;
        }
        else
        {
            if (Math.Abs(_window.Left - workArea.Left) <= SnapThresholdPx)
            {
                _window.Left = workArea.Left + 8;
            }
            else if (Math.Abs((_window.Left + _window.Width) - workArea.Right) <= SnapThresholdPx)
            {
                _window.Left = workArea.Right - _window.Width - 8;
            }

            if (Math.Abs(_window.Top - workArea.Top) <= SnapThresholdPx)
            {
                _window.Top = workArea.Top + 8;
            }
            else if (Math.Abs((_window.Top + _window.Height) - workArea.Bottom) <= SnapThresholdPx)
            {
                _window.Top = workArea.Bottom - _window.Height - 8;
            }
        }

        // Clamp within monitor work area
        _window.Left = Math.Clamp(_window.Left, workArea.Left, Math.Max(workArea.Left, workArea.Right - _window.Width));
        _window.Top = Math.Clamp(_window.Top, workArea.Top, Math.Max(workArea.Top, workArea.Bottom - _window.Height));

        if (persist)
        {
            PositionChanged?.Invoke(_window.Left, _window.Top, _window.Width, _window.Height, side);
        }
        return side;
    }

    public Rect GetCurrentMonitorWorkAreaDip()
    {
        if (_hwnd == IntPtr.Zero)
        {
            return SystemParameters.WorkArea;
        }

        var hMon = NativeMethods.MonitorFromWindow(_hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
        var info = new NativeMethods.MONITORINFO { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        if (!NativeMethods.GetMonitorInfo(hMon, ref info))
        {
            return SystemParameters.WorkArea;
        }

        var dpi = VisualTreeHelper.GetDpi(_window);
        var left = info.rcWork.Left / dpi.DpiScaleX;
        var top = info.rcWork.Top / dpi.DpiScaleY;
        var right = info.rcWork.Right / dpi.DpiScaleX;
        var bottom = info.rcWork.Bottom / dpi.DpiScaleY;
        return new Rect(left, top, Math.Max(100, right - left), Math.Max(100, bottom - top));
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY)
        {
            var id = wParam.ToInt32();
            if (id == HotkeyToggleId)
            {
                ToggleHotkeyPressed?.Invoke();
                handled = true;
            }
            else if (id == HotkeyQuickAddId)
            {
                QuickAddHotkeyPressed?.Invoke();
                handled = true;
            }
            return IntPtr.Zero;
        }

        if (msg == NativeMethods.WM_EXITSIZEMOVE)
        {
            SnapToMonitorEdges(persist: true);
            return IntPtr.Zero;
        }

        if (msg == NativeMethods.WM_NCHITTEST && _getMode() == FloatMode.Expanded)
        {
            var screenX = (short)(lParam.ToInt64() & 0xFFFF);
            var screenY = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
            var local = _window.PointFromScreen(new Point(screenX, screenY));
            var w = _window.ActualWidth;
            var h = _window.ActualHeight;

            var left = local.X <= ResizeBorderPx;
            var right = local.X >= w - ResizeBorderPx;
            var top = local.Y <= ResizeBorderPx;
            var bottom = local.Y >= h - ResizeBorderPx;

            if (top && left) { handled = true; return new IntPtr(NativeMethods.HTTOPLEFT); }
            if (top && right) { handled = true; return new IntPtr(NativeMethods.HTTOPRIGHT); }
            if (bottom && left) { handled = true; return new IntPtr(NativeMethods.HTBOTTOMLEFT); }
            if (bottom && right) { handled = true; return new IntPtr(NativeMethods.HTBOTTOMRIGHT); }
            if (left) { handled = true; return new IntPtr(NativeMethods.HTLEFT); }
            if (right) { handled = true; return new IntPtr(NativeMethods.HTRIGHT); }
            if (top) { handled = true; return new IntPtr(NativeMethods.HTTOP); }
            if (bottom) { handled = true; return new IntPtr(NativeMethods.HTBOTTOM); }
        }

        return IntPtr.Zero;
    }

    private void CheckFullscreenState(object? sender, EventArgs e)
    {
        if (!_getAutoHideOnFullscreen())
        {
            if (_isHiddenByFullscreen)
            {
                _isHiddenByFullscreen = false;
                _window.Show();
                SetTopMost(_window.Topmost);
            }
            return;
        }

        var isFullscreen = IsForegroundAppFullscreen();
        if (isFullscreen && !_isHiddenByFullscreen && _window.IsVisible)
        {
            _isHiddenByFullscreen = true;
            _window.Hide();
        }
        else if (!isFullscreen && _isHiddenByFullscreen)
        {
            _isHiddenByFullscreen = false;
            _window.Show();
            SetTopMost(_window.Topmost);
        }
    }

    private bool IsForegroundAppFullscreen()
    {
        if (_hwnd == IntPtr.Zero) return false;

        try
        {
            if (NativeMethods.SHQueryUserNotificationState(out var state) == 0)
            {
                if (state == NativeMethods.QUERY_USER_NOTIFICATION_STATE.QUNS_RUNNING_D3D_FULL_SCREEN ||
                    state == NativeMethods.QUERY_USER_NOTIFICATION_STATE.QUNS_PRESENTATION_MODE)
                {
                    return true;
                }
            }

            var fg = NativeMethods.GetForegroundWindow();
            if (fg == IntPtr.Zero || fg == _hwnd) return false;
            if (!NativeMethods.GetWindowRect(fg, out var rect)) return false;

            var hMon = NativeMethods.MonitorFromWindow(fg, NativeMethods.MONITOR_DEFAULTTONEAREST);
            var info = new NativeMethods.MONITORINFO { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFO>() };
            if (!NativeMethods.GetMonitorInfo(hMon, ref info)) return false;

            return rect.Left <= info.rcMonitor.Left &&
                   rect.Top <= info.rcMonitor.Top &&
                   rect.Right >= info.rcMonitor.Right &&
                   rect.Bottom >= info.rcMonitor.Bottom;
        }
        catch
        {
            return false;
        }
    }

    public void Dispose()
    {
        _fullscreenTimer.Stop();
        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.UnregisterHotKey(_hwnd, HotkeyToggleId);
            NativeMethods.UnregisterHotKey(_hwnd, HotkeyQuickAddId);
        }
        _hwndSource?.RemoveHook(WndProc);
    }
}
