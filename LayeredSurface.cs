using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace HwndMarimba;

/// <summary>
/// Reusable zero-copy 32-bit premultiplied ARGB DIBSection backed by a Win32 memory DC,
/// enabling flicker-free per-pixel alpha rendering via UpdateLayeredWindow with zero extra premultiply pass.
/// </summary>
public sealed unsafe class LayeredSurface : IDisposable
{
    private IntPtr _memDc = IntPtr.Zero;
    private IntPtr _hDib = IntPtr.Zero;
    private IntPtr _oldObj = IntPtr.Zero;
    private IntPtr _dibBits = IntPtr.Zero;
    private Bitmap? _bitmap;
    private Graphics? _graphics;
    private int _width;
    private int _height;
    private bool _disposed;

    public int Width => _width;
    public int Height => _height;

    public LayeredSurface(int width, int height)
    {
        Allocate(Math.Max(1, width), Math.Max(1, height));
    }

    public void EnsureSize(int width, int height)
    {
        if (_disposed) return;
        int w = Math.Max(1, width);
        int h = Math.Max(1, height);
        if (w == _width && h == _height && _hDib != IntPtr.Zero)
            return;
        ReleaseGdi();
        Allocate(w, h);
    }

    private void Allocate(int width, int height)
    {
        _width = width;
        _height = height;

        IntPtr screenDc = NativeMethods.GetDC(IntPtr.Zero);
        try
        {
            _memDc = NativeMethods.CreateCompatibleDC(screenDc);
            var bmi = new NativeMethods.BITMAPINFO
            {
                bmiHeader = new NativeMethods.BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<NativeMethods.BITMAPINFOHEADER>(),
                    biWidth = _width,
                    biHeight = -_height, // Top-down DIB
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = 0 // BI_RGB
                }
            };

            _hDib = NativeMethods.CreateDIBSection(_memDc, ref bmi, 0, out _dibBits, IntPtr.Zero, 0);
            if (_hDib == IntPtr.Zero || _dibBits == IntPtr.Zero)
                throw new InvalidOperationException($"Failed to allocate {_width}x{_height} PArgb DIBSection.");

            _oldObj = NativeMethods.SelectObject(_memDc, _hDib);
            _bitmap = new Bitmap(_width, _height, _width * 4, PixelFormat.Format32bppPArgb, _dibBits);
            _bitmap.SetResolution(96f, 96f);
            _graphics = Graphics.FromImage(_bitmap);
        }
        finally
        {
            NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    public void BlitToDc(IntPtr hdcDst, int dstX = 0, int dstY = 0)
    {
        if (_disposed || hdcDst == IntPtr.Zero || _memDc == IntPtr.Zero) return;
        NativeMethods.BitBlt(hdcDst, dstX, dstY, _width, _height, _memDc, 0, 0, NativeMethods.SRCCOPY);
    }

    public void RenderAndPresent(IntPtr targetHwnd, int dstX, int dstY, Action<Graphics> draw, float originOffsetX = 0f, float originOffsetY = 0f)
    {
        if (_disposed || targetHwnd == IntPtr.Zero || _graphics == null || _dibBits == IntPtr.Zero)
            return;

        RenderToBuffer(draw, originOffsetX, originOffsetY);

        IntPtr screenDc = NativeMethods.GetDC(IntPtr.Zero);
        try
        {
            var dstPt = new NativeMethods.POINT { X = dstX, Y = dstY };
            var size = new NativeMethods.SIZE { CX = _width, CY = _height };
            var srcPt = new NativeMethods.POINT { X = 0, Y = 0 };
            var blend = new NativeMethods.BLENDFUNCTION
            {
                BlendOp = NativeMethods.AC_SRC_OVER,
                BlendFlags = 0,
                SourceConstantAlpha = 255,
                AlphaFormat = NativeMethods.AC_SRC_ALPHA
            };

            NativeMethods.UpdateLayeredWindow(
                targetHwnd,
                screenDc,
                ref dstPt,
                ref size,
                _memDc,
                ref srcPt,
                0,
                ref blend,
                NativeMethods.ULW_ALPHA);
        }
        finally
        {
            NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    public void RenderToBuffer(Action<Graphics> draw, float originOffsetX = 0f, float originOffsetY = 0f)
    {
        if (_disposed || _graphics == null || _dibBits == IntPtr.Zero)
            return;

        new Span<uint>((void*)_dibBits, _width * _height).Clear();

        _graphics.ResetClip();
        _graphics.ResetTransform();
        if (originOffsetX != 0f || originOffsetY != 0f)
            _graphics.TranslateTransform(originOffsetX, originOffsetY);

        draw(_graphics);
        _graphics.Flush(FlushIntention.Sync);
    }

    /// <summary>
    /// Diagnostic helper used by --selftest to verify GDI+ PArgb output satisfies r,g,b &lt;= a on every pixel.
    /// </summary>
    public int CountPremultiplyViolations()
    {
        if (_disposed || _dibBits == IntPtr.Zero) return -1;
        uint* ptr = (uint*)_dibBits;
        uint* end = ptr + (long)_width * _height;
        int violations = 0;
        while (ptr < end)
        {
            uint px = *ptr++;
            if (px == 0) continue;
            uint a = px >> 24;
            uint r = (px >> 16) & 0xFF;
            uint g = (px >> 8) & 0xFF;
            uint b = px & 0xFF;
            if (r > a || g > a || b > a)
                violations++;
        }
        return violations;
    }

    private void ReleaseGdi()
    {
        _graphics?.Dispose();
        _graphics = null;
        _bitmap?.Dispose();
        _bitmap = null;

        if (_memDc != IntPtr.Zero)
        {
            if (_oldObj != IntPtr.Zero)
            {
                NativeMethods.SelectObject(_memDc, _oldObj);
                _oldObj = IntPtr.Zero;
            }
            if (_hDib != IntPtr.Zero)
            {
                NativeMethods.DeleteObject(_hDib);
                _hDib = IntPtr.Zero;
            }
            NativeMethods.DeleteDC(_memDc);
            _memDc = IntPtr.Zero;
        }
        _dibBits = IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ReleaseGdi();
    }
}
