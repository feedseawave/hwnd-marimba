using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using Microsoft.Win32;

namespace HwndMarimba;

public enum CapsuleControlId
{
    None = -1,
    PauseWave = 0,
    Summon,
    ModeMarbles,
    ModeLaser,
    ScaleBar,
    More,
    Exit,
    Preset0,
    Preset1,
    Preset2,
    Preset3,
    SliderVolume,
    SliderReverb,
    SliderPrimary,
    Root,
    ScaleDrawer,
    FretMode,
    BassFloor,
    AddTile,
    Dismiss,
    AddEmitter,
    ClearOrSweep,
    Record,
    Tray
}

public readonly record struct CapsuleRenderState(
    int ActiveWindowCount,
    int SummonedTileCount,
    int EmitterCount,
    int MonitorIndex,
    int MonitorCount,
    PlayMode Mode,
    ArrangementPreset LastPreset,
    ScaleKind Scale,
    int RootPitchClass,
    bool IsPaused,
    bool IsMuted,
    bool AudioDeviceOpen,
    bool IsRecording,
    double RecordingSeconds,
    bool DrawerExpanded,
    bool BassFloorEnabled,
    bool FrettedWindows,
    bool MinimalHud,
    bool LaserSweepEnabled,
    float SpawnRatePerSec,
    float LaserAngleDeg,
    float Gravity,
    float MasterVolume,
    float ReverbMix,
    float MeterL,
    float MeterR,
    float ExpandT,
    float ModeThumbT,
    float ToastAlpha,
    float AnimTime,
    CapsuleControlId Hovered,
    string? ToastText);

/// <summary>
/// Apple Dynamic Island & Control Center sheet geometry and painter.
/// Fixed max layered canvas prevents DIB reallocation during 60fps spring morphing;
/// transparent pixels outside the active island remain 100% click-through via UpdateLayeredWindow.
/// </summary>
public sealed class CapsuleLayout
{
    public const float LogicalPad = 14f;
    public const float CompactW = 380f;
    public const float CompactH = 42f;
    public const float ExpandedW = 460f;
    public const float ExpandedH = 278f;
    public const float ToastGap = 10f;
    public const float ToastH = 28f;

    public const float LogicalCanvasW = ExpandedW + LogicalPad * 2f;
    public const float LogicalCanvasH = ExpandedH + ToastGap + ToastH + LogicalPad * 2f;

    public float Scale { get; }
    public float ExpandT { get; }
    public bool Expanded => ExpandT > 0.55f;
    public int TotalWidth { get; }
    public int TotalHeight { get; }

    public RectangleF CardRect { get; }
    public float CardRadius { get; }
    public RectangleF HeaderRect { get; }
    public RectangleF ToastRect { get; }

    private readonly Dictionary<CapsuleControlId, RectangleF> _rects = new();
    public IReadOnlyDictionary<CapsuleControlId, RectangleF> ControlRects => _rects;

    public CapsuleLayout(float scale, bool expanded, bool hasToast)
        : this(scale, expanded ? 1f : 0f, hasToast)
    {
    }

    public CapsuleLayout(float scale, float expandT, bool hasToast)
    {
        Scale = Math.Clamp(scale, 0.65f, 3.0f);
        ExpandT = Math.Clamp(expandT, 0f, 1f);
        float s = Scale;
        float t = ExpandT;

        TotalWidth = (int)Math.Ceiling(LogicalCanvasW * s);
        TotalHeight = (int)Math.Ceiling(LogicalCanvasH * s);

        float cw = Lerp(CompactW, ExpandedW, t) * s;
        float ch = Lerp(CompactH, ExpandedH, t) * s;
        float cx = (LogicalCanvasW * s - cw) * 0.5f;
        float cy = LogicalPad * s;

        CardRect = new RectangleF(cx, cy, cw, ch);
        CardRadius = Lerp(21f, 26f, t) * s;
        HeaderRect = new RectangleF(cx, cy, cw, CompactH * s);

        float tw = 360f * s;
        ToastRect = hasToast
            ? new RectangleF((LogicalCanvasW * s - tw) * 0.5f, CardRect.Bottom + ToastGap * s, tw, ToastH * s)
            : RectangleF.Empty;

        // Top Dynamic Island controls (always present, smoothly track morphed width)
        _rects[CapsuleControlId.PauseWave] = new RectangleF(cx + 8f * s, cy + 5f * s, 34f * s, 32f * s);
        _rects[CapsuleControlId.Summon] = new RectangleF(cx + 46f * s, cy + 5f * s, 30f * s, 32f * s);

        // Symmetrically center the (Mode + ScaleBar) cluster between Summon and More at every morph frame
        float segX = cx + (cw - 210f * s) * 0.5f;
        _rects[CapsuleControlId.ModeMarbles] = new RectangleF(segX, cy + 7f * s, 62f * s, 28f * s);
        _rects[CapsuleControlId.ModeLaser] = new RectangleF(segX + 62f * s, cy + 7f * s, 62f * s, 28f * s);

        _rects[CapsuleControlId.ScaleBar] = new RectangleF(segX + 132f * s, cy + 7f * s, 78f * s, 28f * s);
        _rects[CapsuleControlId.More] = new RectangleF(cx + cw - 76f * s, cy + 5f * s, 32f * s, 32f * s);
        _rects[CapsuleControlId.Exit] = new RectangleF(cx + cw - 40f * s, cy + 5f * s, 32f * s, 32f * s);

        if (t > 0.02f)
        {
            float ex = (LogicalCanvasW - ExpandedW) * 0.5f * s;
            RectangleF Sheet(float x, float y, float w, float h) =>
                new(ex + x * s, cy + y * s, w * s, h * s);

            // Row 1: 4 preset cards
            _rects[CapsuleControlId.Preset0] = Sheet(18, 54, 100, 52);
            _rects[CapsuleControlId.Preset1] = Sheet(126, 54, 100, 52);
            _rects[CapsuleControlId.Preset2] = Sheet(234, 54, 100, 52);
            _rects[CapsuleControlId.Preset3] = Sheet(342, 54, 100, 52);

            // Row 2 & 3: iOS Control Center thick pill sliders
            _rects[CapsuleControlId.SliderVolume] = Sheet(18, 116, 208, 32);
            _rects[CapsuleControlId.SliderReverb] = Sheet(234, 116, 208, 32);
            _rects[CapsuleControlId.SliderPrimary] = Sheet(18, 156, 424, 32);

            // Row 4: Tuning & surface toggles
            _rects[CapsuleControlId.Root] = Sheet(18, 198, 80, 30);
            _rects[CapsuleControlId.ScaleDrawer] = Sheet(106, 198, 110, 30);
            _rects[CapsuleControlId.FretMode] = Sheet(224, 198, 108, 30);
            _rects[CapsuleControlId.BassFloor] = Sheet(340, 198, 102, 30);

            // Row 5: Utility footer pills
            _rects[CapsuleControlId.AddTile] = Sheet(18, 236, 66, 28);
            _rects[CapsuleControlId.Dismiss] = Sheet(90, 236, 54, 28);
            _rects[CapsuleControlId.AddEmitter] = Sheet(150, 236, 84, 28);
            _rects[CapsuleControlId.ClearOrSweep] = Sheet(240, 236, 58, 28);
            _rects[CapsuleControlId.Record] = Sheet(304, 236, 82, 28);
            _rects[CapsuleControlId.Tray] = Sheet(392, 236, 50, 28);
        }
    }

    public CapsuleControlId HitTest(PointF pt)
    {
        if (!CardRect.Contains(pt)) return CapsuleControlId.None;
        foreach (var kv in _rects)
        {
            if ((int)kv.Key > (int)CapsuleControlId.Exit && !Expanded)
                continue;
            if (kv.Value.Contains(pt))
                return kv.Key;
        }
        return CapsuleControlId.None;
    }

    public RectangleF GetRect(CapsuleControlId id) => _rects[id];

    public bool ValidateNoOverlaps(out string? error)
    {
        var items = _rects.Where(kv => (int)kv.Key <= (int)CapsuleControlId.Exit || Expanded).ToArray();
        for (int i = 0; i < items.Length; i++)
        {
            RectangleF r = items[i].Value;
            if (!CardRect.Contains(RectangleF.Inflate(r, -0.5f, -0.5f)))
            {
                error = $"{items[i].Key} {r} outside CardRect {CardRect} at scale {Scale}";
                return false;
            }
            for (int j = i + 1; j < items.Length; j++)
            {
                // ModeMarbles and ModeLaser share a segmented boundary seamlessly
                if ((items[i].Key == CapsuleControlId.ModeMarbles && items[j].Key == CapsuleControlId.ModeLaser) ||
                    (items[j].Key == CapsuleControlId.ModeMarbles && items[i].Key == CapsuleControlId.ModeLaser))
                    continue;
                if (r.IntersectsWith(items[j].Value))
                {
                    error = $"{items[i].Key} overlaps {items[j].Key} at scale {Scale}";
                    return false;
                }
            }
        }
        error = null;
        return true;
    }

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;

