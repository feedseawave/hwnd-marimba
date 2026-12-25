using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace HwndMarimba;

/// <summary>
/// Luminous, ultra-minimal Apple-inspired overlay renderer.
/// Replaces heavy neon HUD chrome with hairline specular glass edges, proximity light-catch,
/// smooth plucked acoustic strings, glowing pearlescent orbs, micro-dust motes, and subtle prism dispersion.
/// </summary>
public sealed class SceneRenderer : IDisposable
{
    private float _dpiScale = 1f;
    private int _langVersion;

    private Font _fontCaption = null!;
    private Font _fontNoteFloat = null!;
    private Font _fontTiny = null!;
    private Font _fontSupernova = null!;
    private Font _fontPill = null!;
    private Font _fontGlide = null!;
    private Font _fontTileNote = null!;
    private Font _fontTileSub = null!;
    private Font _fontTileChip = null!;
    private Font _fontSimMono = null!;
    private Font _fontTurretIdx = null!;

    // Reusable GDI+ objects to minimize per-frame handle churn
    private readonly Pen _penFlat = new(Color.White, 1f);
    private readonly Pen _penRound = new(Color.White, 1f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
    private readonly Pen _penDash = new(Color.White, 1.3f) { DashStyle = DashStyle.Dash };
    private readonly SolidBrush _brush = new(Color.White);
    private readonly GraphicsPath _tempPath = new();
    private readonly StringFormat _sfLeft = new(StringFormatFlags.NoWrap) { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter };
    private readonly StringFormat _sfRight = new(StringFormatFlags.NoWrap) { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter };
    private readonly StringFormat _sfCenter = new(StringFormatFlags.NoWrap) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter };

    // Scratch buffers to avoid per-frame allocations (exact-length pool prevents GDI+ DrawCurve tail-tangent overshoot)
    private readonly List<RectangleF> _occupiedRects = new(32);
    private readonly PointF[]?[] _stringBufs = new PointF[73][];
    private readonly PointF[] _wavePts = new PointF[11];
    private readonly PointF[] _trailPts = new PointF[32];

    private PointF[] GetExactStringBuffer(int count)
    {
        PointF[]? buf = _stringBufs[count];
        if (buf == null)
        {
            buf = new PointF[count];
            _stringBufs[count] = buf;
        }
        return buf;
    }

    public SceneRenderer(float dpiScale = 1f)
    {
        SetDpiScale(dpiScale);
    }

    public void SetDpiScale(float dpiScale)
    {
        float clamped = Math.Clamp(dpiScale, 0.75f, 3.0f);
        if (_fontCaption != null && MathF.Abs(clamped - _dpiScale) < 0.01f)
            return;
        _dpiScale = clamped;
        RebuildFonts(_dpiScale);
    }

    private void RebuildFonts(float s)
    {
        _langVersion = Loc.Version;
        _fontCaption?.Dispose();
        _fontNoteFloat?.Dispose();
        _fontTiny?.Dispose();
        _fontSupernova?.Dispose();
        _fontPill?.Dispose();
        _fontGlide?.Dispose();
        _fontTileNote?.Dispose();
        _fontTileSub?.Dispose();
        _fontTileChip?.Dispose();
        _fontSimMono?.Dispose();
        _fontTurretIdx?.Dispose();

        _fontCaption = AppleIcons.CreateUiFont(10.6f * s, semibold: false);
        _fontNoteFloat = AppleIcons.CreateDisplayFont(13.5f * s, semibold: false);
        _fontTiny = AppleIcons.CreateLatinFont(9.4f * s, semibold: false);
        _fontSupernova = AppleIcons.CreateUiFont(15.0f * s, semibold: false);
        _fontPill = AppleIcons.CreateUiFont(12.2f * s, semibold: false);
        _fontGlide = AppleIcons.CreateLatinFont(11.0f * s, semibold: true);
        _fontTileNote = AppleIcons.CreateDisplayFont(42.0f * s, light: true);
        _fontTileSub = AppleIcons.CreateUiFont(11.0f * s, semibold: false);
        _fontTileChip = AppleIcons.CreateUiFont(10.5f * s, semibold: false);
        _fontSimMono = new Font("Consolas", Math.Max(7f, 10.0f * s), FontStyle.Regular, GraphicsUnit.Pixel);
        _fontTurretIdx = AppleIcons.CreateLatinFont(10.0f * s, semibold: true);
    }

    public void RenderOverlay(
        Graphics g,
        Rectangle workArea,
        IReadOnlyList<TrackedWindow> windows,
        AcousticWorld world,
        double referenceScreenWidth,
        float animTime,
        bool minimalHud = false,
        RectangleF? capsuleExclusionRect = null,
        bool drawTurretsOnOverlay = false)
    {
        if (_langVersion != Loc.Version)
            RebuildFonts(_dpiScale);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.CompositingQuality = CompositingQuality.HighSpeed;

        _occupiedRects.Clear();
        if (capsuleExclusionRect.HasValue && !capsuleExclusionRect.Value.IsEmpty)
            _occupiedRects.Add(RectangleF.Inflate(capsuleExclusionRect.Value, 8f * _dpiScale, 8f * _dpiScale));

        // 1. Whisper-thin ambient bass floor along bottom of desktop workArea
        if (world.BassFloorEnabled)
            DrawAcousticBassFloor(g, workArea, world, minimalHud);

        // 2. Empty floating window hint pill
        if (windows.Count == 0 && !minimalHud)
            DrawNoFloatingWindowsHint(g, workArea);

        // 3. Dual-window harmonic aurora resonance chambers
        for (int i = 0; i < world.SqueezeZones.Count; i++)
            DrawSqueezeZone(g, world.SqueezeZones[i], animTime);

        // 4. Each tracked window's hairline specular edge, proximity light-catch, and plucked acoustic string
        for (int i = windows.Count - 1; i >= 0; i--)
            DrawWindowAcoustics(g, windows[i], world, referenceScreenWidth);

        // 5. Delicate ballistic guide dots & emitter orbs (when rendered offline)
        for (int i = 0; i < world.Emitters.Count; i++)
            DrawEmitterOverlayGuides(g, workArea, world, world.Emitters[i], i, animTime, drawTurretsOnOverlay);

        // 6. Prismatic optical light strings & elongated photonic pulses
        if (world.Mode == PlayMode.OpticalLaser)
        {
            for (int i = 0; i < world.Emitters.Count; i++)
            {
                if (world.Emitters[i].LaserSegments.Count > 0)
                    DrawLaserSystem(g, world.Emitters[i]);
            }
        }

        // 7. Gentle floating dust motes released on impacts
        DrawDustMotes(g, world.Motes);

        // 8. Luminous pearls & arpeggio sparks with silky tapered comet ribbons
        for (int i = 0; i < world.Balls.Count; i++)
            DrawMarble(g, world.Balls[i]);

        // 9. Restrained whisper captions for external OS windows (never drawn on Acrylic glass tiles unless tiny)
        if (!minimalHud)
        {
            for (int i = 0; i < windows.Count; i++)
            {
                if (!windows[i].IsInstrumentTile || windows[i].Bounds.Height < 84f * _dpiScale)
                    DrawExternalWindowCaption(g, windows[i], workArea);
            }
        }

        // 10. Active resize glide pill (only while actively dragging window width)
        for (int i = 0; i < windows.Count; i++)
        {
            if (windows[i].IsResizing)
                DrawResizeGlideTag(g, windows[i], workArea);
        }

        // 11. Delicate expanding hairline ripples & ethereal floating note letters
        for (int i = world.Ripples.Count - 1; i >= 0; i--)
            DrawRipple(g, world.Ripples[i], workArea, minimalHud);

        // 12. Subtle frosted paused indicator at top-right when paused
        if (world.IsPaused)
            DrawPausedBadge(g, workArea);
    }

