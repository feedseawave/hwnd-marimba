using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace HwndMarimba;

/// <summary>
/// A genuine standalone, borderless-resizable Windows 11 frosted Acrylic glass sound plate.
/// Uses true DWM Acrylic blur + native rounded corners + BitBlt from a premultiplied ARGB DIBSection
/// so typography stays razor-sharp over live blurred wallpaper/windows. Controls fade in only on hover.
/// </summary>
public sealed class ResonatorTileForm : Form
{
    public int TileNumber { get; }
    public TimbreKind Timbre { get; private set; }
    public bool IsTileMuted { get; private set; }
    public int? LockedMidi { get; private set; }

    private readonly LayeredSurface _surface;
    private PitchInfo _pitch;
    private float _vibration;
    private float _lastHitNormX = 0.5f;
    private bool _isResizing;
    private float _dpiScale = 1f;
    private string _lastPlayedNote = string.Empty;
    private double _lastPlayedFreqHz;
    private float _lastPlayedHighlight;
    private float _hoverAlpha; // 0..1 smooth fade for minimal hover-only controls
    private int _langVersion;
    private bool _dirty = true;

    private RectangleF _btnClose;
    private RectangleF _btnTimbre;
    private RectangleF _btnLock;
    private RectangleF _btnMute;
    private int _hoverBtn = -1; // 0=timbre, 1=lock, 2=mute, 3=close
    private bool _mouseDownOnBody;
    private Point _mouseDownPt;

    private Font _fontNote = null!;
    private Font _fontFreq = null!;
    private Font _fontChip = null!;
    private readonly StringFormat _sfCenter = new(StringFormatFlags.NoWrap)
    {
        Alignment = StringAlignment.Center,
        LineAlignment = StringAlignment.Center,
        Trimming = StringTrimming.EllipsisCharacter
    };

    public event Action<ResonatorTileForm, float>? PluckRequested;
    public event Action<ResonatorTileForm>? ConfigChanged;

    public ResonatorTileForm(int tileNumber, TimbreKind timbre, PitchInfo initialPitch)
    {
        TileNumber = tileNumber;
        Timbre = timbre;
        _pitch = initialPitch;
        _surface = new LayeredSurface(300, 160);

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        ShowIcon = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = false;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Color.Black;
        Text = Loc.TileTitle(tileNumber);

        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        RebuildFonts(1f);
    }