    public static void Paint(Graphics g, CapsuleLayout layout, CapsuleRenderState st)
    {
        float s = layout.Scale;
        float t = layout.ExpandT;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

        using var fUi = AppleIcons.CreateUiFont(11.5f * s, semibold: false);
        using var fUiBold = AppleIcons.CreateUiFont(11.5f * s, semibold: true);
        using var fSmall = AppleIcons.CreateUiFont(10.5f * s, semibold: false);
        using var fVal = AppleIcons.CreateLatinFont(11.0f * s, semibold: true);
        using var sfCenter = new StringFormat(StringFormatFlags.NoWrap) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter };
        using var sfLeft = new StringFormat(StringFormatFlags.NoWrap) { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter };
        using var sfRight = new StringFormat(StringFormatFlags.NoWrap) { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter };

        // 1. Main Dynamic Island / Control Center obsidian frosted glass card
        DrawAppleGlassCard(g, layout.CardRect, layout.CardRadius, s, 1f);

        // 2. Top Header Bar Controls
        RectangleF rWave = layout.GetRect(CapsuleControlId.PauseWave);
        DrawCircleHover(g, rWave, st.Hovered == CapsuleControlId.PauseWave, Color.White, 34);
        var waveIconRect = RectangleF.Inflate(rWave, -9f * s, -9f * s);
        Color waveCol = st.IsPaused ? Color.FromArgb(200, 210, 214, 224) : Color.FromArgb(245, 250, 250, 252);
        AppleIcons.DrawLivingWaveform(g, waveIconRect, st.MeterL, st.MeterR, st.AnimTime, waveCol, st.IsPaused, st.Hovered == CapsuleControlId.PauseWave);

        if (st.IsRecording)
        {
            float pulse = 0.5f + 0.5f * MathF.Sin(st.AnimTime * 5.2f);
            using var recDot = new SolidBrush(Color.FromArgb((int)(140 + 115 * pulse), 255, 69, 58));
            float dr = 3.0f * s;
            g.FillEllipse(recDot, rWave.Right - dr * 2.2f, rWave.Top + dr * 1.4f, dr * 2f, dr * 2f);
        }

        RectangleF rSummon = layout.GetRect(CapsuleControlId.Summon);
        DrawCircleHover(g, rSummon, st.Hovered == CapsuleControlId.Summon, Color.White, 34);
        AppleIcons.DrawStageTiles(g, RectangleF.Inflate(rSummon, -7.5f * s, -8.5f * s),
            Color.FromArgb(st.SummonedTileCount > 0 ? 250 : 205, st.SummonedTileCount > 0 ? Color.FromArgb(245, 208, 138) : Color.White), s);
        if (st.SummonedTileCount > 0)
        {
            using var dot = new SolidBrush(Color.FromArgb(230, 245, 208, 138));
            g.FillEllipse(dot, rSummon.Left + rSummon.Width * 0.5f - 1.8f * s, rSummon.Bottom - 5.2f * s, 3.6f * s, 3.6f * s);
        }

        // Smooth sliding segmented pill for Mode (音珠 | 光弦)
        RectangleF rM = layout.GetRect(CapsuleControlId.ModeMarbles);
        RectangleF rL = layout.GetRect(CapsuleControlId.ModeLaser);
        RectangleF segRect = RectangleF.Union(rM, rL);
        using (var segPath = SceneRenderer.CreateRoundedRect(segRect, segRect.Height * 0.5f))
        using (var segBg = new SolidBrush(Color.FromArgb(28, 255, 255, 255)))
            g.FillPath(segBg, segPath);

        float thumbX = Lerp(rM.Left, rL.Left, Math.Clamp(st.ModeThumbT, 0f, 1f)) + 2f * s;
        var thumbRect = new RectangleF(thumbX, segRect.Top + 2f * s, rM.Width - 4f * s, segRect.Height - 4f * s);
        using (var thumbPath = SceneRenderer.CreateRoundedRect(thumbRect, thumbRect.Height * 0.5f))
        using (var thumbBg = new SolidBrush(Color.FromArgb(235, 250, 250, 252)))
            g.FillPath(thumbBg, thumbPath);

        bool laserSel = st.ModeThumbT > 0.5f;
        Color colM = laserSel ? Color.FromArgb(200, 242, 242, 247) : Color.FromArgb(245, 20, 20, 24);
        Color colL = laserSel ? Color.FromArgb(245, 20, 20, 24) : Color.FromArgb(200, 242, 242, 247);
        AppleIcons.DrawPearlMode(g, new RectangleF(rM.Left + 8.5f * s, rM.Top + 7.5f * s, 12.5f * s, 12.5f * s), colM, s * 0.9f);
        using (var bm = new SolidBrush(colM))
            g.DrawString(Loc.T("音珠", "Pearl"), fUiBold, bm, new RectangleF(rM.Left + 22f * s, rM.Top, rM.Width - 24f * s, rM.Height), sfLeft);

        AppleIcons.DrawPrismMode(g, new RectangleF(rL.Left + 8.5f * s, rL.Top + 7.5f * s, 12.5f * s, 12.5f * s), colL, s * 0.9f);
        using (var bl = new SolidBrush(colL))
            g.DrawString(Loc.T("光弦", "Prism"), fUiBold, bl, new RectangleF(rL.Left + 22f * s, rL.Top, rL.Width - 24f * s, rL.Height), sfLeft);

        // Scale quick pill
        RectangleF rScale = layout.GetRect(CapsuleControlId.ScaleBar);
        DrawTonalPill(g, rScale, st.Hovered == CapsuleControlId.ScaleBar ? 38 : 16, false, 1f);
        string shortScale = st.Scale == ScaleKind.FreeChromatic
            ? Loc.T("自由滑音", "Free Glide")
            : $"{AcousticPitch.GetRootName(st.RootPitchClass)} {AcousticPitch.GetShortScaleLabel(st.Scale)}";
        using (var sb = new SolidBrush(Color.FromArgb(228, 244, 244, 248)))
            g.DrawString(shortScale, fUi, sb, rScale, sfCenter);

        // More (...) / Collapse (^) button
        RectangleF rMore = layout.GetRect(CapsuleControlId.More);
        DrawCircleHover(g, rMore, st.Hovered == CapsuleControlId.More || st.DrawerExpanded, Color.White, st.DrawerExpanded ? 42 : 34);
        AppleIcons.DrawSlidersOrChevron(g, RectangleF.Inflate(rMore, -7.5f * s, -8f * s), Color.FromArgb(228, 248, 248, 252), s, st.DrawerExpanded);

        // Close (x) button
        RectangleF rExit = layout.GetRect(CapsuleControlId.Exit);
        bool exitHover = st.Hovered == CapsuleControlId.Exit;
        DrawCircleHover(g, rExit, exitHover, exitHover ? Color.FromArgb(255, 69, 58) : Color.White, exitHover ? 165 : 0);
        AppleIcons.DrawClose(g, RectangleF.Inflate(rExit, -8f * s, -8f * s), Color.FromArgb(exitHover ? 250 : 148, 255, 255, 255), s);