    private void DrawAcousticBassFloor(Graphics g, Rectangle workArea, AcousticWorld world, bool minimalHud)
    {
        float s = _dpiScale;
        float y = workArea.Bottom - 6f * s;
        float left = workArea.Left + 24f * s;
        float right = workArea.Right - 24f * s;
        if (right <= left + 40f * s) return;
        float segW = (right - left) / 6f;

        // Continuous whisper-thin hairline fading cleanly toward screen edges
        using (var lineGrad = new LinearGradientBrush(
                   new PointF(left, y),
                   new PointF(right, y),
                   Color.FromArgb(0, 255, 255, 255),
                   Color.FromArgb(0, 255, 255, 255)))
        {
            lineGrad.InterpolationColors = new ColorBlend
            {
                Colors =
                [
                    Color.FromArgb(0, 255, 255, 255),
                    Color.FromArgb(46, 255, 255, 255),
                    Color.FromArgb(46, 255, 255, 255),
                    Color.FromArgb(0, 255, 255, 255)
                ],
                Positions = [0f, 0.08f, 0.92f, 1f]
            };
            using var linePen = new Pen(lineGrad, 1.0f * s);
            g.DrawLine(linePen, left, y, right, y);
        }

        int[] bassMidis = AcousticPitch.GetBassFloorMidis(world.Scale, world.RootPitchClass);
        ReadOnlySpan<float> flashes = world.BassZoneFlash;
        var bassTint = Color.FromArgb(215, 228, 245);

        for (int i = 0; i < 6; i++)
        {
            float sx = left + i * segW;
            float flash = flashes[i];

            if (i > 0)
            {
                _penFlat.Color = Color.FromArgb(48, 255, 255, 255);
                _penFlat.Width = 1.0f * s;
                g.DrawLine(_penFlat, sx, y - 3.5f * s, sx, y + 0.5f * s);
            }

            if (flash > 0.02f)
            {
                float f = flash * flash;
                float cx = sx + segW * 0.5f;
                float rx = segW * 0.62f;
                float ry = (18f + 16f * f) * s;

                GraphicsState st = g.Save();
                g.SetClip(new RectangleF(sx - segW * 0.15f, y - ry - 2f, segW * 1.3f, ry + 3f));
                DrawSoftRadialBloom(g, cx, y, rx, ry, bassTint, (int)(f * 92f));
                g.Restore(st);

                using var segGrad = new LinearGradientBrush(
                    new PointF(sx, y),
                    new PointF(sx + segW, y),
                    Color.FromArgb(0, bassTint),
                    Color.FromArgb(0, bassTint));
                segGrad.InterpolationColors = new ColorBlend
                {
                    Colors =
                    [
                        Color.FromArgb(0, 255, 255, 255),
                        Color.FromArgb((int)(f * 230f), 255, 255, 255),
                        Color.FromArgb(0, 255, 255, 255)
                    ],
                    Positions = [0f, 0.5f, 1f]
                };
                using var segPen = new Pen(segGrad, 1.8f * s);
                g.DrawLine(segPen, sx, y, sx + segW, y);

                if (!minimalHud && flash > 0.14f)
                {
                    string note = AcousticPitch.MidiToNoteName(bassMidis[i]);
                    int alpha = (int)Math.Clamp(f * 210f, 0f, 210f);
                    var nr = new RectangleF(sx, y - 22f * s, segW, 14f * s);
                    DrawWhisperText(g, note, _fontTiny, nr, Color.FromArgb(alpha, 240, 246, 255), _sfCenter);
                }
            }
        }
    }

    private void DrawNoFloatingWindowsHint(Graphics g, Rectangle workArea)
    {
        float s = _dpiScale;
        string msg = Loc.T("点击顶部灵动岛召唤玻璃音砖，或还原任意窗口开始演奏", "Click the top island to summon glass tiles, or restore any window to play");
        SizeF sz = g.MeasureString(msg, _fontPill);
        float bw = Math.Min(sz.Width + 36f * s, workArea.Width - 40f * s);
        float bh = 36f * s;
        var box = new RectangleF(workArea.Left + (workArea.Width - bw) * 0.5f, workArea.Top + 120f * s, bw, bh);
        _occupiedRects.Add(box);

        DrawObsidianGlassPill(g, box, bh * 0.5f, fillAlpha: 192);
        _brush.Color = Color.FromArgb(236, 245, 246, 250);
        g.DrawString(msg, _fontPill, _brush, box, _sfCenter);
    }

    private void DrawPausedBadge(Graphics g, Rectangle workArea)
    {
        float s = _dpiScale;
        string txt = Loc.T("已暂停 · F8 恢复", "Paused · F8 Resume");
        SizeF sz = g.MeasureString(txt, _fontCaption);
        float pw = sz.Width + 24f * s;
        float ph = 26f * s;
        var rect = new RectangleF(workArea.Right - pw - 18f * s, workArea.Top + 18f * s, pw, ph);
        DrawObsidianGlassPill(g, rect, ph * 0.5f, fillAlpha: 196);
        _brush.Color = Color.FromArgb(228, 242, 244, 248);
        g.DrawString(txt, _fontCaption, _brush, rect, _sfCenter);
    }

    private void DrawWindowAcoustics(Graphics g, TrackedWindow win, AcousticWorld world, double referenceScreenWidth)
    {
        float s = _dpiScale;
        Rectangle r = win.Bounds;
        if (r.Width < 12 || r.Height < 12) return;

        float cornerR = Math.Min(8f * s, Math.Min(r.Width, r.Height) * 0.35f);
        Color mutedCol = Color.FromArgb(148, 152, 162);
        Color accent = win.IsMuted
            ? mutedCol
            : (win.IsResizing ? Color.FromArgb(245, 218, 152) : win.PrimaryColor);

        // 1. Whisper-thin specular rounded perimeter hairline (hugging Win11 rounded corners)
        float energy = Math.Clamp(win.StringVibration * 0.72f + win.ResizeActivity * 0.65f, 0f, 1f);
        int restAlpha = win.IsInstrumentTile ? 28 : 22;
        int borderAlpha = (int)Math.Clamp(restAlpha + energy * 72f, 16f, 130f);
        Color borderCol = energy > 0.08f && !win.IsMuted
            ? BlendColor(Color.White, accent, Math.Min(0.75f, energy * 0.9f))
            : Color.White;

        var rf = new RectangleF(r.Left + 0.5f, r.Top + 0.5f, r.Width - 1f, r.Height - 1f);
        using (GraphicsPath perim = CreateRoundedRect(rf, cornerR))
        {
            _penFlat.Color = Color.FromArgb(borderAlpha, borderCol);
            _penFlat.Width = 1.0f * s;
            g.DrawPath(_penFlat, perim);
        }

        // 2. Tactile proximity specular light-catch when glowing pearls glide near this window's edges
        if (!win.IsMuted && world.Balls.Count > 0)
            DrawProximityLightCatch(g, r, cornerR, world.Balls, accent);

        // 3. Top-edge smooth plucked standing-wave acoustic string
        float strLeft = r.Left + cornerR;
        float strRight = r.Right - cornerR;
        float strW = Math.Max(8f, strRight - strLeft);
        float amp = win.StringVibration * 10.5f * s;

        if (amp < 0.14f)
        {
            int idleA = win.IsMuted ? 38 : 88;
            Color idleCol = win.IsMuted ? mutedCol : BlendColor(Color.White, accent, 0.35f);
            _penRound.Color = Color.FromArgb(idleA, idleCol);
            _penRound.Width = 1.2f * s;
            g.DrawLine(_penRound, strLeft, r.Top, strRight, r.Top);
        }
        else
        {
            int segments = Math.Clamp((int)(strW / (14f * s)), 12, _stringBufs.Length - 2);
            PointF[] pts = GetExactStringBuffer(segments + 1);
            int harmonics = Math.Clamp((int)Math.Round((win.Pitch.ContinuousMidi - 46.0) / 10.0), 1, 3);
            for (int i = 0; i <= segments; i++)
            {
                float u = i / (float)segments;
                float x = strLeft + u * strW;
                float env = MathF.Sin(MathF.PI * u);
                float standing = MathF.Sin(MathF.PI * harmonics * u) * MathF.Cos(win.StringPhase);
                float local = MathF.Exp(-MathF.Pow((u - win.LastHitNormalizedX) * 4.8f, 2f)) * MathF.Sin(win.StringPhase * 1.6f);
                float dy = -amp * env * (0.66f * standing + 0.48f * local);
                pts[i] = new PointF(x, r.Top + dy);
            }

            float vib = Math.Clamp(win.StringVibration, 0f, 1f);
            if (!win.IsMuted)
            {
                _penRound.Color = Color.FromArgb((int)(22 + vib * 88), accent);
                _penRound.Width = (5.0f + vib * 2.4f) * s;
                g.DrawCurve(_penRound, pts, 0.45f);
            }

            _penRound.Color = Color.FromArgb((int)(105 + vib * 125), accent);
            _penRound.Width = (1.6f + vib * 0.7f) * s;
            g.DrawCurve(_penRound, pts, 0.45f);

            if (!win.IsMuted)
            {
                _penRound.Color = Color.FromArgb((int)(160 + vib * 90), 255, 255, 255);
                _penRound.Width = 1.05f * s;
                g.DrawCurve(_penRound, pts, 0.45f);
            }
        }

        // Tiny delicate bridge pinpoints inset at the string endpoints
        float pinR = 1.65f * s;
        _brush.Color = Color.FromArgb(win.IsMuted ? 68 : (int)(118 + energy * 105), 255, 255, 255);
        g.FillEllipse(_brush, strLeft - pinR, r.Top - pinR, pinR * 2f, pinR * 2f);
        g.FillEllipse(_brush, strRight - pinR, r.Top - pinR, pinR * 2f, pinR * 2f);

        // 4. Fretted hairline ticks + caustic strike flares, or vernier pitch ruler while resizing
        if (win.IsResizing)
            DrawTrombonePitchRuler(g, win, world, referenceScreenWidth);
        else if (world.FrettedWindows && !win.LockedMidi.HasValue)
            DrawFrettedWindowKeys(g, win, world);
    }