    protected override bool ShowWithoutActivation => true;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        _dpiScale = Math.Max(0.75f, DeviceDpi / 96f);
        MinimumSize = new Size((int)(136 * _dpiScale), (int)(84 * _dpiScale));
        RebuildFonts(_dpiScale);
        NativeMethods.ApplyAcrylicGlassFrame(Handle, Color.FromArgb(62, 64, 72));
        _surface.EnsureSize(Math.Max(1, ClientSize.Width), Math.Max(1, ClientSize.Height));
        LayoutControls();
        _dirty = true;
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        _dpiScale = Math.Max(0.75f, e.DeviceDpiNew / 96f);
        MinimumSize = new Size((int)(136 * _dpiScale), (int)(84 * _dpiScale));
        RebuildFonts(_dpiScale);
        LayoutControls();
        _dirty = true;
        Invalidate();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (ClientSize.Width > 0 && ClientSize.Height > 0)
            _surface.EnsureSize(ClientSize.Width, ClientSize.Height);
        LayoutControls();
        _dirty = true;
        Invalidate();
    }

    public void SyncAcousticState(PitchInfo pitch, float vibration, bool isResizing, string lastPlayedNote = "", float lastPlayedHighlight = 0f, float lastHitNormX = 0.5f, double lastPlayedFreqHz = 0)
    {
        // Smooth hover fade even when mouse enters/leaves quickly
        Point cursorClient = PointToClient(Cursor.Position);
        bool inside = ClientRectangle.Contains(cursorClient);
        float targetHover = inside ? 1f : 0f;
        float nextHover = _hoverAlpha + (targetHover - _hoverAlpha) * 0.22f;
        if (MathF.Abs(nextHover - targetHover) < 0.01f) nextHover = targetHover;

        bool langChanged = _langVersion != Loc.Version;
        if (langChanged)
        {
            _langVersion = Loc.Version;
            Text = Loc.TileTitle(TileNumber);
            RebuildFonts(_dpiScale);
        }

        bool changed = _dirty
                    || langChanged
                    || pitch.NoteName != _pitch.NoteName
                    || pitch.CentsOffset != _pitch.CentsOffset
                    || Math.Abs(pitch.FrequencyHz - _pitch.FrequencyHz) > 0.2
                    || MathF.Abs(vibration - _vibration) > 0.015f
                    || isResizing != _isResizing
                    || lastPlayedNote != _lastPlayedNote
                    || Math.Abs(lastPlayedFreqHz - _lastPlayedFreqHz) > 0.2
                    || MathF.Abs(lastPlayedHighlight - _lastPlayedHighlight) > 0.03f
                    || MathF.Abs(lastHitNormX - _lastHitNormX) > 0.02f
                    || MathF.Abs(nextHover - _hoverAlpha) > 0.008f;

        _pitch = pitch;
        _vibration = vibration;
        _isResizing = isResizing;
        _lastPlayedNote = lastPlayedNote;
        _lastPlayedFreqHz = lastPlayedFreqHz;
        _lastPlayedHighlight = lastPlayedHighlight;
        _lastHitNormX = lastHitNormX;
        _hoverAlpha = nextHover;

        if (!inside && _hoverBtn != -1)
        {
            _hoverBtn = -1;
            changed = true;
        }

        if (changed)
        {
            _dirty = false;
            Invalidate();
        }
    }

    public void SetTimbre(TimbreKind timbre)
    {
        if (Timbre == timbre) return;
        Timbre = timbre;
        ConfigChanged?.Invoke(this);
        _dirty = true;
        Invalidate();
    }

    private void RebuildFonts(float s)
    {
        _langVersion = Loc.Version;
        _fontNote?.Dispose();
        _fontFreq?.Dispose();
        _fontChip?.Dispose();

        _fontNote = AppleIcons.CreateDisplayFont(42f * s, light: true);
        _fontFreq = AppleIcons.CreateUiFont(11.0f * s);
        _fontChip = AppleIcons.CreateUiFont(10.5f * s, semibold: false);
    }

    private void LayoutControls()
    {
        float s = _dpiScale;
        int cw = ClientSize.Width;
        int ch = ClientSize.Height;

        float closeD = 22f * s;
        _btnClose = new RectangleF(cw - closeD - 10f * s, 10f * s, closeD, closeD);

        float pillH = 26f * s;
        float y = ch - pillH - 10f * s;
        float iconW = 28f * s;
        float timbreW = Math.Clamp(cw - iconW * 2f - 44f * s, 60f * s, 102f * s);
        float gap = 4f * s;
        float totalW = timbreW + iconW * 2f + gap * 2f;
        float sx = (cw - totalW) * 0.5f;

        _btnTimbre = new RectangleF(sx, y, timbreW, pillH);
        _btnLock = new RectangleF(sx + timbreW + gap, y, iconW, pillH);
        _btnMute = new RectangleF(sx + timbreW + gap + iconW + gap, y, iconW, pillH);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        // Suppress opaque background fill so Windows 11 DWM Acrylic blur renders cleanly without flicker
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        int cw = ClientSize.Width;
        int ch = ClientSize.Height;
        if (cw <= 2 || ch <= 2) return;

        _surface.EnsureSize(cw, ch);
        _surface.RenderToBuffer(g => RenderGlassSurface(g, cw, ch));

        IntPtr hdc = e.Graphics.GetHdc();
        try
        {
            _surface.BlitToDc(hdc, 0, 0);
        }
        finally
        {
            e.Graphics.ReleaseHdc(hdc);
        }
    }

    private void RenderGlassSurface(Graphics g, int cw, int ch)
    {
        float s = _dpiScale;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

        TimbreProfile prof = AcousticPitch.GetTimbreProfile(Timbre);
        Color accent = IsTileMuted ? Color.FromArgb(148, 152, 162) : prof.PrimaryColor;

        // 1. Smoked dark translucent tint over live Windows 11 Acrylic backdrop
        using (var tint = new LinearGradientBrush(
                   new Rectangle(0, 0, cw, ch),
                   Color.FromArgb(128, 26, 27, 32),
                   Color.FromArgb(158, 16, 17, 21),
                   90f))
        {
            g.FillRectangle(tint, 0, 0, cw, ch);
        }

        // 2. Soft radial caustic bloom from exact impact point when struck or resizing
        float glowStrength = Math.Clamp(_vibration * 0.85f + (_isResizing ? 0.30f : 0f), 0f, 1f);
        if (glowStrength > 0.02f)
        {
            float gx = Math.Clamp(_lastHitNormX, 0.08f, 0.92f) * cw;
            float rx = Math.Max(cw * 0.65f, 140f * s);
            float ry = Math.Max(ch * 0.78f, 110f * s);
            using var gp = new GraphicsPath();
            gp.AddEllipse(gx - rx, -ry * 0.35f, rx * 2f, ry * 2f);
            using var pgb = new PathGradientBrush(gp)
            {
                CenterPoint = new PointF(gx, 0f),
                CenterColor = Color.FromArgb((int)(glowStrength * (IsTileMuted ? 35 : 88)), accent),
                SurroundColors = [Color.FromArgb(0, accent)]
            };
            g.FillPath(pgb, gp);
        }

        // 3. Whisper-thin top-edge specular glass highlight (Apple Liquid Glass rim)
        using (var rim = new LinearGradientBrush(
                   new RectangleF(0, 0, cw, 2f),
                   Color.FromArgb(18, 255, 255, 255),
                   Color.FromArgb(18, 255, 255, 255),
                   0f))
        {
            var cb = new ColorBlend
            {
                Colors =
                [
                    Color.FromArgb(14, 255, 255, 255),
                    Color.FromArgb((int)(64 + glowStrength * 95), accent),
                    Color.FromArgb(14, 255, 255, 255)
                ],
                Positions = [0f, Math.Clamp(_lastHitNormX, 0.15f, 0.85f), 1f]
            };
            rim.InterpolationColors = cb;
            using var rimPen = new Pen(rim, 1.2f * s);
            g.DrawLine(rimPen, 8f * s, 0.8f, cw - 8f * s, 0.8f);
        }

        // 4. Serene centered SF-Pro-style note typography
        bool compact = ch < (int)(110 * s);
        float shiftUp = _hoverAlpha * (compact ? 0f : 10f * s);
        float centerY = ch * 0.50f - shiftUp;

        bool showPlayed = _lastPlayedHighlight > 0.15f && !string.IsNullOrEmpty(_lastPlayedNote) && !_isResizing;
        string displayNote = showPlayed ? _lastPlayedNote : _pitch.NoteName;
        double displayFreq = showPlayed && _lastPlayedFreqHz > 1.0 ? _lastPlayedFreqHz : _pitch.FrequencyHz;

        int noteAlpha = IsTileMuted ? 118 : 246;
        using (var noteBrush = new SolidBrush(Color.FromArgb(noteAlpha, 250, 250, 252)))
        {
            var noteRect = new RectangleF(10f * s, centerY - (compact ? 22f : 30f) * s, cw - 20f * s, 48f * s);
            g.DrawString(displayNote, _fontNote, noteBrush, noteRect, _sfCenter);
        }

        if (!compact)
        {
            string sub = _isResizing
                ? $"{_pitch.FrequencyHz:F1} Hz  ·  {(_pitch.CentsOffset >= 0 ? "+" : "")}{_pitch.CentsOffset}¢"
                : IsTileMuted
                    ? $"{prof.ShortLabel} · {Loc.T("已静音", "Muted")}"
                    : LockedMidi.HasValue
                        ? $"{prof.ShortLabel} · {Loc.T("已锁定", "Locked")}"
                        : $"{displayFreq:F0} Hz · {prof.ShortLabel}";

            using var subBrush = new SolidBrush(Color.FromArgb(IsTileMuted ? 95 : 148, 232, 234, 240));
            g.DrawString(sub, _fontFreq, subBrush, new RectangleF(12f * s, centerY + 19f * s, cw - 24f * s, 16f * s), _sfCenter);

            // Whisper-thin tuning indicator hairline while resizing
            if (_isResizing && cw >= (int)(160 * s))
            {
                float bw = Math.Min(cw - 64f * s, 120f * s);
                float bx = (cw - bw) * 0.5f;
                float by = centerY + 41f * s;
                using var tp = new Pen(Color.FromArgb(45, 255, 255, 255), 1.5f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawLine(tp, bx, by, bx + bw, by);
                float norm = Math.Clamp(_pitch.CentsOffset / 50f, -1f, 1f);
                float dx = cw * 0.5f + norm * (bw * 0.48f);
                bool inTune = MathF.Abs(norm) < 0.14f;
                using var db = new SolidBrush(inTune ? Color.FromArgb(240, 142, 238, 194) : Color.FromArgb(235, 255, 255, 255));
                g.FillEllipse(db, dx - 3f * s, by - 3f * s, 6f * s, 6f * s);
            }
        }

        // 5. Hover-only floating minimal controls (completely invisible at rest!)
        float ha = _hoverAlpha;
        if (ha > 0.02f || LockedMidi.HasValue || IsTileMuted)
        {
            if (ha > 0.02f)
            {
                // Top-right delicate circular close button
                int closeBgA = (int)(ha * (_hoverBtn == 3 ? 160 : 32));
                Color closeBgCol = _hoverBtn == 3 ? Color.FromArgb(closeBgA, 255, 69, 58) : Color.FromArgb(closeBgA, 255, 255, 255);
                using var cb = new SolidBrush(closeBgCol);
                g.FillEllipse(cb, _btnClose);
                AppleIcons.DrawClose(g, _btnClose, Color.FromArgb((int)(ha * (_hoverBtn == 3 ? 250 : 180)), 255, 255, 255), s * 0.9f);
            }

            if (ch >= (int)(92 * s) && ha > 0.02f)
            {
                // Unified translucent floating pill dock at bottom
                var dock = RectangleF.Union(RectangleF.Union(_btnTimbre, _btnLock), _btnMute);
                dock = RectangleF.Inflate(dock, 4f * s, 3f * s);
                using (var dockPath = SceneRenderer.CreateRoundedRect(dock, dock.Height * 0.5f))
                using (var dockBg = new SolidBrush(Color.FromArgb((int)(ha * 145), 14, 15, 18)))
                using (var dockBd = new Pen(Color.FromArgb((int)(ha * 38), 255, 255, 255), 1f))
                {
                    g.FillPath(dockBg, dockPath);
                    g.DrawPath(dockBd, dockPath);
                }

                DrawHoverPill(g, _btnTimbre, _hoverBtn == 0, false, ha);
                using (var tb = new SolidBrush(Color.FromArgb((int)(ha * 238), 248, 248, 252)))
                    g.DrawString(prof.ShortLabel, _fontChip, tb, _btnTimbre, _sfCenter);

                DrawHoverPill(g, _btnLock, _hoverBtn == 1, LockedMidi.HasValue, ha);
                var lockIcon = RectangleF.Inflate(_btnLock, -7f * s, -6f * s);
                AppleIcons.DrawLock(g, lockIcon, Color.FromArgb((int)(ha * 235), LockedMidi.HasValue ? Color.FromArgb(20, 20, 22) : Color.White), s * 0.9f, LockedMidi.HasValue);

                DrawHoverPill(g, _btnMute, _hoverBtn == 2, IsTileMuted, ha);
                var muteIcon = RectangleF.Inflate(_btnMute, -6.5f * s, -6f * s);
                AppleIcons.DrawSpeaker(g, muteIcon, Color.FromArgb((int)(ha * 235), IsTileMuted ? Color.FromArgb(20, 20, 22) : Color.White), s * 0.9f, IsTileMuted);
            }
        }
    }

    private static void DrawHoverPill(Graphics g, RectangleF r, bool hovered, bool active, float alpha)
    {
        if (!hovered && !active) return;
        using var gp = SceneRenderer.CreateRoundedRect(r, r.Height * 0.5f);
        int a = (int)(alpha * (active ? 225 : 40));
        using var b = new SolidBrush(Color.FromArgb(a, 255, 255, 255));
        g.FillPath(b, gp);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == NativeMethods.WM_NCHITTEST)
        {
            base.WndProc(ref m);
            int lParam = m.LParam.ToInt32();
            int sx = (short)(lParam & 0xFFFF);
            int sy = (short)((lParam >> 16) & 0xFFFF);
            Point pt = PointToClient(new Point(sx, sy));
            int grip = Math.Max(7, (int)(9 * _dpiScale));

            bool left = pt.X < grip;
            bool right = pt.X >= ClientSize.Width - grip;
            bool top = pt.Y < grip;
            bool bottom = pt.Y >= ClientSize.Height - grip;

            if (top && left) { m.Result = (IntPtr)NativeMethods.HTTOPLEFT; return; }
            if (top && right) { m.Result = (IntPtr)NativeMethods.HTTOPRIGHT; return; }
            if (bottom && left) { m.Result = (IntPtr)NativeMethods.HTBOTTOMLEFT; return; }
            if (bottom && right) { m.Result = (IntPtr)NativeMethods.HTBOTTOMRIGHT; return; }
            if (left) { m.Result = (IntPtr)NativeMethods.HTLEFT; return; }
            if (right) { m.Result = (IntPtr)NativeMethods.HTRIGHT; return; }
            if (top) { m.Result = (IntPtr)NativeMethods.HTTOP; return; }
            if (bottom) { m.Result = (IntPtr)NativeMethods.HTBOTTOM; return; }
            return;
        }
        base.WndProc(ref m);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;

        if (_hoverAlpha > 0.2f)
        {
            if (_btnClose.Contains(e.Location))
            {
                Close();
                return;
            }
            if (_btnTimbre.Contains(e.Location))
            {
                SetTimbre(AcousticPitch.NextTimbre(Timbre));
                PluckRequested?.Invoke(this, 0.5f);
                return;
            }
            if (_btnLock.Contains(e.Location))
            {
                LockedMidi = LockedMidi.HasValue ? null : _pitch.NearestMidi;
                ConfigChanged?.Invoke(this);
                PluckRequested?.Invoke(this, 0.5f);
                _dirty = true;
                Invalidate();
                return;
            }
            if (_btnMute.Contains(e.Location))
            {
                IsTileMuted = !IsTileMuted;
                ConfigChanged?.Invoke(this);
                _dirty = true;
                Invalidate();
                return;
            }
        }

        _mouseDownOnBody = true;
        _mouseDownPt = e.Location;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_mouseDownOnBody)
        {
            int dx = e.X - _mouseDownPt.X;
            int dy = e.Y - _mouseDownPt.Y;
            if (dx * dx + dy * dy >= 16)
            {
                _mouseDownOnBody = false;
                NativeMethods.ReleaseCapture();
                NativeMethods.SendMessage(Handle, NativeMethods.WM_NCLBUTTONDOWN, new IntPtr(NativeMethods.HTCAPTION), IntPtr.Zero);
                return;
            }
        }

        int hover = -1;
        if (_hoverAlpha > 0.2f)
        {
            if (_btnClose.Contains(e.Location)) hover = 3;
            else if (_btnTimbre.Contains(e.Location)) hover = 0;
            else if (_btnLock.Contains(e.Location)) hover = 1;
            else if (_btnMute.Contains(e.Location)) hover = 2;
        }

        if (hover != _hoverBtn)
        {
            _hoverBtn = hover;
            Cursor = hover >= 0 ? Cursors.Hand : Cursors.Default;
            _dirty = true;
            Invalidate();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_mouseDownOnBody && e.Button == MouseButtons.Left)
        {
            _mouseDownOnBody = false;
            float normX = Math.Clamp(e.X / (float)Math.Max(1, ClientSize.Width), 0.01f, 0.99f);
            PluckRequested?.Invoke(this, normX);
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _mouseDownOnBody = false;
        if (_hoverBtn != -1)
        {
            _hoverBtn = -1;
            _dirty = true;
            Invalidate();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _surface.Dispose();
            _fontNote?.Dispose();
            _fontFreq?.Dispose();
            _fontChip?.Dispose();
            _sfCenter.Dispose();
        }
        base.Dispose(disposing);
    }
}