        // 3. Expanded Control Center Content (clipped smoothly inside morphing CardRect!)
        if (t > 0.08f)
        {
            float contentAlpha = Math.Clamp((t - 0.25f) / 0.70f, 0f, 1f);
            if (contentAlpha > 0.01f)
            {
                GraphicsState saved = g.Save();
                using var clipPath = SceneRenderer.CreateRoundedRect(layout.CardRect, layout.CardRadius);
                g.SetClip(clipPath);

                // Subtle 1px hairline divider beneath header
                using (var divPen = new Pen(Color.FromArgb((int)(contentAlpha * 24), 255, 255, 255), 1f))
                    g.DrawLine(divPen, layout.CardRect.Left + 18f * s, layout.HeaderRect.Bottom + 2f * s, layout.CardRect.Right - 18f * s, layout.HeaderRect.Bottom + 2f * s);

                // Row 1: 4 Preset Cards
                DrawPresetCard(g, layout.GetRect(CapsuleControlId.Preset0), ArrangementPreset.MajorWaterfall, st, fSmall, sfCenter, s, contentAlpha);
                DrawPresetCard(g, layout.GetRect(CapsuleControlId.Preset1), ArrangementPreset.PentatonicChime, st, fSmall, sfCenter, s, contentAlpha);
                DrawPresetCard(g, layout.GetRect(CapsuleControlId.Preset2), ArrangementPreset.PlasmaTowers, st, fSmall, sfCenter, s, contentAlpha);
                DrawPresetCard(g, layout.GetRect(CapsuleControlId.Preset3), ArrangementPreset.LaserPrism, st, fSmall, sfCenter, s, contentAlpha);

                // Row 2: Apple Control Center thick pill sliders (Volume & Reverb)
                float volNorm = st.IsMuted ? 0f : st.MasterVolume;
                DrawControlCenterSlider(g, layout.GetRect(CapsuleControlId.SliderVolume), volNorm,
                    st.IsMuted ? Loc.T("已静音", "Muted") : Loc.T("音量", "Volume"), $"{(int)Math.Round(volNorm * 100)}%",
                    (gg, ir, col) => AppleIcons.DrawSpeaker(gg, ir, col, s * 0.9f, st.IsMuted),
                    fSmall, fVal, sfLeft, sfRight, s, contentAlpha);

                float revNorm = Math.Clamp(st.ReverbMix / 0.75f, 0f, 1f);
                DrawControlCenterSlider(g, layout.GetRect(CapsuleControlId.SliderReverb), revNorm,
                    Loc.T("空间混响", "Reverb"), $"{(int)Math.Round(revNorm * 100)}%",
                    (gg, ir, col) => AppleIcons.DrawReverb(gg, ir, col, s * 0.9f),
                    fSmall, fVal, sfLeft, sfRight, s, contentAlpha);

                // Row 3: Context thick pill slider (Spawn Rate or Laser Angle)
                bool isLaser = st.Mode == PlayMode.OpticalLaser;
                if (isLaser)
                {
                    float angNorm = Math.Clamp((st.LaserAngleDeg - 10f) / 160f, 0f, 1f);
                    DrawControlCenterSlider(g, layout.GetRect(CapsuleControlId.SliderPrimary), angNorm,
                        Loc.T("光束角度", "Beam Angle"), $"{st.LaserAngleDeg:F0}°",
                        (gg, ir, col) => AppleIcons.DrawPrismMode(gg, ir, col, s * 0.9f),
                        fSmall, fVal, sfLeft, sfRight, s, contentAlpha);
                }
                else
                {
                    float rateNorm = Math.Clamp((st.SpawnRatePerSec - 0.3f) / 4.7f, 0f, 1f);
                    DrawControlCenterSlider(g, layout.GetRect(CapsuleControlId.SliderPrimary), rateNorm,
                        Loc.T("音珠流速", "Flow Rate"), $"{st.SpawnRatePerSec:F1} / s",
                        (gg, ir, col) => AppleIcons.DrawTempo(gg, ir, col),
                        fSmall, fVal, sfLeft, sfRight, s, contentAlpha);
                }

                // Row 4: Tuning & surface toggles
                DrawTextPill(g, layout.GetRect(CapsuleControlId.Root), $"{Loc.T("根音", "Root")} {AcousticPitch.GetRootName(st.RootPitchClass)}",
                    st.Hovered == CapsuleControlId.Root, false, fSmall, sfCenter, contentAlpha);
                DrawTextPill(g, layout.GetRect(CapsuleControlId.ScaleDrawer), AcousticPitch.GetScaleLabel(st.Scale),
                    st.Hovered == CapsuleControlId.ScaleDrawer, false, fSmall, sfCenter, contentAlpha);
                DrawTextPill(g, layout.GetRect(CapsuleControlId.FretMode), st.FrettedWindows ? Loc.T("顶边琴键", "Fretted Top") : Loc.T("单音琴砖", "Single Note"),
                    st.Hovered == CapsuleControlId.FretMode, st.FrettedWindows, fSmall, sfCenter, contentAlpha);
                DrawTextPill(g, layout.GetRect(CapsuleControlId.BassFloor), Loc.T("底板低音", "Bass Floor"),
                    st.Hovered == CapsuleControlId.BassFloor, st.BassFloorEnabled, fSmall, sfCenter, contentAlpha);

                // Row 5: Utility footer pills
                DrawTextPill(g, layout.GetRect(CapsuleControlId.AddTile), Loc.T("+ 音砖", "+ Tile"),
                    st.Hovered == CapsuleControlId.AddTile, false, fSmall, sfCenter, contentAlpha);
                DrawTextPill(g, layout.GetRect(CapsuleControlId.Dismiss), Loc.T("回收", "Close"),
                    st.Hovered == CapsuleControlId.Dismiss && st.SummonedTileCount > 0, false, fSmall, sfCenter, contentAlpha, dimmed: st.SummonedTileCount == 0);
                DrawTextPill(g, layout.GetRect(CapsuleControlId.AddEmitter), $"{Loc.T("发射", "Emit")} {st.EmitterCount}/{AcousticWorld.MaxEmitters}",
                    st.Hovered == CapsuleControlId.AddEmitter && st.EmitterCount < AcousticWorld.MaxEmitters, false, fSmall, sfCenter, contentAlpha, dimmed: st.EmitterCount >= AcousticWorld.MaxEmitters);
                DrawTextPill(g, layout.GetRect(CapsuleControlId.ClearOrSweep), isLaser ? (st.LaserSweepEnabled ? Loc.T("摆扫", "Sweep") : Loc.T("锁定", "Fixed")) : Loc.T("清空", "Clear"),
                    st.Hovered == CapsuleControlId.ClearOrSweep, isLaser && st.LaserSweepEnabled, fSmall, sfCenter, contentAlpha);

                RectangleF rRec = layout.GetRect(CapsuleControlId.Record);
                DrawTonalPill(g, rRec, st.IsRecording ? 56 : (st.Hovered == CapsuleControlId.Record ? 40 : 18), false, contentAlpha,
                    tintOverride: st.IsRecording ? Color.FromArgb(255, 69, 58) : null);
                float dotPulse = st.IsRecording ? (0.55f + 0.45f * MathF.Sin(st.AnimTime * 5f)) : 0.9f;
                using (var db = new SolidBrush(Color.FromArgb((int)(contentAlpha * 240 * dotPulse), 255, 69, 58)))
                {
                    float dd = 6.5f * s;
                    g.FillEllipse(db, rRec.Left + 11f * s, rRec.Top + (rRec.Height - dd) * 0.5f, dd, dd);
                }
                string recLabel = st.IsRecording ? $"{TimeSpan.FromSeconds(st.RecordingSeconds):mm\\:ss}" : Loc.T("录制", "Record");
                using (var rb = new SolidBrush(Color.FromArgb((int)(contentAlpha * 240), 250, 248, 250)))
                    g.DrawString(recLabel, st.IsRecording ? fVal : fSmall, rb, new RectangleF(rRec.Left + 21f * s, rRec.Top, rRec.Width - 26f * s, rRec.Height), sfLeft);

                DrawTextPill(g, layout.GetRect(CapsuleControlId.Tray), Loc.T("托盘", "Tray"),
                    st.Hovered == CapsuleControlId.Tray, false, fSmall, sfCenter, contentAlpha);

                g.Restore(saved);
            }
        }