    private void DrawProximityLightCatch(Graphics g, Rectangle r, float cornerR, IReadOnlyList<MarbleBall> balls, Color accent)
    {
        float s = _dpiScale;
        float maxDist = 140f * s;
        float spread = 62f * s;

        for (int i = 0; i < balls.Count; i++)
        {
            MarbleBall b = balls[i];
            if (b.X < r.Left - maxDist || b.X > r.Right + maxDist || b.Y < r.Top - maxDist || b.Y > r.Bottom + maxDist)
                continue;

            float cx = Math.Clamp(b.X, r.Left + cornerR, r.Right - cornerR);
            float cy = Math.Clamp(b.Y, r.Top + cornerR, r.Bottom - cornerR);
            float dx = b.X - cx;
            float dy = b.Y - cy;
            float dist = MathF.Sqrt(dx * dx + dy * dy);
            if (dist >= maxDist) continue;

            float strength = 1f - dist / maxDist;
            strength *= strength;
            int alpha = (int)Math.Clamp(strength * (b.IsArpeggioSpark ? 75f : 115f), 0f, 140f);
            if (alpha < 6) continue;

            Color gleam = BlendColor(Color.White, b.GlowColor, 0.35f);
            gleam = BlendColor(gleam, accent, 0.2f);

            if (MathF.Abs(dy) >= MathF.Abs(dx) && b.Y <= r.Top + 16f * s)
            {
                float x0 = Math.Max(r.Left + cornerR, cx - spread);
                float x1 = Math.Min(r.Right - cornerR, cx + spread);
                if (x1 > x0 + 6f)
                    DrawEdgeGleam(g, new PointF(x0, r.Top), new PointF(x1, r.Top), gleam, alpha, 2.0f * s);
            }
            else if (b.X <= r.Left + 16f * s)
            {
                float y0 = Math.Max(r.Top + cornerR, cy - spread);
                float y1 = Math.Min(r.Bottom - cornerR, cy + spread);
                if (y1 > y0 + 6f)
                    DrawEdgeGleam(g, new PointF(r.Left, y0), new PointF(r.Left, y1), gleam, alpha, 1.8f * s);
            }
            else if (b.X >= r.Right - 16f * s)
            {
                float y0 = Math.Max(r.Top + cornerR, cy - spread);
                float y1 = Math.Min(r.Bottom - cornerR, cy + spread);
                if (y1 > y0 + 6f)
                    DrawEdgeGleam(g, new PointF(r.Right, y0), new PointF(r.Right, y1), gleam, alpha, 1.8f * s);
            }
        }
    }

    private static void DrawEdgeGleam(Graphics g, PointF a, PointF b, Color color, int peakAlpha, float width)
    {
        using var grad = new LinearGradientBrush(a, b, Color.FromArgb(0, color), Color.FromArgb(0, color));
        grad.InterpolationColors = new ColorBlend
        {
            Colors = [Color.FromArgb(0, color), Color.FromArgb(peakAlpha, color), Color.FromArgb(0, color)],
            Positions = [0f, 0.5f, 1f]
        };
        using var pen = new Pen(grad, width) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLine(pen, a, b);
    }

    private void DrawFrettedWindowKeys(Graphics g, TrackedWindow win, AcousticWorld world)
    {
        float s = _dpiScale;
        Rectangle r = win.Bounds;
        int keyCount = AcousticPitch.GetWindowKeyCount(r.Width, s);
        if (keyCount <= 1) return;

        int[] keys = AcousticPitch.GetWindowKeyMidis(win.Pitch.NearestMidi, keyCount, world.Scale, world.RootPitchClass);
        float segW = r.Width / (float)keyCount;
        Color accent = win.IsMuted ? Color.FromArgb(148, 152, 162) : win.PrimaryColor;
        float reveal = win.StringVibration > 0.14f ? Math.Clamp((win.StringVibration - 0.14f) * 1.45f, 0f, 1f) : 0f;

        for (int i = 0; i < keyCount; i++)
        {
            float kx = r.Left + i * segW;
            float flash = i < win.KeyZoneFlash.Length ? win.KeyZoneFlash[i] : 0f;

            // Whisper-thin vertical hairline tick separating scale keys (no dark bar!)
            if (i > 0 && segW >= 18f * s)
            {
                _penFlat.Color = Color.FromArgb((int)(56 + reveal * 58), 255, 255, 255);
                _penFlat.Width = 1.0f * s;
                g.DrawLine(_penFlat, kx, r.Top - 4.0f * s, kx, r.Top + 1.0f * s);
            }

            // Soft glowing upward caustic bloom across the exact struck key segment
            if (flash > 0.02f && !win.IsMuted)
            {
                float f = flash * flash;
                float cx = kx + segW * 0.5f;
                float rx = Math.Max(segW * 0.62f, 22f * s);
                float ry = (14f + 16f * f) * s;

                GraphicsState st = g.Save();
                g.SetClip(new RectangleF(r.Left - 8f, r.Top - ry - 2f, r.Width + 16f, ry + 3f));
                DrawSoftRadialBloom(g, cx, r.Top, rx, ry, accent, (int)(f * 108f));
                g.Restore(st);

                DrawEdgeGleam(g, new PointF(kx + 2f, r.Top), new PointF(kx + segW - 2f, r.Top),
                    BlendColor(Color.White, accent, 0.25f), (int)(f * 235f), 2.1f * s);
            }

            // Delicately whisper adjacent key note names only while the window resonates
            // (skip the actively struck key when its floating ripple already displays it)
            if (reveal > 0.08f && flash < 0.42f && segW >= 32f * s && !win.IsMuted)
            {
                int a = (int)(reveal * 125f);
                if (a >= 14)
                {
                    string note = AcousticPitch.MidiToNoteName(keys[i]);
                    var nr = new RectangleF(kx, r.Top - 16f * s, segW, 12f * s);
                    if (!IntersectsAnyOccupied(nr))
                        DrawWhisperText(g, note, _fontTiny, nr, Color.FromArgb(a, 240, 242, 248), _sfCenter);
                }
            }
        }
    }

    private void DrawTrombonePitchRuler(Graphics g, TrackedWindow win, AcousticWorld world, double referenceScreenWidth)
    {
        float s = _dpiScale;
        Rectangle r = win.Bounds;
        float rulerY = r.Top - 5f * s;
        float extSpan = Math.Min(r.Width * 0.36f, 112f * s);
        float maxRulerRight = r.Right + extSpan;
        Color champagne = Color.FromArgb(245, 218, 152);

        float baseStart = r.Left + 8f * s;
        if (maxRulerRight > baseStart + 10f)
        {
            float splitPos = Math.Clamp((r.Right - baseStart) / (maxRulerRight - baseStart), 0.1f, 0.95f);
            using var baseGrad = new LinearGradientBrush(
                new PointF(baseStart, rulerY), new PointF(maxRulerRight, rulerY),
                Color.FromArgb(62, 255, 255, 255), Color.FromArgb(0, 255, 255, 255));
            baseGrad.InterpolationColors = new ColorBlend
            {
                Colors = [Color.FromArgb(16, 255, 255, 255), Color.FromArgb(72, 255, 255, 255), Color.FromArgb(0, 255, 255, 255)],
                Positions = [0f, splitPos, 1f]
            };
            using var basePen = new Pen(baseGrad, 1.0f * s);
            g.DrawLine(basePen, baseStart, rulerY, maxRulerRight, rulerY);
        }

        float lastLabelRight = float.MinValue;
        float minLabelGap = 8f * s;

        for (int midi = 84; midi >= 48; midi--)
        {
            int tickWidth = AcousticPitch.WidthForMidi(midi, referenceScreenWidth);
            float x = r.Left + tickWidth;
            if (x < r.Left + 24f * s || x > maxRulerRight - 6f * s)
                continue;

            float fade = x <= r.Right ? 1f : Math.Clamp(1f - (x - r.Right) / Math.Max(1f, extSpan), 0f, 1f);
            if (fade < 0.08f) continue;

            bool inScale = AcousticPitch.IsInScale(midi, world.Scale, world.RootPitchClass);
            bool isNearest = midi == win.Pitch.NearestMidi;

            float h = isNearest ? 11f * s : inScale ? 7.5f * s : 3.5f * s;
            _penFlat.Color = isNearest
                ? Color.FromArgb((int)(245 * fade), champagne)
                : inScale ? Color.FromArgb((int)(165 * fade), 245, 246, 250) : Color.FromArgb((int)(52 * fade), 255, 255, 255);
            _penFlat.Width = isNearest ? 1.8f * s : 1.0f * s;
            g.DrawLine(_penFlat, x, rulerY - h, x, rulerY);

            if (inScale)
            {
                string note = AcousticPitch.MidiToNoteName(midi);
                float estW = note.Length * 6.5f * s;
                float left = x - estW * 0.5f;
                if (left >= lastLabelRight + minLabelGap)
                {
                    var lr = new RectangleF(left - 2f * s, rulerY - h - 13f * s, estW + 4f * s, 12f * s);
                    DrawWhisperText(g, note, _fontTiny, lr,
                        isNearest ? Color.FromArgb((int)(248 * fade), champagne) : Color.FromArgb((int)(175 * fade), 232, 236, 244), _sfCenter);
                    lastLabelRight = left + estW;
                }
            }
        }

        // Minimal vertical caliper needle on r.Right
        _penRound.Color = Color.FromArgb(245, champagne);
        _penRound.Width = 2.0f * s;
        g.DrawLine(_penRound, r.Right, r.Top - 16f * s, r.Right, r.Top + 1f * s);
        _brush.Color = Color.FromArgb(248, 255, 255, 255);
        g.FillEllipse(_brush, r.Right - 2.6f * s, r.Top - 18.5f * s, 5.2f * s, 5.2f * s);
    }

