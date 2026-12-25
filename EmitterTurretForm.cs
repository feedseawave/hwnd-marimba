using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace HwndMarimba;

/// <summary>
/// Whisper-minimal translucent glass-ring emitter orb sitting directly on the desktop.
/// Drag to move, scroll wheel to aim, click to drop a pearl/pulse, right-click for menu.
/// </summary>
public sealed class EmitterTurretForm : Form
{
    public int EmitterId { get; }
    private readonly LayeredSurface _surface;
    private float _dpiScale;
    private int _sizePx;
    private bool _hovered;
    private bool _dragging;
    private bool _movedDuringDrag;
    private Point _dragStartScreen;
    private Point _formStartPos;
    private float _lastAngleDeg = float.NaN;
    private PlayMode _lastMode;
    private bool _lastPaused;
    private int _lastBadgeIndex = -1;

    private Font _fontIdx = null!;
    private readonly StringFormat _sfCenter = new() { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
    private readonly ContextMenuStrip _menu;
    private readonly ToolStripMenuItem _burstItem;
    private readonly ToolStripMenuItem _resetItem;
    private readonly ToolStripMenuItem _removeItem;

    public event Action<int, Point>? MovedCenter;
    public event Action<int, float>? AngleScrolled;
    public event Action<int>? ClickedBurst;
    public event Action<int>? RemoveRequested;
    public event Action<int>? ResetAngleRequested;

    public EmitterTurretForm(int emitterId, Point centerScreen, float dpiScale)
    {
        EmitterId = emitterId;
        _dpiScale = Math.Max(0.75f, dpiScale);
        _sizePx = Math.Max(40, (int)Math.Round(48f * _dpiScale));
        _surface = new LayeredSurface(_sizePx, _sizePx);

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        AutoScaleMode = AutoScaleMode.None;
        Cursor = Cursors.Hand;
        Size = new Size(_sizePx, _sizePx);
        Location = new Point(centerScreen.X - _sizePx / 2, centerScreen.Y - _sizePx / 2);

        RebuildFont();

        _menu = new ContextMenuStrip { ShowImageMargin = false };
        _burstItem = new ToolStripMenuItem(Loc.T("立即发射", "Fire Burst"), null, (_, _) => ClickedBurst?.Invoke(EmitterId));
        _resetItem = new ToolStripMenuItem(Loc.T("重置角度", "Reset Angle"), null, (_, _) => ResetAngleRequested?.Invoke(EmitterId));
        _removeItem = new ToolStripMenuItem(Loc.T("移除发射点", "Remove Emitter"), null, (_, _) => RemoveRequested?.Invoke(EmitterId));
        _menu.Items.Add(_burstItem);
        _menu.Items.Add(_resetItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(_removeItem);
        _menu.Opening += (_, _) =>
        {
            _burstItem.Text = Loc.T("立即发射", "Fire Burst");
            _resetItem.Text = Loc.T("重置角度", "Reset Angle");
            _removeItem.Text = Loc.T("移除发射点", "Remove Emitter");
        };
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= NativeMethods.WS_EX_LAYERED
                        | NativeMethods.WS_EX_TOPMOST
                        | NativeMethods.WS_EX_TOOLWINDOW
                        | NativeMethods.WS_EX_NOACTIVATE;
            return cp;
        }
    }

    private void RebuildFont()
    {
        _fontIdx?.Dispose();
        _fontIdx = AppleIcons.CreateLatinFont(10f * _dpiScale, semibold: true);
    }

    public void UpdateVisual(Point centerScreen, float angleDeg, PlayMode mode, bool paused, int displayIndex, int totalCount, float dpiScale)
    {
        if (IsDisposed || !IsHandleCreated) return;

        bool sizeChanged = MathF.Abs(dpiScale - _dpiScale) > 0.02f;
        if (sizeChanged)
        {
            _dpiScale = Math.Max(0.75f, dpiScale);
            _sizePx = Math.Max(40, (int)Math.Round(48f * _dpiScale));
            _surface.EnsureSize(_sizePx, _sizePx);
            Size = new Size(_sizePx, _sizePx);
            RebuildFont();
        }

        _removeItem.Enabled = totalCount > 1;
        int targetLeft = centerScreen.X - _sizePx / 2;
        int targetTop = centerScreen.Y - _sizePx / 2;
        bool posChanged = !_dragging && (Left != targetLeft || Top != targetTop);
        if (posChanged)
            Location = new Point(targetLeft, targetTop);

        int badge = totalCount > 1 ? displayIndex + 1 : 0;
        bool redraw = sizeChanged
                   || posChanged
                   || MathF.Abs(angleDeg - _lastAngleDeg) > 0.35f
                   || mode != _lastMode
                   || paused != _lastPaused
                   || badge != _lastBadgeIndex;

        if (!redraw) return;

        _lastAngleDeg = angleDeg;
        _lastMode = mode;
        _lastPaused = paused;
        _lastBadgeIndex = badge;

        RenderNow();
    }

    private void RenderNow()
    {
        if (IsDisposed || !IsHandleCreated) return;

        float s = _dpiScale;
        float cx = _sizePx * 0.5f;
        float cy = _sizePx * 0.5f;
        Color tint = _lastPaused
            ? Color.FromArgb(165, 168, 178)
            : _lastMode == PlayMode.GravityMarbles
                ? Color.FromArgb(248, 246, 242)
                : Color.FromArgb(208, 228, 255);

        _surface.RenderAndPresent(Handle, Left, Top, g =>
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

            // Soft radial ambient mist (keeps circle reliably hit-testable)
            float haloR = (_hovered ? 21f : 18f) * s;
            using (var gp = new GraphicsPath())
            {
                gp.AddEllipse(cx - haloR, cy - haloR, haloR * 2f, haloR * 2f);
                using var pgb = new PathGradientBrush(gp)
                {
                    CenterColor = Color.FromArgb(_hovered ? 72 : 34, tint),
                    SurroundColors = [Color.FromArgb(4, tint)]
                };
                g.FillPath(pgb, gp);
            }

            // Frosted obsidian core disc
            float midR = (_hovered ? 12.2f : 10.8f) * s;
            using (var bg = new SolidBrush(Color.FromArgb(_hovered ? 205 : 152, 20, 21, 26)))
            using (var ring = new Pen(Color.FromArgb(_hovered ? 235 : 148, tint), (_hovered ? 1.5f : 1.15f) * s))
            {
                g.FillEllipse(bg, cx - midR, cy - midR, midR * 2f, midR * 2f);
                g.DrawEllipse(ring, cx - midR, cy - midR, midR * 2f, midR * 2f);
            }

            // Minimal delicate directional arc on outer perimeter showing aim angle
            float arcR = midR + 3.8f * s;
            using (var arcPen = new Pen(Color.FromArgb(_hovered ? 240 : 120, tint), 1.5f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawArc(arcPen, cx - arcR, cy - arcR, arcR * 2f, arcR * 2f, _lastAngleDeg - 18f, 36f);
            }

            if (_lastBadgeIndex > 0)
            {
                using var fb = new SolidBrush(Color.FromArgb(242, 255, 255, 255));
                g.DrawString(_lastBadgeIndex.ToString(), _fontIdx, fb, new RectangleF(0, 0, _sizePx, _sizePx), _sfCenter);
            }
            else
            {
                float dr = (_hovered ? 3.2f : 2.6f) * s;
                using var dot = new SolidBrush(Color.FromArgb(245, 255, 255, 255));
                g.FillEllipse(dot, cx - dr, cy - dr, dr * 2f, dr * 2f);
            }
        });
    }

    public void EnsureTopMost()
    {
        if (!IsDisposed && IsHandleCreated)
        {
            NativeMethods.SetWindowPos(
                Handle,
                NativeMethods.HWND_TOPMOST,
                0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Right)
        {
            _menu.Show(PointToScreen(e.Location));
            return;
        }
        if (e.Button == MouseButtons.Left)
        {
            _dragging = true;
            _movedDuringDrag = false;
            _dragStartScreen = Cursor.Position;
            _formStartPos = Location;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragging)
        {
            Point cur = Cursor.Position;
            int dx = cur.X - _dragStartScreen.X;
            int dy = cur.Y - _dragStartScreen.Y;
            if (!_movedDuringDrag && dx * dx + dy * dy >= 16)
                _movedDuringDrag = true;

            if (_movedDuringDrag)
            {
                Location = new Point(_formStartPos.X + dx, _formStartPos.Y + dy);
                MovedCenter?.Invoke(EmitterId, new Point(Left + _sizePx / 2, Top + _sizePx / 2));
                RenderNow();
            }
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left && _dragging)
        {
            bool wasClick = !_movedDuringDrag;
            _dragging = false;
            _movedDuringDrag = false;
            if (wasClick)
                ClickedBurst?.Invoke(EmitterId);
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        float deltaDeg = e.Delta > 0 ? -6f : 6f;
        AngleScrolled?.Invoke(EmitterId, deltaDeg);
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        _hovered = true;
        RenderNow();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hovered = false;
        RenderNow();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _surface.Dispose();
            _fontIdx?.Dispose();
            _sfCenter.Dispose();
            _menu.Dispose();
        }
        base.Dispose(disposing);
    }
}
