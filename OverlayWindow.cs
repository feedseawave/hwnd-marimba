namespace HwndMarimba;

/// <summary>
/// Pure Win32 Per-Pixel Alpha Click-Through Full-Monitor Overlay (WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOPMOST).
/// 100% transparent to all mouse clicks/drags so the user freely drags and resizes real desktop windows underneath.
/// </summary>
public sealed class OverlayWindow : NativeWindow, IDisposable
{
    private readonly LayeredSurface _surface;
    private Rectangle _screenBounds;
    private bool _disposed;

    public Rectangle ScreenBounds => _screenBounds;

    public OverlayWindow(Rectangle screenBounds)
    {
        _screenBounds = NormalizeBounds(screenBounds);
        _surface = new LayeredSurface(_screenBounds.Width, _screenBounds.Height);

        var cp = new CreateParams
        {
            Caption = "HWND-Marimba Acoustic Overlay",
            X = _screenBounds.Left,
            Y = _screenBounds.Top,
            Width = _screenBounds.Width,
            Height = _screenBounds.Height,
            Style = NativeMethods.WS_POPUP | NativeMethods.WS_VISIBLE,
            ExStyle = NativeMethods.WS_EX_LAYERED
                    | NativeMethods.WS_EX_TRANSPARENT
                    | NativeMethods.WS_EX_TOPMOST
                    | NativeMethods.WS_EX_TOOLWINDOW
                    | NativeMethods.WS_EX_NOACTIVATE
        };

        CreateHandle(cp);
    }

    public void SetBounds(Rectangle newScreenBounds)
    {
        if (_disposed) return;
        Rectangle normalized = NormalizeBounds(newScreenBounds);
        if (normalized == _screenBounds) return;

        _screenBounds = normalized;
        _surface.EnsureSize(_screenBounds.Width, _screenBounds.Height);

        if (Handle != IntPtr.Zero)
        {
            NativeMethods.SetWindowPos(
                Handle,
                NativeMethods.HWND_TOPMOST,
                _screenBounds.Left,
                _screenBounds.Top,
                _screenBounds.Width,
                _screenBounds.Height,
                NativeMethods.SWP_NOACTIVATE);
        }
    }

    public void PresentFrame(Action<Graphics> renderAction)
    {
        if (_disposed || Handle == IntPtr.Zero)
            return;

        _surface.RenderAndPresent(
            Handle,
            _screenBounds.Left,
            _screenBounds.Top,
            renderAction,
            -_screenBounds.Left,
            -_screenBounds.Top);
    }

    public void EnsureTopMost()
    {
        if (!_disposed && Handle != IntPtr.Zero)
        {
            NativeMethods.SetWindowPos(
                Handle,
                NativeMethods.HWND_TOPMOST,
                0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
        }
    }

    private static Rectangle NormalizeBounds(Rectangle r) =>
        new(r.Left, r.Top, Math.Max(320, r.Width), Math.Max(240, r.Height));

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _surface.Dispose();
        if (Handle != IntPtr.Zero)
            DestroyHandle();
    }
}