    private void DrawResizeGlideTag(Graphics g, TrackedWindow win, Rectangle workArea)
    {
        float s = _dpiScale;
        Rectangle r = win.Bounds;
        string glideTag = $"W {r.Width}  ·  {win.Pitch.NoteName}  ·  {win.Pitch.FrequencyHz:F0} Hz";
        SizeF sz = g.MeasureString(glideTag, _fontGlide);
        float tw = sz.Width + 20f * s;
        float th = 24f * s;
        float tx = r.Right + 10f * s;
        if (tx + tw > workArea.Right - 8f * s)
            tx = r.Right - tw - 10f * s;
        float ty = Math.Clamp(r.Top + 10f * s, workArea.Top + 8f * s, workArea.Bottom - th - 8f * s);

        var tagRect = new RectangleF(tx, ty, tw, th);
        _occupiedRects.Add(tagRect);

        DrawObsidianGlassPill(g, tagRect, th * 0.5f, fillAlpha: 218);
        _brush.Color = Color.FromArgb(246, 248, 246, 242);
        g.DrawString(glideTag, _fontGlide, _brush, tagRect, _sfCenter);
    }

    private void DrawExternalWindowCaption(Graphics g, TrackedWindow win, Rectangle workArea)
    {
        float s = _dpiScale;
        Rectangle r = win.Bounds;
        string text = win.IsMuted
            ? $"{win.DisplayName} · {Loc.T("已静音", "Muted")}"
            : win.LockedMidi.HasValue
                ? $"{win.DisplayName} · {win.Pitch.NoteName}"
                : $"{win.DisplayName} · {win.MaterialShortLabel}";

        SizeF textSz = g.MeasureString(text, _fontCaption);
        float dotD = 4.6f * s;
        float pw = Math.Min(textSz.Width + dotD + 20f * s, Math.Max(110f * s, workArea.Width * 0.34f));
        float ph = 20f * s;
        float baseX = Math.Clamp(r.Left + 2f * s, workArea.Left + 8f * s, Math.Max(workArea.Left + 8f * s, workArea.Right - pw - 8f * s));
        float prefY = r.Top - (win.IsResizing ? 46f * s : 36f * s);

        RectangleF placed = PlaceNonOverlappingRect(
            baseX, prefY, pw, ph, workArea,
            [
                new PointF(baseX, prefY),
                new PointF(Math.Clamp(r.Right - pw - 2f * s, workArea.Left + 8f * s, workArea.Right - pw - 8f * s), prefY),
                new PointF(baseX, prefY - ph - 4f * s)
            ]);

        if (IntersectsAnyOccupied(placed))
            return;
        _occupiedRects.Add(placed);

        float wake = Math.Clamp(win.StringVibration * 0.9f + win.ResizeActivity * 0.9f, 0f, 1f);
        int bgA = (int)(112 + wake * 74);
        int textA = (int)(168 + wake * 78);

        using (GraphicsPath gp = CreateRoundedRect(placed, ph * 0.5f))
        {
            _brush.Color = Color.FromArgb(bgA, 16, 17, 21);
            g.FillPath(_brush, gp);
            _penFlat.Color = Color.FromArgb((int)(24 + wake * 28), 255, 255, 255);
            _penFlat.Width = 0.9f * s;
            g.DrawPath(_penFlat, gp);
        }

        Color dotCol = win.IsMuted ? Color.FromArgb(140, 144, 154) : win.PrimaryColor;
        _brush.Color = Color.FromArgb((int)(185 + wake * 65), dotCol);
        g.FillEllipse(_brush, placed.Left + 8f * s, placed.Top + (ph - dotD) * 0.5f, dotD, dotD);

        _brush.Color = Color.FromArgb(textA, 240, 242, 248);
        g.DrawString(text, _fontCaption, _brush,
            new RectangleF(placed.Left + 8f * s + dotD + 6f * s, placed.Top, pw - dotD - 18f * s, ph), _sfLeft);
    }

    private void DrawSqueezeZone(Graphics g, SqueezeZone zone, float animTime)
    {
        float s = _dpiScale;
        float charge = Math.Clamp(zone.MaxChargeInside, 0f, 1f);
        float top = zone.OverlapTop;
        float bottom = zone.OverlapBottom;
        float h = bottom - top;
        if (h < 28f * s) return;

        float gw = Math.Max(6f * s, zone.GapWidth);
        float midX = (zone.GapLeft + zone.GapRight) * 0.5f;
        float midY = (top + bottom) * 0.5f;

        Color auroraA = BlendColor(Color.FromArgb(164, 198, 255), Color.FromArgb(224, 198, 255), charge);
        Color auroraB = Color.FromArgb(245, 208, 172);

        // 1. Soft translucent vertical aurora mist (no hard rectangle edges!)
        GraphicsState st = g.Save();
        g.SetClip(new RectangleF(zone.GapLeft, top, gw, h));
        DrawSoftRadialBloom(g, midX, midY - h * 0.08f, gw * 0.95f, h * 0.56f, auroraA, (int)(38 + charge * 84));
        if (charge > 0.10f)
            DrawSoftRadialBloom(g, midX, midY + h * 0.12f, gw * 0.85f, h * 0.44f, auroraB, (int)(charge * 54));
        g.Restore(st);

        // 2. Smooth curved harmonic standing-wave ribbons bridging left & right glass edges
        int waveCount = charge > 0.35f ? 3 : 2;
        int n = _wavePts.Length - 1;
        for (int w = 0; w < waveCount; w++)
        {
            float frac = (w + 1f) / (waveCount + 1f);
            float baseY = top + h * frac;
            float amp = (3.5f + charge * 11.5f) * s;
            float phase = animTime * (2.6f + charge * 9.5f) + w * 2.1f;

            for (int i = 0; i <= n; i++)
            {
                float u = i / (float)n;
                float env = MathF.Sin(MathF.PI * u);
                float dy = MathF.Sin(MathF.PI * 2f * u + phase) * env * amp;
                _wavePts[i] = new PointF(zone.GapLeft + gw * u, baseY + dy);
            }

            _penRound.Color = Color.FromArgb((int)(48 + charge * 96), auroraA);
            _penRound.Width = (1.1f + charge * 1.1f) * s;
            g.DrawCurve(_penRound, _wavePts, 0, n, 0.5f);
        }

        // 3. Minimal centered vertical progress hairline (quiet at rest, luminous while charging)
        float barH = Math.Min(h - 56f * s, 128f * s);
        if (barH >= 28f * s)
        {
            float by = midY - barH * 0.5f;
            _penRound.Color = Color.FromArgb(charge > 0.02f ? 42 : 22, 255, 255, 255);
            _penRound.Width = 2.0f * s;
            g.DrawLine(_penRound, midX, by, midX, by + barH);

            if (charge > 0.02f)
            {
                float fillH = Math.Max(4f * s, barH * charge);
                _penRound.Color = Color.FromArgb(228, BlendColor(auroraA, Color.White, 0.45f));
                _penRound.Width = 2.4f * s;
                g.DrawLine(_penRound, midX, by + barH, midX, by + barH - fillH);
            }
        }
    }