        // 4. Floating Live-Activity Toast Pill
        if (st.ToastAlpha > 0.01f && !string.IsNullOrEmpty(st.ToastText) && !layout.ToastRect.IsEmpty)
        {
            float ta = Math.Clamp(st.ToastAlpha, 0f, 1f);
            SizeF sz = g.MeasureString(st.ToastText, fSmall);
            float tw = Math.Clamp(sz.Width + 28f * s, 120f * s, 440f * s);
            var tr = new RectangleF(
                layout.ToastRect.Left + (layout.ToastRect.Width - tw) * 0.5f,
                layout.ToastRect.Top - (1f - ta) * 6f * s,
                tw,
                layout.ToastRect.Height);

            DrawAppleGlassCard(g, tr, tr.Height * 0.5f, s * 0.85f, ta);
            using var tb = new SolidBrush(Color.FromArgb((int)(ta * 232), 245, 245, 250));
            g.DrawString(st.ToastText, fSmall, tb, tr, sfCenter);
        }
    }

    private static void DrawAppleGlassCard(Graphics g, RectangleF rect, float radius, float s, float alpha)
    {
        // Soft, serene ambient drop shadow (macOS elevation)
        for (int i = 4; i >= 1; i--)
        {
            var sh = new RectangleF(rect.Left - i * 1.1f * s, rect.Top + i * 2.2f * s, rect.Width + i * 2.2f * s, rect.Height + i * 1.2f * s);
            using var sp = SceneRenderer.CreateRoundedRect(sh, radius + i * 1.2f * s);
            using var sb = new SolidBrush(Color.FromArgb((int)((22 - i * 4) * alpha), 0, 0, 0));
            g.FillPath(sb, sp);
        }

        using var gp = SceneRenderer.CreateRoundedRect(rect, radius);
        using (var bg = new LinearGradientBrush(rect,
                   Color.FromArgb((int)(242 * alpha), 28, 28, 32),
                   Color.FromArgb((int)(248 * alpha), 15, 15, 19),
                   90f))
        {
            g.FillPath(bg, gp);
        }

        // Signature Apple Liquid Glass specular top-to-bottom hairline rim
        using var rimBrush = new LinearGradientBrush(rect,
            Color.FromArgb((int)(66 * alpha), 255, 255, 255),
            Color.FromArgb((int)(14 * alpha), 255, 255, 255),
            90f);
        using var rimPen = new Pen(rimBrush, 1.05f * s);
        g.DrawPath(rimPen, gp);
    }

    private static void DrawCircleHover(Graphics g, RectangleF r, bool active, Color color, int alpha)
    {
        if (!active || alpha <= 0) return;
        float d = Math.Min(r.Width, r.Height) - 2f;
        var cr = new RectangleF(r.Left + (r.Width - d) * 0.5f, r.Top + (r.Height - d) * 0.5f, d, d);
        using var b = new SolidBrush(Color.FromArgb(alpha, color));
        g.FillEllipse(b, cr);
    }

    private static void DrawTonalPill(Graphics g, RectangleF r, int fillAlpha, bool solidActive, float alpha, Color? tintOverride = null)
    {
        using var gp = SceneRenderer.CreateRoundedRect(r, Math.Min(11f, r.Height * 0.42f));
        Color col = tintOverride ?? Color.White;
        int a = (int)((solidActive ? 232 : fillAlpha) * alpha);
        if (a > 0)
        {
            using var b = new SolidBrush(Color.FromArgb(a, col));
            g.FillPath(b, gp);
        }
    }

    private static void DrawTextPill(Graphics g, RectangleF r, string text, bool hovered, bool active, Font font, StringFormat sf, float alpha, bool dimmed = false)
    {
        DrawTonalPill(g, r, dimmed ? 10 : hovered ? 40 : 18, active, alpha);
        Color fg = active
            ? Color.FromArgb((int)(245 * alpha), 20, 20, 24)
            : Color.FromArgb((int)((dimmed ? 92 : 228) * alpha), 246, 246, 250);
        using var b = new SolidBrush(fg);
        g.DrawString(text, font, b, r, sf);
    }

    private static void DrawPresetCard(Graphics g, RectangleF r, ArrangementPreset preset, CapsuleRenderState st, Font font, StringFormat sf, float s, float alpha)
    {
        bool active = st.LastPreset == preset && st.SummonedTileCount > 0;
        bool hovered = (preset == ArrangementPreset.MajorWaterfall && st.Hovered == CapsuleControlId.Preset0)
                    || (preset == ArrangementPreset.PentatonicChime && st.Hovered == CapsuleControlId.Preset1)
                    || (preset == ArrangementPreset.PlasmaTowers && st.Hovered == CapsuleControlId.Preset2)
                    || (preset == ArrangementPreset.LaserPrism && st.Hovered == CapsuleControlId.Preset3);

        using var gp = SceneRenderer.CreateRoundedRect(r, 14f * s);
        int bgA = (int)((active ? 232 : hovered ? 38 : 18) * alpha);
        using (var bg = new SolidBrush(Color.FromArgb(bgA, 255, 255, 255)))
            g.FillPath(bg, gp);

        Color fg = active ? Color.FromArgb((int)(245 * alpha), 20, 20, 24) : Color.FromArgb((int)(228 * alpha), 246, 246, 250);
        var iconRect = new RectangleF(r.Left + (r.Width - 22f * s) * 0.5f, r.Top + 9f * s, 22f * s, 18f * s);
        AppleIcons.DrawPresetGlyph(g, iconRect, preset, fg, s);
        using var tb = new SolidBrush(fg);
        g.DrawString(AcousticPitch.GetPresetLabel(preset), font, tb, new RectangleF(r.Left + 4f * s, r.Top + 30f * s, r.Width - 8f * s, 16f * s), sf);
    }

    private static void DrawControlCenterSlider(
        Graphics g, RectangleF r, float norm, string label, string valueText,
        Action<Graphics, RectangleF, Color> drawIcon,
        Font fLabel, Font fVal, StringFormat sfLeft, StringFormat sfRight, float s, float alpha)
    {
        norm = Math.Clamp(norm, 0f, 1f);
        float radius = 12f * s;
        using var pillPath = SceneRenderer.CreateRoundedRect(r, radius);

        using (var trackBg = new SolidBrush(Color.FromArgb((int)(24 * alpha), 255, 255, 255)))
            g.FillPath(trackBg, pillPath);

        float fillW = Math.Max(norm > 0.005f ? radius * 1.15f : 0f, r.Width * norm);
        if (fillW > 0.5f)
        {
            GraphicsState st = g.Save();
            g.SetClip(pillPath);
            using var fillBg = new SolidBrush(Color.FromArgb((int)(228 * alpha), 250, 250, 252));
            g.FillRectangle(fillBg, r.Left, r.Top, fillW, r.Height);
            g.Restore(st);
        }

        // Subtle inner rim
        using (var rim = new Pen(Color.FromArgb((int)(22 * alpha), 255, 255, 255), 0.9f))
            g.DrawPath(rim, pillPath);

        // Adaptive contrast: dark glyph over white fill, soft white over dark track
        bool leftOnWhite = fillW > 52f * s;
        bool rightOnWhite = fillW > r.Width - 36f * s;
        Color leftCol = leftOnWhite ? Color.FromArgb((int)(240 * alpha), 20, 20, 24) : Color.FromArgb((int)(228 * alpha), 246, 246, 250);
        Color rightCol = rightOnWhite ? Color.FromArgb((int)(220 * alpha), 30, 30, 36) : Color.FromArgb((int)(180 * alpha), 236, 236, 242);

        var iconRect = new RectangleF(r.Left + 10f * s, r.Top + (r.Height - 14f * s) * 0.5f, 14f * s, 14f * s);
        drawIcon(g, iconRect, leftCol);
        using (var lb = new SolidBrush(leftCol))
            g.DrawString(label, fLabel, lb, new RectangleF(r.Left + 30f * s, r.Top, r.Width - 78f * s, r.Height), sfLeft);
        using (var vb = new SolidBrush(rightCol))
            g.DrawString(valueText, fVal, vb, new RectangleF(r.Right - 64f * s, r.Top, 54f * s, r.Height), sfRight);
    }
}

/// <summary>
/// Draggable Apple Dynamic Island floating capsule with 60fps spring-morphing Control Center sheet,
/// system tray menu, global hotkeys (F6/F7/F8/F9), monitor switching, WAV recording, and settings persistence.
/// </summary>
public sealed class ControlCapsuleForm : Form
{
    private const int HotkeyIdMute = 9001;
    private const int HotkeyIdBurst = 9002;
    private const int HotkeyIdPause = 9003;
    private const int HotkeyIdF9 = 9004;
    private const int HotkeyIdCtrlShiftQ = 9005;

    private const uint VK_F6 = 0x75;
    private const uint VK_F7 = 0x76;
    private const uint VK_F8 = 0x77;
    private const uint VK_F9 = 0x78;
    private const uint VK_Q = 0x51;

    private readonly uint _activateMsgId;
    private readonly AppSettings _settings;
    private readonly WindowScanner _scanner;
    private readonly MarimbaSynth _synth;
    private readonly AcousticWorld _world;
    private readonly SceneRenderer _renderer;
    private readonly LayeredSurface _capsuleSurface;
    private readonly Dictionary<int, EmitterTurretForm> _turrets = new();
    private readonly System.Windows.Forms.Timer _frameTimer;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly NotifyIcon _trayIcon;
    private readonly ContextMenuStrip _trayMenu;
    private readonly ToolStripMenuItem _trayShowItem;
    private readonly ToolStripMenuItem _trayPauseItem;
    private readonly ToolStripMenuItem _trayMuteItem;
    private readonly ToolStripMenuItem _trayMonitorItem;
    private readonly ToolStripMenuItem _traySummonItem;
    private readonly ToolStripMenuItem _trayDismissItem;
    private readonly ToolStripMenuItem _trayLangMenu;
    private readonly ToolStripMenuItem _trayLangAuto;
    private readonly ToolStripMenuItem _trayLangZh;
    private readonly ToolStripMenuItem _trayLangEn;
    private readonly ToolStripMenuItem _trayExitItem;

    private OverlayWindow _overlay;
    private Screen[] _screens = Screen.AllScreens;
    private int _monitorIndex;
    private Rectangle _screenBounds;
    private Rectangle _workArea;
    private float _dpiScale = 1f;
    private float _capsuleScale = 1f;
    private CapsuleLayout _layout;

    private bool _drawerExpanded;
    private float _expandT;
    private float _modeThumbT;
    private float _toastAlpha;
    private string? _toastText;
    private double _toastExpireSec;
    private bool _hiddenToTray;
    private bool _dirtyCapsule = true;

    private double _lastTimeSec;
    private int _frameCounter;
    private List<TrackedWindow> _trackedWindows = [];

    private CapsuleControlId _hovered = CapsuleControlId.None;
    private CapsuleControlId _draggingSlider = CapsuleControlId.None;
    private bool _draggingWindow;
    private Point _dragStartScreen;
    private Point _formStartPos;