    private void DrawEmitterOverlayGuides(Graphics g, Rectangle workArea, AcousticWorld world, EmitterNode em, int index, float animTime, bool drawTurretBody)
    {
        float s = _dpiScale;
        PointF pos = em.GetPosition(workArea, s);

        if (em.IsInsideWindow)
        {
            float wr = 20f * s;
            _penDash.Color = Color.FromArgb(195, 255, 118, 108);
            _penDash.Width = 1.4f * s;
            g.DrawEllipse(_penDash, pos.X - wr, pos.Y - wr, wr * 2f, wr * 2f);
            string warn = Loc.T("移出窗口", "Move out");
            SizeF sz = g.MeasureString(warn, _fontCaption);
            var pill = new RectangleF(pos.X - sz.Width * 0.5f - 8f * s, pos.Y + 25f * s, sz.Width + 16f * s, 20f * s);
            DrawObsidianGlassPill(g, pill, 10f * s, fillAlpha: 204);
            _brush.Color = Color.FromArgb(245, 255, 186, 178);
            g.DrawString(warn, _fontCaption, _brush, pill, _sfCenter);
        }
        else if (world.Mode == PlayMode.GravityMarbles)
        {
            // Whisper-fine flowing dotted ballistic trajectory guide
            float rad = em.AngleDeg * (MathF.PI / 180f);
            float vx = MathF.Cos(rad) * em.LaunchSpeed * s;
            float vy = MathF.Sin(rad) * em.LaunchSpeed * s;
            float grav = world.Gravity * s;
            for (int step = 1; step <= 7; step++)
            {
                float t = step * 0.058f + (animTime * 0.24f) % 0.058f;
                float px = pos.X + vx * t;
                float py = pos.Y + vy * t + 0.5f * grav * t * t;
                int a = (int)Math.Clamp((1f - step / 8.0f) * 88f, 12f, 88f);
                float dr = (1.85f - step * 0.14f) * s;
                _brush.Color = Color.FromArgb(a, 248, 246, 242);
                g.FillEllipse(_brush, px - dr, py - dr, dr * 2f, dr * 2f);
            }
        }

        if (drawTurretBody)
        {
            // Mirrors EmitterTurretForm's serene glass-ring orb for offline preview renders
            Color tint = world.IsPaused
                ? Color.FromArgb(165, 168, 178)
                : world.Mode == PlayMode.GravityMarbles
                    ? Color.FromArgb(248, 246, 242)
                    : Color.FromArgb(208, 228, 255);

            DrawSoftRadialBloom(g, pos.X, pos.Y, 18f * s, 18f * s, tint, 36);

            float midR = 10.8f * s;
            _brush.Color = Color.FromArgb(158, 20, 21, 26);
            g.FillEllipse(_brush, pos.X - midR, pos.Y - midR, midR * 2f, midR * 2f);
            _penFlat.Color = Color.FromArgb(156, tint);
            _penFlat.Width = 1.15f * s;
            g.DrawEllipse(_penFlat, pos.X - midR, pos.Y - midR, midR * 2f, midR * 2f);

            float aimDeg = world.Mode == PlayMode.OpticalLaser ? em.GetEffectiveLaserAngle(world.LaserSweepEnabled) : em.AngleDeg;
            float arcR = midR + 3.8f * s;
            _penRound.Color = Color.FromArgb(145, tint);
            _penRound.Width = 1.5f * s;
            g.DrawArc(_penRound, pos.X - arcR, pos.Y - arcR, arcR * 2f, arcR * 2f, aimDeg - 18f, 36f);

            if (world.Emitters.Count > 1)
            {
                _brush.Color = Color.FromArgb(242, 255, 255, 255);
                g.DrawString((index + 1).ToString(), _fontTurretIdx, _brush,
                    new RectangleF(pos.X - midR, pos.Y - midR, midR * 2f, midR * 2f), _sfCenter);
            }
            else
            {
                float dr = 2.6f * s;
                _brush.Color = Color.FromArgb(245, 255, 255, 255);
                g.FillEllipse(_brush, pos.X - dr, pos.Y - dr, dr * 2f, dr * 2f);
            }
        }
    }