    public ControlCapsuleForm(uint activateMsgId)
    {
        _activateMsgId = activateMsgId;
        _settings = AppSettings.Load();
        if (Loc.Setting == AppLanguage.Auto)
            Loc.SetLanguage(_settings.Language);

        _screens = Screen.AllScreens;
        _monitorIndex = Math.Clamp(_settings.MonitorIndex, 0, Math.Max(0, _screens.Length - 1));
        _screenBounds = _screens[_monitorIndex].Bounds;
        _workArea = _screens[_monitorIndex].WorkingArea;

        _scanner = new WindowScanner
        {
            Scale = _settings.Scale,
            RootPitchClass = _settings.RootPitchClass
        };
        _scanner.TilePluckRequested += OnTilePluckRequested;

        _synth = new MarimbaSynth(offlineMode: false)
        {
            MasterVolume = _settings.MasterVolume,
            ReverbMix = _settings.ReverbMix
        };

        _world = new AcousticWorld
        {
            Mode = _settings.Mode,
            Scale = _settings.Scale,
            RootPitchClass = _settings.RootPitchClass,
            SpawnRatePerSec = _settings.SpawnRatePerSec,
            LaserAngleDeg = _settings.LaserAngleDeg,
            Gravity = _settings.Gravity,
            LaserSweepEnabled = _settings.LaserSweepEnabled,
            BassFloorEnabled = _settings.BassFloorEnabled,
            FrettedWindows = _settings.FrettedWindows
        };
        _modeThumbT = _settings.Mode == PlayMode.OpticalLaser ? 1f : 0f;

        _renderer = new SceneRenderer(1f);
        _overlay = new OverlayWindow(_screenBounds);
        _layout = new CapsuleLayout(1f, 0f, false);
        _capsuleSurface = new LayeredSurface(_layout.TotalWidth, _layout.TotalHeight);

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        AutoScaleMode = AutoScaleMode.None;
        Text = "HWND-Marimba";
        Size = new Size(_layout.TotalWidth, _layout.TotalHeight);

        Icon? appIcon = TryLoadAppIcon();
        if (appIcon != null) Icon = appIcon;

        _trayMenu = new ContextMenuStrip { ShowImageMargin = true };
        _trayShowItem = new ToolStripMenuItem(string.Empty, null, (_, _) => RestoreAndCenterCapsule());
        _trayPauseItem = new ToolStripMenuItem(string.Empty, null, (_, _) => TogglePause());
        _trayMuteItem = new ToolStripMenuItem(string.Empty, null, (_, _) => ToggleMute());
        _trayMonitorItem = new ToolStripMenuItem(string.Empty, null, (_, _) => CycleMonitor()) { Enabled = _screens.Length > 1 };
        _traySummonItem = new ToolStripMenuItem(string.Empty, null, (_, _) => SummonPreset(_settings.LastPreset));
        _trayDismissItem = new ToolStripMenuItem(string.Empty, null, (_, _) => DismissTiles());
        _trayLangMenu = new ToolStripMenuItem("Language / 语言");
        _trayLangAuto = new ToolStripMenuItem("Auto (System)", null, (_, _) => SetAppLanguage(AppLanguage.Auto));
        _trayLangZh = new ToolStripMenuItem("简体中文", null, (_, _) => SetAppLanguage(AppLanguage.ZhCn));
        _trayLangEn = new ToolStripMenuItem("English", null, (_, _) => SetAppLanguage(AppLanguage.EnUs));
        _trayLangMenu.DropDownItems.AddRange([_trayLangAuto, _trayLangZh, _trayLangEn]);
        _trayExitItem = new ToolStripMenuItem(string.Empty, null, (_, _) => Close());

        _trayMenu.Items.Add(_trayShowItem);
        _trayMenu.Items.Add(new ToolStripSeparator());
        _trayMenu.Items.Add(_trayPauseItem);
        _trayMenu.Items.Add(_trayMuteItem);
        _trayMenu.Items.Add(_trayMonitorItem);
        _trayMenu.Items.Add(_traySummonItem);
        _trayMenu.Items.Add(_trayDismissItem);
        _trayMenu.Items.Add(_trayLangMenu);
        _trayMenu.Items.Add(new ToolStripSeparator());
        _trayMenu.Items.Add(_trayExitItem);

        _trayIcon = new NotifyIcon
        {
            Icon = appIcon ?? SystemIcons.Application,
            ContextMenuStrip = _trayMenu,
            Visible = true
        };
        _trayIcon.DoubleClick += (_, _) => RestoreAndCenterCapsule();
        RefreshLocalizedTrayMenu();

        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

        _frameTimer = new System.Windows.Forms.Timer { Interval = 16 };
        _frameTimer.Tick += OnFrameTick;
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

    private static Icon? TryLoadAppIcon()
    {
        try
        {
            using Stream? res = typeof(ControlCapsuleForm).Assembly.GetManifestResourceStream("HwndMarimba.app.ico");
            if (res != null) return new Icon(res);

            string icoPath = Path.Combine(AppContext.BaseDirectory, "app.ico");
            if (File.Exists(icoPath)) return new Icon(icoPath);

            string? exePath = Environment.ProcessPath ?? Application.ExecutablePath;
            return !string.IsNullOrEmpty(exePath) ? Icon.ExtractAssociatedIcon(exePath) : null;
        }
        catch { return null; }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        _scanner.ExcludeWindow(Handle);
        _scanner.ExcludeWindow(_overlay.Handle);

        Location = new Point(_workArea.Left + (_workArea.Width - Width) / 2, _workArea.Top + 2);
        RefreshDpiAndLayout(centerCapsule: true);

        NativeMethods.RegisterHotKey(Handle, HotkeyIdMute, NativeMethods.MOD_NOREPEAT, VK_F6);
        NativeMethods.RegisterHotKey(Handle, HotkeyIdBurst, NativeMethods.MOD_NOREPEAT, VK_F7);
        NativeMethods.RegisterHotKey(Handle, HotkeyIdPause, NativeMethods.MOD_NOREPEAT, VK_F8);
        NativeMethods.RegisterHotKey(Handle, HotkeyIdF9, NativeMethods.MOD_NOREPEAT, VK_F9);
        NativeMethods.RegisterHotKey(Handle, HotkeyIdCtrlShiftQ,
            NativeMethods.MOD_CONTROL | NativeMethods.MOD_SHIFT | NativeMethods.MOD_NOREPEAT, VK_Q);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        SyncTurretWindows();
        RenderCapsuleNow(0f);
        _world.SpawnBurst(_workArea, 2, _dpiScale);
        _lastTimeSec = _clock.Elapsed.TotalSeconds;
        _frameTimer.Start();
        ShowToast(Loc.T("拖窗口边缘弯音 · 滚轮旋转发射点 · 点 ··· 展开", "Drag window edges to pitch-bend · Scroll orb to aim · Click ···"), 3.6);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        RefreshDpiAndLayout(centerCapsule: false);
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        if (IsDisposed || !IsHandleCreated) return;
        BeginInvoke(() =>
        {
            _screens = Screen.AllScreens;
            _monitorIndex = Math.Clamp(_monitorIndex, 0, Math.Max(0, _screens.Length - 1));
            _screenBounds = _screens[_monitorIndex].Bounds;
            _workArea = _screens[_monitorIndex].WorkingArea;
            _overlay.SetBounds(_screenBounds);
            RefreshDpiAndLayout(centerCapsule: true);
            _trayMonitorItem.Enabled = _screens.Length > 1;
        });
    }

    private void RefreshDpiAndLayout(bool centerCapsule)
    {
        uint dpi = IsHandleCreated ? NativeMethods.GetDpiForWindow(Handle) : 96u;
        if (dpi < 72) dpi = (uint)Math.Max(72, DeviceDpi);
        _dpiScale = Math.Clamp(dpi / 96f, 0.75f, 3.0f);
        _renderer.SetDpiScale(_dpiScale);

        float maxScale = (_workArea.Width - 16f) / CapsuleLayout.LogicalCanvasW;
        _capsuleScale = Math.Clamp(Math.Min(_dpiScale, maxScale), 0.65f, 3.0f);

        _layout = new CapsuleLayout(_capsuleScale, _expandT, _toastAlpha > 0.01f);
        _capsuleSurface.EnsureSize(_layout.TotalWidth, _layout.TotalHeight);
        Size = new Size(_layout.TotalWidth, _layout.TotalHeight);

        if (centerCapsule)
        {
            Location = new Point(
                _workArea.Left + (_workArea.Width - _layout.TotalWidth) / 2,
                _workArea.Top + (int)(2 * _capsuleScale));
        }
        else
        {
            ClampCapsuleInsideWorkArea();
        }
        _dirtyCapsule = true;
    }

    private void ClampCapsuleInsideWorkArea()
    {
        int padX = (int)_layout.CardRect.Left;
        int minX = _workArea.Left - padX + 4;
        int maxX = Math.Max(minX, _workArea.Right - (int)(_layout.CardRect.Right) - 4);
        int minY = _workArea.Top - (int)(CapsuleLayout.LogicalPad * _capsuleScale) + 2;
        int maxY = Math.Max(minY, _workArea.Bottom - (int)(_layout.HeaderRect.Bottom) - 4);
        Location = new Point(Math.Clamp(Left, minX, maxX), Math.Clamp(Top, minY, maxY));
    }

    private void OnFrameTick(object? sender, EventArgs e)
    {
        double now = _clock.Elapsed.TotalSeconds;
        float dt = (float)Math.Clamp(now - _lastTimeSec, 1.0 / 240.0, 0.05);
        _lastTimeSec = now;
        _frameCounter++;
        float animTime = (float)now;

        // Smooth 60fps spring interpolation for Dynamic Island morphology
        float spring = 1f - MathF.Exp(-14f * dt);
        float targetExpand = _drawerExpanded ? 1f : 0f;
        float nextExpand = _expandT + (targetExpand - _expandT) * spring;
        if (MathF.Abs(nextExpand - targetExpand) < 0.002f) nextExpand = targetExpand;

        float targetMode = _world.Mode == PlayMode.OpticalLaser ? 1f : 0f;
        float nextMode = _modeThumbT + (targetMode - _modeThumbT) * spring;
        if (MathF.Abs(nextMode - targetMode) < 0.002f) nextMode = targetMode;

        bool toastWanted = _toastText != null && now < _toastExpireSec;
        float targetToast = toastWanted ? 1f : 0f;
        float nextToast = _toastAlpha + (targetToast - _toastAlpha) * (1f - MathF.Exp(-12f * dt));
        if (MathF.Abs(nextToast - targetToast) < 0.004f) nextToast = targetToast;
        if (!toastWanted && nextToast <= 0.001f) _toastText = null;

        bool animating = MathF.Abs(nextExpand - _expandT) > 0.0005f
                      || MathF.Abs(nextMode - _modeThumbT) > 0.0005f
                      || MathF.Abs(nextToast - _toastAlpha) > 0.0005f;

        _expandT = nextExpand;
        _modeThumbT = nextMode;
        _toastAlpha = nextToast;

        if (animating)
        {
            _layout = new CapsuleLayout(_capsuleScale, _expandT, _toastAlpha > 0.01f);
            _dirtyCapsule = true;
        }

        // 1. Scan real desktop HWNDs + summoned glass tiles
        _trackedWindows = _scanner.ScanDesktopWindows(_screenBounds, dt, _dpiScale);

        // 2. Step physics & audio pitch-bends
        _world.Step(_workArea, _trackedWindows, _synth, dt, _dpiScale);

        // 3. Sync frosted Acrylic glass tile visuals
        _scanner.SyncTileVisuals(_trackedWindows);

        // 4. Sync interactive glass-ring emitter turrets
        SyncTurretWindows();

        // 5. Render 60fps per-pixel alpha luminous overlay
        RectangleF? capsuleExcl = _hiddenToTray
            ? null
            : new RectangleF(Left + _layout.CardRect.Left, Top + _layout.CardRect.Top, _layout.CardRect.Width, _layout.CardRect.Height);

        _overlay.PresentFrame(g =>
        {
            _renderer.RenderOverlay(g, _workArea, _trackedWindows, _world, _screenBounds.Width, animTime,
                _settings.MinimalHud, capsuleExcl, drawTurretsOnOverlay: false);
        });

        // 6. Refresh Dynamic Island (smooth waveform + spring animation)
        if (!_hiddenToTray && (_dirtyCapsule || animating || _frameCounter % 2 == 0))
        {
            RenderCapsuleNow(animTime);
        }

        if (_frameCounter % 45 == 0)
        {
            _overlay.EnsureTopMost();
            foreach (EmitterTurretForm turret in _turrets.Values)
                turret.EnsureTopMost();
            if (!_hiddenToTray && IsHandleCreated)
            {
                NativeMethods.SetWindowPos(Handle, NativeMethods.HWND_TOPMOST, 0, 0, 0, 0,
                    NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
            }
        }
    }

    private void RenderCapsuleNow(float animTime)
    {
        if (IsDisposed || !IsHandleCreated || _hiddenToTray) return;
        _dirtyCapsule = false;

        _synth.GetOutputLevels(out float ml, out float mr);
        var state = new CapsuleRenderState(
            ActiveWindowCount: _trackedWindows.Count,
            SummonedTileCount: _scanner.SummonedTileCount,
            EmitterCount: _world.Emitters.Count,
            MonitorIndex: _monitorIndex,
            MonitorCount: Math.Max(1, _screens.Length),
            Mode: _world.Mode,
            LastPreset: _settings.LastPreset,
            Scale: _world.Scale,
            RootPitchClass: _world.RootPitchClass,
            IsPaused: _world.IsPaused,
            IsMuted: _synth.IsMuted,
            AudioDeviceOpen: _synth.AudioDeviceOpen,
            IsRecording: _synth.IsRecording,
            RecordingSeconds: _synth.RecordingElapsedSeconds,
            DrawerExpanded: _drawerExpanded,
            BassFloorEnabled: _world.BassFloorEnabled,
            FrettedWindows: _world.FrettedWindows,
            MinimalHud: _settings.MinimalHud,
            LaserSweepEnabled: _world.LaserSweepEnabled,
            SpawnRatePerSec: _world.SpawnRatePerSec,
            LaserAngleDeg: _world.LaserAngleDeg,
            Gravity: _world.Gravity,
            MasterVolume: _synth.MasterVolume,
            ReverbMix: _synth.ReverbMix,
            MeterL: ml,
            MeterR: mr,
            ExpandT: _expandT,
            ModeThumbT: _modeThumbT,
            ToastAlpha: _toastAlpha,
            AnimTime: animTime,
            Hovered: _hovered,
            ToastText: _toastText);

        _capsuleSurface.RenderAndPresent(Handle, Left, Top, g => CapsuleLayout.Paint(g, _layout, state));
    }

    private void SyncTurretWindows()
    {
        var emitters = _world.Emitters;
        var activeIds = new HashSet<int>();

        for (int i = 0; i < emitters.Count; i++)
        {
            EmitterNode em = emitters[i];
            activeIds.Add(em.Id);
            PointF posF = em.GetPosition(_workArea, _dpiScale);
            var center = new Point((int)Math.Round(posF.X), (int)Math.Round(posF.Y));

            if (!_turrets.TryGetValue(em.Id, out EmitterTurretForm? turret) || turret.IsDisposed)
            {
                turret = new EmitterTurretForm(em.Id, center, _dpiScale);
                turret.MovedCenter += OnTurretMoved;
                turret.AngleScrolled += OnTurretAngleScrolled;
                turret.ClickedBurst += OnTurretClickedBurst;
                turret.RemoveRequested += OnTurretRemoveRequested;
                turret.ResetAngleRequested += OnTurretResetAngleRequested;
                turret.Show();
                _scanner.ExcludeWindow(turret.Handle);
                _turrets[em.Id] = turret;
            }

            float aimDeg = _world.Mode == PlayMode.OpticalLaser
                ? em.GetEffectiveLaserAngle(_world.LaserSweepEnabled)
                : em.AngleDeg;
            turret.UpdateVisual(center, aimDeg, _world.Mode, _world.IsPaused, i, emitters.Count, _dpiScale);
        }

        List<int>? stale = null;
        foreach (int id in _turrets.Keys)
        {
            if (!activeIds.Contains(id))
            {
                stale ??= new List<int>();
                stale.Add(id);
            }
        }
        if (stale != null)
        {
            foreach (int id in stale)
            {
                EmitterTurretForm t = _turrets[id];
                _turrets.Remove(id);
                if (!t.IsDisposed)
                {
                    if (t.IsHandleCreated) _scanner.RemoveExcludedWindow(t.Handle);
                    t.Close();
                    t.Dispose();
                }
            }
        }
    }

    private void OnTurretMoved(int id, Point center)
    {
        EmitterNode? em = _world.FindEmitter(id);
        if (em == null) return;
        em.NormX = Math.Clamp((center.X - _workArea.Left) / (float)Math.Max(1, _workArea.Width), 0.03f, 0.97f);
        em.NormY = Math.Clamp((center.Y - _workArea.Top) / (float)Math.Max(1, _workArea.Height), 0.04f, 0.92f);
    }

    private void OnTurretAngleScrolled(int id, float deltaDeg)
    {
        EmitterNode? em = _world.FindEmitter(id);
        if (em == null) return;
        em.AngleDeg = AcousticWorld.WrapAngle(em.AngleDeg + deltaDeg);
        if (id == _world.Emitters[0].Id) _settings.LaserAngleDeg = em.AngleDeg;
        _dirtyCapsule = true;
    }

    private void OnTurretClickedBurst(int id)
    {
        EmitterNode? em = _world.FindEmitter(id);
        if (em != null) _world.SpawnBurstFromEmitter(em, _workArea, 2, _dpiScale);
    }

    private void OnTurretRemoveRequested(int id)
    {
        if (_world.RemoveEmitter(id))
        {
            ShowToast(Loc.T($"发射点已移除 · {_world.Emitters.Count}/{AcousticWorld.MaxEmitters}", $"Emitter removed · {_world.Emitters.Count}/{AcousticWorld.MaxEmitters}"));
            _dirtyCapsule = true;
        }
    }

    private void OnTurretResetAngleRequested(int id)
    {
        EmitterNode? em = _world.FindEmitter(id);
        if (em != null)
        {
            em.AngleDeg = _world.Mode == PlayMode.OpticalLaser ? 54f : 28f;
            _dirtyCapsule = true;
        }
    }

    private void OnTilePluckRequested(ResonatorTileForm tile, float localNormX)
    {
        if (tile.IsDisposed || !tile.IsHandleCreated) return;
        if (_scanner.TryGetTrackedWindow(tile.Handle, out TrackedWindow? tracked) && tracked != null)
        {
            TimbreProfile prof = AcousticPitch.GetTimbreProfile(tile.Timbre);
            tracked.Timbre = prof.Kind;
            tracked.MaterialShortLabel = prof.ShortLabel;
            tracked.PrimaryColor = prof.PrimaryColor;
            tracked.SecondaryColor = prof.SecondaryColor;
            tracked.IsMuted = tile.IsTileMuted;
            tracked.LockedMidi = tile.LockedMidi;
            _world.PluckWindow(tracked, _workArea, _synth, _dpiScale, localNormX);
        }
    }

    private void SummonPreset(ArrangementPreset preset)
    {
        _settings.LastPreset = preset;
        int count = _scanner.SummonPresetTiles(preset, _workArea, _screenBounds.Width, _dpiScale);
        _world.ConfigureForPreset(preset);
        if (preset == ArrangementPreset.LaserPrism)
        {
            _world.Mode = PlayMode.OpticalLaser;
            _settings.Mode = PlayMode.OpticalLaser;
        }
        else if (preset is ArrangementPreset.MajorWaterfall or ArrangementPreset.PlasmaTowers)
        {
            _world.Mode = PlayMode.GravityMarbles;
            _settings.Mode = PlayMode.GravityMarbles;
        }
        _world.ClearBalls();
        _world.SpawnBurst(_workArea, 2, _dpiScale);
        SyncTurretWindows();
        ShowToast(Loc.T($"已召唤「{AcousticPitch.GetPresetLabel(preset)}」· {count} 扇玻璃音砖", $"Summoned {AcousticPitch.GetPresetLabel(preset)} · {count} glass tiles"));
        _dirtyCapsule = true;
    }

    private void DismissTiles()
    {
        int closed = _scanner.DismissAllTiles();
        if (closed > 0) ShowToast(Loc.T($"已回收 {closed} 扇音砖", $"Closed {closed} tiles"));
        _dirtyCapsule = true;
    }

    private void SetAppLanguage(AppLanguage lang)
    {
        Loc.SetLanguage(lang);
        _settings.Language = lang;
        _settings.Save();
        RefreshLocalizedTrayMenu();
        ShowToast(Loc.T("语言 · 简体中文", "Language · English"));
        _dirtyCapsule = true;
    }

    private void RefreshLocalizedTrayMenu()
    {
        _trayShowItem.Text = Loc.T("显示灵动岛", "Show Dynamic Island");
        _trayPauseItem.Text = _world.IsPaused ? Loc.T("继续 (F8)", "Resume (F8)") : Loc.T("暂停 (F8)", "Pause (F8)");
        _trayMuteItem.Text = _synth.IsMuted ? Loc.T("取消静音 (F6)", "Unmute (F6)") : Loc.T("静音 (F6)", "Mute (F6)");
        _trayMonitorItem.Text = Loc.T("切换显示器", "Switch Monitor");
        _traySummonItem.Text = Loc.T("召唤玻璃音砖", "Summon Glass Tiles");
        _trayDismissItem.Text = Loc.T("回收全部音砖", "Close All Tiles");
        _trayLangMenu.Text = Loc.T("语言 / Language", "Language / 语言");
        _trayLangAuto.Text = Loc.T("跟随系统 (Auto)", "Auto (System)");
        _trayLangAuto.Checked = _settings.Language == AppLanguage.Auto;
        _trayLangZh.Checked = _settings.Language == AppLanguage.ZhCn;
        _trayLangEn.Checked = _settings.Language == AppLanguage.EnUs;
        _trayExitItem.Text = Loc.T("退出 (F9)", "Exit (F9)");
        _trayIcon.Text = Loc.T("HWND-Marimba (F9 退出)", "HWND-Marimba (F9 Exit)");
    }

    private void TogglePause()
    {
        _world.IsPaused = !_world.IsPaused;
        if (_world.IsPaused) _synth.SilenceSlidesAndScheduled();
        _trayPauseItem.Text = _world.IsPaused ? Loc.T("继续 (F8)", "Resume (F8)") : Loc.T("暂停 (F8)", "Pause (F8)");
        ShowToast(_world.IsPaused ? Loc.T("已暂停", "Paused") : Loc.T("继续演奏", "Resumed"));
        _dirtyCapsule = true;
    }

    private void ToggleMute()
    {
        _synth.IsMuted = !_synth.IsMuted;
        _trayMuteItem.Text = _synth.IsMuted ? Loc.T("取消静音 (F6)", "Unmute (F6)") : Loc.T("静音 (F6)", "Mute (F6)");
        ShowToast(_synth.IsMuted ? Loc.T("已静音", "Muted") : Loc.T("声音已开启", "Audio On"));
        _dirtyCapsule = true;
    }

    private void CycleScale()
    {
        ScaleKind next = (ScaleKind)(((int)_world.Scale + 1) % 7);
        _world.Scale = next;
        _scanner.Scale = next;
        _settings.Scale = next;
        ShowToast($"{AcousticPitch.GetRootName(_world.RootPitchClass)} {AcousticPitch.GetScaleLabel(next)}");
        _dirtyCapsule = true;
    }

    private void CycleRoot()
    {
        int[] roots = AcousticPitch.SelectableRoots;
        int idx = Array.IndexOf(roots, _world.RootPitchClass);
        int next = roots[(idx + 1) % roots.Length];
        _world.RootPitchClass = next;
        _scanner.RootPitchClass = next;
        _settings.RootPitchClass = next;
        ShowToast($"{Loc.T("根音", "Root")} {AcousticPitch.GetRootName(next)}");
        _dirtyCapsule = true;
    }

    private void CycleMonitor()
    {
        _screens = Screen.AllScreens;
        if (_screens.Length <= 1) return;
        _monitorIndex = (_monitorIndex + 1) % _screens.Length;
        _settings.MonitorIndex = _monitorIndex;
        _screenBounds = _screens[_monitorIndex].Bounds;
        _workArea = _screens[_monitorIndex].WorkingArea;
        _overlay.SetBounds(_screenBounds);
        RefreshDpiAndLayout(centerCapsule: true);
        ShowToast($"{Loc.T("显示器", "Display")} {_monitorIndex + 1} / {_screens.Length}");
    }

    private void ToggleRecording()
    {
        if (_synth.IsRecording)
        {
            string? saved = _synth.StopRecording();
            ShowToast(saved != null ? $"{Loc.T("已保存", "Saved")} · {Path.GetFileName(saved)}" : Loc.T("录制失败", "Recording failed"), 3.6);
        }
        else
        {
            string baseDir = File.Exists(Path.Combine(Environment.CurrentDirectory, "run.cmd"))
                ? Environment.CurrentDirectory
                : AppContext.BaseDirectory;
            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            string file = Path.Combine(baseDir, "recordings", $"marimba_{stamp}.wav");
            if (!_synth.StartRecording(file))
            {
                // Fallback if single-file .exe sits in a read-only folder (e.g. Program Files)
                string musicFallback = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
                    "HwndMarimba", "recordings", $"marimba_{stamp}.wav");
                if (_synth.StartRecording(musicFallback))
                    ShowToast(Loc.T("正在录制 44.1kHz 立体声 WAV", "Recording 44.1 kHz stereo WAV"));
                else
                    ShowToast(Loc.T("无法启动录制", "Could not start recording"));
            }
            else
            {
                ShowToast(Loc.T("正在录制 44.1kHz 立体声 WAV", "Recording 44.1 kHz stereo WAV"));
            }
        }
        _dirtyCapsule = true;
    }

    private void HideToTray()
    {
        _hiddenToTray = true;
        _drawerExpanded = false;
        Hide();
        _trayIcon.ShowBalloonTip(1800, "HWND-Marimba", Loc.T("已隐藏至托盘，双击图标恢复，F9 退出。", "Minimized to tray. Double-click to restore, F9 to exit."), ToolTipIcon.None);
    }

    public void RestoreAndCenterCapsule()
    {
        _hiddenToTray = false;
        if (!Visible) Show();
        RefreshDpiAndLayout(centerCapsule: true);
        RenderCapsuleNow((float)_clock.Elapsed.TotalSeconds);
        NativeMethods.SetWindowPos(Handle, NativeMethods.HWND_TOPMOST, 0, 0, 0, 0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
    }

    private void ShowToast(string text, double durationSec = 2.2)
    {
        _toastText = text;
        _toastExpireSec = _clock.Elapsed.TotalSeconds + durationSec;
        _layout = new CapsuleLayout(_capsuleScale, _expandT, true);
        _dirtyCapsule = true;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;

        PointF pt = e.Location;
        CapsuleControlId hit = _layout.HitTest(pt);

        switch (hit)
        {
            case CapsuleControlId.PauseWave: TogglePause(); return;
            case CapsuleControlId.Summon: SummonPreset(_settings.LastPreset); return;
            case CapsuleControlId.ModeMarbles:
                if (_world.Mode != PlayMode.GravityMarbles)
                {
                    _world.Mode = PlayMode.GravityMarbles;
                    _settings.Mode = PlayMode.GravityMarbles;
                    _world.SpawnBurst(_workArea, 2, _dpiScale);
                    _dirtyCapsule = true;
                }
                return;
            case CapsuleControlId.ModeLaser:
                if (_world.Mode != PlayMode.OpticalLaser)
                {
                    _world.Mode = PlayMode.OpticalLaser;
                    _settings.Mode = PlayMode.OpticalLaser;
                    _world.SpawnBurst(_workArea, 1, _dpiScale);
                    _dirtyCapsule = true;
                }
                return;
            case CapsuleControlId.ScaleBar:
            case CapsuleControlId.ScaleDrawer: CycleScale(); return;
            case CapsuleControlId.Root: CycleRoot(); return;
            case CapsuleControlId.More:
                _drawerExpanded = !_drawerExpanded;
                _dirtyCapsule = true;
                return;
            case CapsuleControlId.Exit: Close(); return;
            case CapsuleControlId.Preset0: SummonPreset(ArrangementPreset.MajorWaterfall); return;
            case CapsuleControlId.Preset1: SummonPreset(ArrangementPreset.PentatonicChime); return;
            case CapsuleControlId.Preset2: SummonPreset(ArrangementPreset.PlasmaTowers); return;
            case CapsuleControlId.Preset3: SummonPreset(ArrangementPreset.LaserPrism); return;
            case CapsuleControlId.FretMode:
                _world.FrettedWindows = !_world.FrettedWindows;
                _settings.FrettedWindows = _world.FrettedWindows;
                ShowToast(_world.FrettedWindows ? Loc.T("顶边琴键 · 左低右高", "Fretted Top · Low to High") : Loc.T("单音琴砖 · 整窗一音", "Single Note · Whole Window"));
                _dirtyCapsule = true;
                return;
            case CapsuleControlId.BassFloor:
                _world.BassFloorEnabled = !_world.BassFloorEnabled;
                _settings.BassFloorEnabled = _world.BassFloorEnabled;
                _dirtyCapsule = true;
                return;
            case CapsuleControlId.AddTile:
            {
                int[] notes = [76, 74, 72, 69, 67, 64];
                int midi = notes[_scanner.SummonedTileCount % notes.Length];
                TimbreKind timbre = (TimbreKind)(_scanner.SummonedTileCount % 6);
                _scanner.SpawnSingleTile(_workArea, _screenBounds.Width, _dpiScale, midi, timbre);
                ShowToast(Loc.T($"共 {_scanner.SummonedTileCount} 扇玻璃音砖", $"{_scanner.SummonedTileCount} glass tiles active"));
                _dirtyCapsule = true;
                return;
            }
            case CapsuleControlId.Dismiss: DismissTiles(); return;
            case CapsuleControlId.AddEmitter:
            {
                float nx = 0.25f + (_world.Emitters.Count * 0.22f) % 0.6f;
                if (_world.AddEmitter(nx, 0.14f, nx > 0.5f ? 132f : 48f, 210f) != null)
                {
                    SyncTurretWindows();
                    ShowToast(Loc.T($"发射点 {_world.Emitters.Count}/{AcousticWorld.MaxEmitters} · 右键可移除", $"Emitter {_world.Emitters.Count}/{AcousticWorld.MaxEmitters} · Right-click to remove"));
                }
                _dirtyCapsule = true;
                return;
            }
            case CapsuleControlId.ClearOrSweep:
                if (_world.Mode == PlayMode.OpticalLaser)
                {
                    _world.LaserSweepEnabled = !_world.LaserSweepEnabled;
                    _settings.LaserSweepEnabled = _world.LaserSweepEnabled;
                }
                else
                {
                    _world.ClearBalls();
                }
                _dirtyCapsule = true;
                return;
            case CapsuleControlId.Record: ToggleRecording(); return;
            case CapsuleControlId.Tray: HideToTray(); return;
            case CapsuleControlId.SliderVolume:
            case CapsuleControlId.SliderReverb:
            case CapsuleControlId.SliderPrimary:
                _draggingSlider = hit;
                Capture = true;
                ApplySlider(hit, pt.X);
                return;
        }

        if (_layout.CardRect.Contains(pt))
        {
            _draggingWindow = true;
            Capture = true;
            _dragStartScreen = Cursor.Position;
            _formStartPos = Location;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_draggingSlider != CapsuleControlId.None)
        {
            ApplySlider(_draggingSlider, e.X);
            return;
        }
        if (_draggingWindow)
        {
            Point cur = Cursor.Position;
            Location = new Point(_formStartPos.X + (cur.X - _dragStartScreen.X), _formStartPos.Y + (cur.Y - _dragStartScreen.Y));
            ClampCapsuleInsideWorkArea();
            RenderCapsuleNow((float)_clock.Elapsed.TotalSeconds);
            return;
        }

        CapsuleControlId hover = _layout.HitTest(e.Location);
        if (hover != _hovered)
        {
            _hovered = hover;
            Cursor = hover != CapsuleControlId.None ? Cursors.Hand : Cursors.Default;
            _dirtyCapsule = true;
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _draggingWindow = false;
        _draggingSlider = CapsuleControlId.None;
        Capture = false;
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hovered != CapsuleControlId.None && _draggingSlider == CapsuleControlId.None)
        {
            _hovered = CapsuleControlId.None;
            _dirtyCapsule = true;
        }
    }

    private void ApplySlider(CapsuleControlId slider, float mouseX)
    {
        RectangleF r = _layout.GetRect(slider);
        float t = Math.Clamp((mouseX - r.Left) / Math.Max(1f, r.Width), 0f, 1f);

        switch (slider)
        {
            case CapsuleControlId.SliderVolume:
                _synth.IsMuted = t <= 0.01f;
                _synth.MasterVolume = t;
                _settings.MasterVolume = t;
                break;
            case CapsuleControlId.SliderReverb:
                _synth.ReverbMix = t * 0.75f;
                _settings.ReverbMix = _synth.ReverbMix;
                break;
            case CapsuleControlId.SliderPrimary:
                if (_world.Mode == PlayMode.OpticalLaser)
                {
                    _world.LaserAngleDeg = 10f + t * 160f;
                    _settings.LaserAngleDeg = _world.LaserAngleDeg;
                }
                else
                {
                    _world.SpawnRatePerSec = 0.3f + t * 4.7f;
                    _settings.SpawnRatePerSec = _world.SpawnRatePerSec;
                }
                break;
        }
        _dirtyCapsule = true;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == NativeMethods.WM_HOTKEY)
        {
            switch (m.WParam.ToInt32())
            {
                case HotkeyIdMute: ToggleMute(); return;
                case HotkeyIdBurst: _world.SpawnBurst(_workArea, 2, _dpiScale); return;
                case HotkeyIdPause: TogglePause(); return;
                case HotkeyIdF9:
                case HotkeyIdCtrlShiftQ:
                    Close();
                    return;
            }
        }
        else if (_activateMsgId != 0 && m.Msg == (int)_activateMsgId)
        {
            RestoreAndCenterCapsule();
            return;
        }
        base.WndProc(ref m);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _frameTimer.Stop();
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;

        if (IsHandleCreated)
        {
            NativeMethods.UnregisterHotKey(Handle, HotkeyIdMute);
            NativeMethods.UnregisterHotKey(Handle, HotkeyIdBurst);
            NativeMethods.UnregisterHotKey(Handle, HotkeyIdPause);
            NativeMethods.UnregisterHotKey(Handle, HotkeyIdF9);
            NativeMethods.UnregisterHotKey(Handle, HotkeyIdCtrlShiftQ);
        }

        _settings.Save();

        foreach (EmitterTurretForm turret in _turrets.Values.ToList())
        {
            if (!turret.IsDisposed) { turret.Close(); turret.Dispose(); }
        }
        _turrets.Clear();

        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        _trayMenu.Dispose();

        _scanner.Dispose();
        _overlay.Dispose();
        _capsuleSurface.Dispose();
        _synth.Dispose();
        _renderer.Dispose();

        base.OnFormClosing(e);
    }
}