    private void DrawLaserSystem(Graphics g, EmitterNode em)
    {
        float s = _dpiScale;
        var segs = em.LaserSegments;
        for (int i = 0; i < segs.Count; i++)
        {
            LaserSegment seg = segs[i];
            float dx = seg.End.X - seg.Start.X;
            float dy = seg.End.Y - seg.Start.Y;
            float len = MathF.Sqrt(dx * dx + dy * dy);
            if (len < 1f) continue;

            float nx = -dy / len;
            float ny = dx / len;

            // Broad translucent ambient veil
            _penRound.Color = Color.FromArgb(28, seg.BeamColor);
            _penRound.Width = 8.0f * s;
            g.DrawLine(_penRound, seg.Start, seg.End);

            // Subtle optical prism chromatic dispersion hairlines (±1.25px warm/cool)
            float disp = 1.25f * s;
            _penRound.Color = Color.FromArgb(30, 255, 214, 178);
            _penRound.Width = 1.15f * s;
            g.DrawLine(_penRound, seg.Start.X + nx * disp, seg.Start.Y + ny * disp, seg.End.X + nx * disp, seg.End.Y + ny * disp);

            _penRound.Color = Color.FromArgb(30, 178, 218, 255);
            _penRound.Width = 1.15f * s;
            g.DrawLine(_penRound, seg.Start.X - nx * disp, seg.Start.Y - ny * disp, seg.End.X - nx * disp, seg.End.Y - ny * disp);

            // Soft tinted inner light thread
            _penRound.Color = Color.FromArgb(132, seg.BeamColor);
            _penRound.Width = 2.2f * s;
            g.DrawLine(_penRound, seg.Start, seg.End);

            // Razor-thin luminous pure-white core
            _penRound.Color = Color.FromArgb(238, 255, 255, 255);
            _penRound.Width = 1.0f * s;
            g.DrawLine(_penRound, seg.Start, seg.End);

            // Delicate 4-point lens-flare starburst glint at reflection vertices
            if (seg.HitWindow != null || i < segs.Count - 1)
                DrawStarburstGlint(g, seg.End.X, seg.End.Y, (seg.HitWindow != null ? 9.5f : 6.0f) * s, seg.BeamColor);
        }

        if (em.LaserPulses.Count == 0) return;

        Span<float> cum = stackalloc float[segs.Count + 1];
        cum[0] = 0f;
        float total = 0f;
        for (int i = 0; i < segs.Count; i++)
        {
            float dx = segs[i].End.X - segs[i].Start.X;
            float dy = segs[i].End.Y - segs[i].Start.Y;
            total += MathF.Sqrt(dx * dx + dy * dy);
            cum[i + 1] = total;
        }

        for (int p = 0; p < em.LaserPulses.Count; p++)
        {
            float d = em.LaserPulses[p].DistanceAlongPath;
            for (int i = 0; i < segs.Count; i++)
            {
                if (d >= cum[i] && d <= cum[i + 1])
                {
                    float segLen = Math.Max(1f, cum[i + 1] - cum[i]);
                    float ux = (segs[i].End.X - segs[i].Start.X) / segLen;
                    float uy = (segs[i].End.Y - segs[i].Start.Y) / segLen;
                    float px = segs[i].Start.X + ux * (d - cum[i]);
                    float py = segs[i].Start.Y + uy * (d - cum[i]);

                    // Elongated teardrop photon streak aligned to the beam
                    float tailLen = Math.Min(22f * s, d - cum[i]);
                    if (tailLen > 2f)
                    {
                        var tailPt = new PointF(px - ux * tailLen, py - uy * tailLen);
                        using var tg = new LinearGradientBrush(tailPt, new PointF(px, py),
                            Color.FromArgb(0, segs[i].BeamColor), Color.FromArgb(235, 255, 255, 255));
                        using var tp = new Pen(tg, 3.2f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                        g.DrawLine(tp, tailPt, new PointF(px, py));
                    }

                    DrawSoftRadialBloom(g, px, py, 11f * s, 11f * s, segs[i].BeamColor, 118);
                    _brush.Color = Color.FromArgb(252, 255, 255, 255);
                    g.FillEllipse(_brush, px - 2.6f * s, py - 2.6f * s, 5.2f * s, 5.2f * s);
                    break;
                }
            }
        }
    }

    private void DrawStarburstGlint(Graphics g, float x, float y, float armLen, Color tint)
    {
        float s = _dpiScale;
        DrawSoftRadialBloom(g, x, y, armLen * 0.95f, armLen * 0.95f, tint, 96);
        DrawEdgeGleam(g, new PointF(x - armLen, y), new PointF(x + armLen, y), Color.White, 215, 1.15f * s);
        DrawEdgeGleam(g, new PointF(x, y - armLen * 0.85f), new PointF(x, y + armLen * 0.85f), Color.White, 200, 1.1f * s);
        _brush.Color = Color.FromArgb(248, 255, 255, 255);
        g.FillEllipse(_brush, x - 1.8f * s, y - 1.8f * s, 3.6f * s, 3.6f * s);
    }

    private void DrawDustMotes(Graphics g, IReadOnlyList<DustMote> motes)
    {
        for (int i = 0; i < motes.Count; i++)
        {
            DustMote m = motes[i];
            float fade = m.Life * m.Life;
            int coreA = (int)Math.Clamp(fade * 215f, 0f, 215f);
            if (coreA < 6) continue;

            float auraR = m.Radius * 2.5f;
            _brush.Color = Color.FromArgb(coreA / 4, m.Color);
            g.FillEllipse(_brush, m.X - auraR, m.Y - auraR, auraR * 2f, auraR * 2f);

            _brush.Color = Color.FromArgb(coreA, BlendColor(Color.White, m.Color, 0.35f));
            g.FillEllipse(_brush, m.X - m.Radius, m.Y - m.Radius, m.Radius * 2f, m.Radius * 2f);
        }
    }

    private void DrawMarble(Graphics g, MarbleBall ball)
    {
        float s = _dpiScale;
        Color glow = ball.PlasmaCharge > 0.12f
            ? BlendColor(ball.GlowColor, Color.FromArgb(228, 210, 255), Math.Min(1f, ball.PlasmaCharge))
            : ball.GlowColor;

        // 1. Silky continuous tapered comet ribbon trail (cubic falloff, white head -> tinted tail)
        int count = Math.Min(ball.Trail.Count, _trailPts.Length);
        if (count > 1)
        {
            ball.Trail.CopyTo(_trailPts, 0);
            for (int i = 1; i < count; i++)
            {
                float t = i / (float)count;
                int alpha = (int)(t * t * t * (ball.IsArpeggioSpark ? 145f : 132f));
                if (alpha < 3) continue;
                Color segCol = BlendColor(glow, Color.FromArgb(255, 253, 250), t * 0.72f);
                _penRound.Color = Color.FromArgb(alpha, segCol);
                _penRound.Width = Math.Max(0.9f * s, ball.Radius * 0.92f * t);
                g.DrawLine(_penRound, _trailPts[i - 1], _trailPts[i]);
            }
        }

        // 2. Band-free multi-stop radial ambient halo
        float r = ball.Radius * (1f + ball.PlasmaCharge * 0.28f);
        float haloR = r * 3.1f;
        DrawSoftRadialBloom(g, ball.X, ball.Y, haloR, haloR, glow, ball.IsArpeggioSpark ? 102 : 124);

        // 3. Crisp pearlescent sphere with off-center upper-left specular highlight
        float pr = r * 0.86f;
        _tempPath.Reset();
        _tempPath.AddEllipse(ball.X - pr, ball.Y - pr, pr * 2f, pr * 2f);
        Color limb = BlendColor(Color.White, glow, 0.44f);
        using (var pgb = new PathGradientBrush(_tempPath)
        {
            CenterPoint = new PointF(ball.X - pr * 0.32f, ball.Y - pr * 0.32f),
            InterpolationColors = new ColorBlend
            {
                Colors =
                [
                    Color.FromArgb(245, limb),
                    Color.FromArgb(252, BlendColor(Color.White, glow, 0.16f)),
                    Color.FromArgb(255, 255, 254, 252)
                ],
                Positions = [0f, 0.58f, 1f]
            }
        })
        {
            g.FillPath(pgb, _tempPath);
        }

        // Delicate top-left specular rim glint
        _penRound.Color = Color.FromArgb(190, 255, 255, 255);
        _penRound.Width = 0.95f * s;
        g.DrawEllipse(_penRound, ball.X - pr, ball.Y - pr, pr * 2f, pr * 2f);
    }

    private void DrawRipple(Graphics g, ImpactRipple ripple, Rectangle workArea, bool minimalHud)
    {
        float s = _dpiScale;
        float fade = ripple.Life * ripple.Life;
        int ringAlpha = (int)Math.Clamp(fade * (ripple.IsSupernova ? 210f : 168f), 0f, 220f);

        _penFlat.Color = Color.FromArgb(ringAlpha, ripple.Color);
        _penFlat.Width = (ripple.IsSupernova ? 1.6f : 1.05f) * s;
        g.DrawEllipse(_penFlat, ripple.X - ripple.Radius, ripple.Y - ripple.Radius, ripple.Radius * 2f, ripple.Radius * 2f);

        if (ripple.IsSupernova)
        {
            float r2 = ripple.Radius * 0.64f;
            _penFlat.Color = Color.FromArgb((int)(ringAlpha * 0.85f), 255, 244, 222);
            _penFlat.Width = 1.15f * s;
            g.DrawEllipse(_penFlat, ripple.X - r2, ripple.Y - r2, r2 * 2f, r2 * 2f);
        }

        if (!string.IsNullOrEmpty(ripple.Label) && (!minimalHud || ripple.IsSupernova))
        {
            float floatUp = (1f - ripple.Life) * (ripple.IsSupernova ? 52f : 28f) * s;
            Font font = ripple.IsSupernova ? _fontSupernova : _fontNoteFloat;
            SizeF sz = g.MeasureString(ripple.Label, font);
            float pw = sz.Width + 6f * s;
            float ph = sz.Height + 2f * s;
            float px = Math.Clamp(ripple.X - pw * 0.5f, workArea.Left + 8f * s, Math.Max(workArea.Left + 8f * s, workArea.Right - pw - 8f * s));
            float py = Math.Clamp(ripple.Y - ph - (ripple.IsSupernova ? 36f : 12f) * s - floatUp, workArea.Top + 8f * s, Math.Max(workArea.Top + 8f * s, workArea.Bottom - ph - 8f * s));
            var box = new RectangleF(px, py, pw, ph);

            if (!ripple.IsSupernova && IntersectsAnyOccupied(box))
                return;
            if (ripple.IsSupernova && IntersectsAnyOccupied(box))
            {
                box = PlaceNonOverlappingRect(px, py - 28f * s, pw, ph, workArea,
                [
                    new PointF(px, py - 28f * s),
                    new PointF(px, py - 56f * s),
                    new PointF(px, py + 32f * s)
                ]);
            }
            _occupiedRects.Add(box);

            int textAlpha = (int)Math.Clamp(MathF.Pow(ripple.Life, 1.35f) * 238f, 0f, 238f);
            Color fg = ripple.IsSupernova ? Color.FromArgb(textAlpha, 250, 246, 255) : Color.FromArgb(textAlpha, 252, 252, 254);
            DrawWhisperText(g, ripple.Label, font, box, fg, _sfCenter);
        }
    }

    private void DrawSoftRadialBloom(Graphics g, float cx, float cy, float rx, float ry, Color color, int centerAlpha)
    {
        if (centerAlpha <= 1 || rx <= 1f || ry <= 1f) return;
        _tempPath.Reset();
        _tempPath.AddEllipse(cx - rx, cy - ry, rx * 2f, ry * 2f);
        using var pgb = new PathGradientBrush(_tempPath)
        {
            CenterPoint = new PointF(cx, cy),
            InterpolationColors = new ColorBlend
            {
                Colors =
                [
                    Color.FromArgb(0, color),
                    Color.FromArgb((int)(centerAlpha * 0.16f), color),
                    Color.FromArgb((int)(centerAlpha * 0.54f), color),
                    Color.FromArgb(Math.Clamp(centerAlpha, 0, 255), color)
                ],
                Positions = [0f, 0.38f, 0.74f, 1f]
            }
        };
        g.FillPath(pgb, _tempPath);
    }

    private void DrawObsidianGlassPill(Graphics g, RectangleF rect, float radius, int fillAlpha)
    {
        float s = _dpiScale;
        // Soft ambient drop shadow
        for (int i = 3; i >= 1; i--)
        {
            float pad = i * 2.2f * s;
            var sr = new RectangleF(rect.X - pad * 0.4f, rect.Y + i * 2.0f * s, rect.Width + pad * 0.8f, rect.Height + pad * 0.6f);
            using GraphicsPath sp = CreateRoundedRect(sr, radius + pad * 0.3f);
            _brush.Color = Color.FromArgb(14 * (4 - i), 0, 0, 0);
            g.FillPath(_brush, sp);
        }

        using GraphicsPath gp = CreateRoundedRect(rect, radius);
        using (var bg = new LinearGradientBrush(rect,
                   Color.FromArgb(fillAlpha, 26, 27, 32),
                   Color.FromArgb(Math.Min(250, fillAlpha + 22), 14, 15, 19),
                   90f))
        {
            g.FillPath(bg, gp);
        }

        using (var rim = new LinearGradientBrush(rect,
                   Color.FromArgb(72, 255, 255, 255),
                   Color.FromArgb(16, 255, 255, 255),
                   90f))
        using (var rimPen = new Pen(rim, 1.0f * s))
        {
            g.DrawPath(rimPen, gp);
        }
    }

    private void DrawWhisperText(Graphics g, string text, Font font, RectangleF rect, Color color, StringFormat sf)
    {
        float s = _dpiScale;
        int shadowA = (int)(color.A * 0.58f);
        if (shadowA > 6)
        {
            _brush.Color = Color.FromArgb(shadowA, 8, 10, 14);
            g.DrawString(text, font, _brush, new RectangleF(rect.X, rect.Y + 1.0f * s, rect.Width, rect.Height), sf);
        }
        _brush.Color = color;
        g.DrawString(text, font, _brush, rect, sf);
    }

    private RectangleF PlaceNonOverlappingRect(float fallbackX, float fallbackY, float w, float h, Rectangle workArea, PointF[] candidates)
    {
        float margin = 6f * _dpiScale;
        for (int i = 0; i < candidates.Length; i++)
        {
            float cx = Math.Clamp(candidates[i].X, workArea.Left + margin, Math.Max(workArea.Left + margin, workArea.Right - w - margin));
            float cy = Math.Clamp(candidates[i].Y, workArea.Top + margin, Math.Max(workArea.Top + margin, workArea.Bottom - h - margin));
            var rect = new RectangleF(cx, cy, w, h);
            if (!IntersectsAnyOccupied(rect))
                return rect;
        }
        return new RectangleF(
            Math.Clamp(fallbackX, workArea.Left + margin, Math.Max(workArea.Left + margin, workArea.Right - w - margin)),
            Math.Clamp(fallbackY, workArea.Top + margin, Math.Max(workArea.Top + margin, workArea.Bottom - h - margin)),
            w, h);
    }

    private bool IntersectsAnyOccupied(RectangleF rect)
    {
        for (int i = 0; i < _occupiedRects.Count; i++)
        {
            if (_occupiedRects[i].IntersectsWith(rect))
                return true;
        }
        return false;
    }

    private static Color BlendColor(Color a, Color b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return Color.FromArgb(
            (int)(a.A + (b.A - a.A) * t),
            (int)(a.R + (b.R - a.R) * t),
            (int)(a.G + (b.G - a.G) * t),
            (int)(a.B + (b.B - a.B) * t));
    }

    /// <summary>
    /// Renders a macOS Sequoia/Sonoma-inspired twilight aurora desktop backdrop + simulated frosted glass
    /// ResonatorTileForm windows & dark Win11 app windows exclusively for offline --render-preview.
    /// </summary>
    public void RenderSimulatedDesktopBackdrop(Graphics g, int width, int height, IReadOnlyList<TrackedWindow> windows, int hoveredTileNumber = 0)
    {
        float s = _dpiScale;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

        // Velvety twilight base gradient (zero sci-fi grid)
        using (var wallGrad = new LinearGradientBrush(
                   new Rectangle(0, 0, width, height),
                   Color.FromArgb(255, 13, 15, 22),
                   Color.FromArgb(255, 22, 20, 30),
                   128f))
        {
            g.FillRectangle(wallGrad, 0, 0, width, height);
        }

        // Soft abstract aurora mesh blooms inspired by macOS Sequoia / iOS twilight wallpapers
        DrawSoftRadialBloom(g, width * 0.18f, height * 0.72f, width * 0.48f, height * 0.56f, Color.FromArgb(148, 92, 82), 118);
        DrawSoftRadialBloom(g, width * 0.52f, height * 0.20f, width * 0.52f, height * 0.48f, Color.FromArgb(52, 84, 146), 112);
        DrawSoftRadialBloom(g, width * 0.86f, height * 0.44f, width * 0.42f, height * 0.52f, Color.FromArgb(98, 66, 122), 108);
        DrawSoftRadialBloom(g, width * 0.62f, height * 0.86f, width * 0.46f, height * 0.42f, Color.FromArgb(42, 92, 104), 92);
        DrawSoftRadialBloom(g, width * 0.30f, height * 0.38f, width * 0.34f, height * 0.32f, Color.FromArgb(172, 138, 108), 52);

        // Simulated desktop windows (back-to-front)
        for (int i = windows.Count - 1; i >= 0; i--)
        {
            TrackedWindow w = windows[i];
            if (w.IsInstrumentTile)
                DrawSimulatedAcrylicTile(g, w, showHoverDock: hoveredTileNumber > 0 && w.TileNumber == hoveredTileNumber);
            else
                DrawSimulatedWin11AppWindow(g, w);
        }

        // Clean dark translucent Win11 taskbar
        int tbH = (int)(42 * s);
        var taskbar = new Rectangle(0, height - tbH, width, tbH);
        _brush.Color = Color.FromArgb(182, 14, 15, 20);
        g.FillRectangle(_brush, taskbar);
        _penFlat.Color = Color.FromArgb(30, 255, 255, 255);
        _penFlat.Width = 1f;
        g.DrawLine(_penFlat, 0, taskbar.Top, width, taskbar.Top);

        // Subtle centered Win11 app indicator pills
        int iconCount = 6;
        float iconSz = 18f * s;
        float iconGap = 14f * s;
        float rowW = iconCount * iconSz + (iconCount - 1) * iconGap;
        float ix0 = (width - rowW) * 0.5f;
        float iy = taskbar.Top + (tbH - iconSz) * 0.5f;
        Color[] iconTints =
        [
            Color.FromArgb(95, 168, 255),
            Color.FromArgb(242, 206, 128),
            Color.FromArgb(188, 198, 218),
            Color.FromArgb(148, 212, 196),
            Color.FromArgb(198, 178, 242),
            Color.FromArgb(236, 238, 244)
        ];
        for (int i = 0; i < iconCount; i++)
        {
            var ir = new RectangleF(ix0 + i * (iconSz + iconGap), iy, iconSz, iconSz);
            using GraphicsPath ip = CreateRoundedRect(ir, 4.5f * s);
            _brush.Color = Color.FromArgb(i == 0 ? 155 : 78, iconTints[i]);
            g.FillPath(_brush, ip);
            if (i is 1 or 2 or 5)
            {
                _brush.Color = Color.FromArgb(i == 5 ? 210 : 120, 255, 255, 255);
                float dw = (i == 5 ? 10f : 4f) * s;
                g.FillRectangle(_brush, ir.Left + (iconSz - dw) * 0.5f, ir.Bottom + 4.5f * s, dw, 2f * s);
            }
        }

        _brush.Color = Color.FromArgb(132, 224, 228, 236);
        g.DrawString(Loc.T("F6 静音 · F7 发射 · F8 暂停 · F9 退出", "F6 Mute · F7 Burst · F8 Pause · F9 Exit"), _fontCaption, _brush,
            new RectangleF(width - 280f * s, taskbar.Top, 260f * s, tbH), _sfRight);
    }

    private void DrawSimulatedAcrylicTile(Graphics g, TrackedWindow win, bool showHoverDock)
    {
        float s = _dpiScale;
        Rectangle r = win.Bounds;
        float cornerR = 8f * s;

        // Soft multi-pass ambient drop shadow
        for (int i = 4; i >= 1; i--)
        {
            float spread = i * 3.5f * s;
            var sr = new RectangleF(r.Left - spread * 0.45f, r.Top + i * 3.6f * s, r.Width + spread * 0.9f, r.Height + spread * 0.7f);
            using GraphicsPath sp = CreateRoundedRect(sr, cornerR + spread * 0.3f);
            _brush.Color = Color.FromArgb(11 * (5 - i), 0, 0, 0);
            g.FillPath(_brush, sp);
        }

        GraphicsState state = g.Save();
        using GraphicsPath clipPath = CreateRoundedRect(r, cornerR);
        g.SetClip(clipPath);

        // Smoked translucent Acrylic fill + subtle luminous frost sheen simulating blurred backdrop
        using (var tint = new LinearGradientBrush(r,
                   Color.FromArgb(148, 30, 32, 40),
                   Color.FromArgb(178, 18, 19, 25),
                   90f))
        {
            g.FillRectangle(tint, r);
        }
        DrawSoftRadialBloom(g, r.Left + r.Width * 0.25f, r.Top + r.Height * 0.22f, r.Width * 0.75f, r.Height * 0.65f, Color.FromArgb(255, 255, 255), 18);

        // Soft radial caustic bloom from exact impact point when struck or resizing
        Color accent = win.IsMuted ? Color.FromArgb(148, 152, 162) : win.PrimaryColor;
        float glowStrength = Math.Clamp(win.StringVibration * 0.85f + (win.IsResizing ? 0.30f : 0f), 0f, 1f);
        if (glowStrength > 0.02f)
        {
            float gx = r.Left + Math.Clamp(win.LastHitNormalizedX, 0.08f, 0.92f) * r.Width;
            float rx = Math.Max(r.Width * 0.65f, 140f * s);
            float ry = Math.Max(r.Height * 0.78f, 110f * s);
            DrawSoftRadialBloom(g, gx, r.Top, rx, ry, accent, (int)(glowStrength * 88f));
        }

        // Subtle top specular highlight rim
        using (var rim = new LinearGradientBrush(
                   new PointF(r.Left, r.Top + 1f),
                   new PointF(r.Right, r.Top + 1f),
                   Color.FromArgb(14, 255, 255, 255),
                   Color.FromArgb(14, 255, 255, 255)))
        {
            rim.InterpolationColors = new ColorBlend
            {
                Colors =
                [
                    Color.FromArgb(16, 255, 255, 255),
                    Color.FromArgb((int)(68 + glowStrength * 92), accent),
                    Color.FromArgb(16, 255, 255, 255)
                ],
                Positions = [0f, Math.Clamp(win.LastHitNormalizedX, 0.15f, 0.85f), 1f]
            };
            using var rimPen = new Pen(rim, 1.2f * s);
            g.DrawLine(rimPen, r.Left + 8f * s, r.Top + 1f, r.Right - 8f * s, r.Top + 1f);
        }

        // Centered SF-Pro-style note typography
        bool compact = r.Height < (int)(110 * s);
        float shiftUp = showHoverDock && !compact ? 11f * s : 0f;
        float centerY = r.Top + r.Height * 0.50f - shiftUp;
        bool showPlayed = win.LastPlayedHighlight > 0.15f && !string.IsNullOrEmpty(win.LastPlayedNoteName) && !win.IsResizing;
        string displayNote = showPlayed ? win.LastPlayedNoteName : win.Pitch.NoteName;
        double displayFreq = showPlayed && win.LastPlayedFreqHz > 1.0 ? win.LastPlayedFreqHz : win.Pitch.FrequencyHz;

        _brush.Color = Color.FromArgb(win.IsMuted ? 118 : 246, 250, 250, 252);
        g.DrawString(displayNote, _fontTileNote, _brush,
            new RectangleF(r.Left + 10f * s, centerY - (compact ? 22f : 30f) * s, r.Width - 20f * s, 48f * s), _sfCenter);

        if (!compact)
        {
            string sub = win.IsResizing
                ? $"{win.Pitch.FrequencyHz:F1} Hz  ·  {(win.Pitch.CentsOffset >= 0 ? "+" : "")}{win.Pitch.CentsOffset}¢"
                : $"{displayFreq:F0} Hz · {win.MaterialShortLabel}";
            _brush.Color = Color.FromArgb(win.IsMuted ? 95 : 154, 232, 234, 240);
            g.DrawString(sub, _fontTileSub, _brush,
                new RectangleF(r.Left + 12f * s, centerY + 19f * s, r.Width - 24f * s, 16f * s), _sfCenter);

            if (win.IsResizing && r.Width >= (int)(160 * s))
            {
                float bw = Math.Min(r.Width - 64f * s, 120f * s);
                float bx = r.Left + (r.Width - bw) * 0.5f;
                float by = centerY + 41f * s;
                _penRound.Color = Color.FromArgb(46, 255, 255, 255);
                _penRound.Width = 1.5f * s;
                g.DrawLine(_penRound, bx, by, bx + bw, by);
                float norm = Math.Clamp(win.Pitch.CentsOffset / 50f, -1f, 1f);
                float dx = r.Left + r.Width * 0.5f + norm * (bw * 0.48f);
                bool inTune = MathF.Abs(norm) < 0.14f;
                _brush.Color = inTune ? Color.FromArgb(240, 142, 238, 194) : Color.FromArgb(235, 255, 255, 255);
                g.FillEllipse(_brush, dx - 3f * s, by - 3f * s, 6f * s, 6f * s);
            }
        }

        // Optional hover-dock preview (matches ResonatorTileForm when pointer hovers)
        if (showHoverDock && r.Height >= (int)(100 * s))
        {
            float closeD = 22f * s;
            var btnClose = new RectangleF(r.Right - closeD - 10f * s, r.Top + 10f * s, closeD, closeD);
            _brush.Color = Color.FromArgb(30, 255, 255, 255);
            g.FillEllipse(_brush, btnClose);
            AppleIcons.DrawClose(g, btnClose, Color.FromArgb(182, 255, 255, 255), s * 0.9f);

            float pillH = 26f * s;
            float y = r.Bottom - pillH - 10f * s;
            float iconW = 28f * s;
            float timbreW = Math.Clamp(r.Width - iconW * 2f - 44f * s, 56f * s, 96f * s);
            float gap = 4f * s;
            float totalW = timbreW + iconW * 2f + gap * 2f;
            float sx = r.Left + (r.Width - totalW) * 0.5f;

            var btnTimbre = new RectangleF(sx, y, timbreW, pillH);
            var btnLock = new RectangleF(sx + timbreW + gap, y, iconW, pillH);
            var btnMute = new RectangleF(sx + timbreW + gap + iconW + gap, y, iconW, pillH);
            var dock = RectangleF.Inflate(RectangleF.Union(btnTimbre, btnMute), 4f * s, 3f * s);

            using GraphicsPath dp = CreateRoundedRect(dock, dock.Height * 0.5f);
            _brush.Color = Color.FromArgb(152, 14, 15, 18);
            g.FillPath(_brush, dp);
            _penFlat.Color = Color.FromArgb(40, 255, 255, 255);
            _penFlat.Width = 1f;
            g.DrawPath(_penFlat, dp);

            _brush.Color = Color.FromArgb(236, 248, 248, 252);
            g.DrawString(win.MaterialShortLabel, _fontTileChip, _brush, btnTimbre, _sfCenter);
            AppleIcons.DrawLock(g, RectangleF.Inflate(btnLock, -7f * s, -6f * s), Color.FromArgb(228, 255, 255, 255), s * 0.9f, locked: false);
            AppleIcons.DrawSpeaker(g, RectangleF.Inflate(btnMute, -6.5f * s, -6f * s), Color.FromArgb(228, 255, 255, 255), s * 0.9f, muted: false);
        }

        g.Restore(state);
    }

    private void DrawSimulatedWin11AppWindow(Graphics g, TrackedWindow win)
    {
        float s = _dpiScale;
        Rectangle r = win.Bounds;
        float cornerR = 8f * s;

        for (int i = 4; i >= 1; i--)
        {
            float spread = i * 3.2f * s;
            var sr = new RectangleF(r.Left - spread * 0.4f, r.Top + i * 3.4f * s, r.Width + spread * 0.8f, r.Height + spread * 0.6f);
            using GraphicsPath sp = CreateRoundedRect(sr, cornerR + spread * 0.3f);
            _brush.Color = Color.FromArgb(12 * (5 - i), 0, 0, 0);
            g.FillPath(_brush, sp);
        }

        GraphicsState state = g.Save();
        using GraphicsPath clipPath = CreateRoundedRect(r, cornerR);
        g.SetClip(clipPath);

        int titleH = (int)(32 * s);
        bool isTerminal = win.ProcessName.Contains("Terminal", StringComparison.OrdinalIgnoreCase);

        _brush.Color = isTerminal ? Color.FromArgb(232, 18, 20, 26) : Color.FromArgb(226, 26, 28, 35);
        g.FillRectangle(_brush, r);
        _brush.Color = isTerminal ? Color.FromArgb(242, 14, 15, 20) : Color.FromArgb(238, 22, 24, 30);
        g.FillRectangle(_brush, r.Left, r.Top, r.Width, titleH);

        _penFlat.Color = Color.FromArgb(20, 255, 255, 255);
        _penFlat.Width = 1f;
        g.DrawLine(_penFlat, r.Left, r.Top + titleH, r.Right, r.Top + titleH);

        _brush.Color = Color.FromArgb(205, 232, 235, 242);
        float ctrlW = r.Width > 180 * s ? 64f * s : 14f * s;
        g.DrawString(string.IsNullOrEmpty(win.Title) ? win.DisplayName : win.Title, _fontCaption, _brush,
            new RectangleF(r.Left + 14f * s, r.Top, r.Width - ctrlW - 18f * s, titleH), _sfLeft);

        if (r.Width > 180 * s)
        {
            _penRound.Color = Color.FromArgb(118, 220, 224, 232);
            _penRound.Width = 1.1f * s;
            float cy = r.Top + titleH * 0.5f;
            float rx = r.Right - 18f * s;
            g.DrawLine(_penRound, rx - 3.5f * s, cy - 3.5f * s, rx + 3.5f * s, cy + 3.5f * s);
            g.DrawLine(_penRound, rx + 3.5f * s, cy - 3.5f * s, rx - 3.5f * s, cy + 3.5f * s);
            g.DrawRectangle(_penRound, rx - 24f * s, cy - 3.5f * s, 7f * s, 7f * s);
            g.DrawLine(_penRound, rx - 44f * s, cy, rx - 37f * s, cy);
        }

        var line1 = new RectangleF(r.Left + 16f * s, r.Top + titleH + 16f * s, r.Width - 32f * s, 18f * s);
        var line2 = new RectangleF(r.Left + 16f * s, r.Top + titleH + 38f * s, r.Width - 32f * s, 18f * s);
        var line3 = new RectangleF(r.Left + 16f * s, r.Top + titleH + 60f * s, r.Width - 32f * s, 18f * s);
        if (isTerminal)
        {
            _brush.Color = Color.FromArgb(172, 206, 226, 248);
            g.DrawString("PS hwnd-marimba> .\\run.cmd", _fontSimMono, _brush, line1, _sfLeft);
            _brush.Color = Color.FromArgb(128, 188, 198, 212);
            g.DrawString("44.1 kHz Stereo · 32 Voices", _fontSimMono, _brush, line2, _sfLeft);
            g.DrawString("Acrylic glass ready.", _fontSimMono, _brush, line3, _sfLeft);
        }
        else
        {
            string[] items = ["HwndMarimba.exe", "run.cmd", "recordings"];
            for (int i = 0; i < items.Length; i++)
            {
                var row = new RectangleF(r.Left + 16f * s, r.Top + titleH + (16f + i * 24f) * s, r.Width - 32f * s, 20f * s);
                if (i == 0)
                {
                    using GraphicsPath rp = CreateRoundedRect(new RectangleF(row.X - 6f * s, row.Y, row.Width + 12f * s, row.Height), 5f * s);
                    _brush.Color = Color.FromArgb(20, 255, 255, 255);
                    g.FillPath(_brush, rp);
                }
                _brush.Color = Color.FromArgb(i == 2 ? 170 : 120, i == 2 ? Color.FromArgb(236, 198, 128) : Color.FromArgb(190, 200, 218));
                g.FillRectangle(_brush, row.X + 2f * s, row.Y + 6f * s, 8f * s, 8f * s);
                _brush.Color = Color.FromArgb(i == 0 ? 225 : 162, 232, 236, 244);
                g.DrawString(items[i], _fontCaption, _brush, new RectangleF(row.X + 18f * s, row.Y, row.Width - 20f * s, row.Height), _sfLeft);
            }
        }

        g.Restore(state);
    }

    public static GraphicsPath CreateRoundedRect(RectangleF rect, float radius)
    {
        float d = Math.Min(radius * 2f, Math.Min(rect.Width, rect.Height));
        var path = new GraphicsPath();
        if (d <= 1f)
        {
            path.AddRectangle(rect);
            return path;
        }
        path.AddArc(rect.Left, rect.Top, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Top, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.Left, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public void Dispose()
    {
        _fontCaption?.Dispose();
        _fontNoteFloat?.Dispose();
        _fontTiny?.Dispose();
        _fontSupernova?.Dispose();
        _fontPill?.Dispose();
        _fontGlide?.Dispose();
        _fontTileNote?.Dispose();
        _fontTileSub?.Dispose();
        _fontTileChip?.Dispose();
        _fontSimMono?.Dispose();
        _fontTurretIdx?.Dispose();
        _penFlat.Dispose();
        _penRound.Dispose();
        _penDash.Dispose();
        _brush.Dispose();
        _tempPath.Dispose();
        _sfLeft.Dispose();
        _sfRight.Dispose();
        _sfCenter.Dispose();
    }
}
