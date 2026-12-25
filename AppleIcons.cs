using System.Drawing.Drawing2D;

namespace HwndMarimba;

/// <summary>
/// SF-Symbols-inspired monoline vector icon kit & Windows 11 optical typography helpers.
/// Zero emoji font fallbacks; razor-sharp at every DPI scale.
/// </summary>
public static class AppleIcons
{
    public static Font CreateDisplayFont(float sizePx, bool light = false, bool semibold = false)
    {
        string family = light
            ? "Segoe UI Variable Display Light"
            : semibold
                ? "Segoe UI Variable Display Semib"
                : "Segoe UI Variable Display";
        return new Font(family, Math.Max(6f, sizePx), FontStyle.Regular, GraphicsUnit.Pixel);
    }

    public static Font CreateUiFont(float sizePx, bool semibold = false)
    {
        if (Loc.IsEnglish)
            return CreateLatinFont(sizePx, semibold);
        // Microsoft YaHei UI renders both crisp CJK and clean geometric Latin in GDI+
        return new Font("Microsoft YaHei UI", Math.Max(6f, sizePx), semibold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
    }

    public static Font CreateLatinFont(float sizePx, bool semibold = false)
    {
        string family = semibold ? "Segoe UI Variable Text Semibold" : "Segoe UI Variable Text";
        return new Font(family, Math.Max(6f, sizePx), FontStyle.Regular, GraphicsUnit.Pixel);
    }

    private static Pen MakeStroke(Color color, float width) =>
        new(color, Math.Max(1f, width)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };

    public static void DrawLivingWaveform(Graphics g, RectangleF r, float levelL, float levelR, float time, Color color, bool paused, bool hovered)
    {
        float cx = r.Left + r.Width * 0.5f;
        float cy = r.Top + r.Height * 0.5f;

        if (paused)
        {
            float sz = Math.Min(r.Width, r.Height) * 0.34f;
            PointF[] tri =
            [
                new(cx - sz * 0.55f, cy - sz),
                new(cx - sz * 0.55f, cy + sz),
                new(cx + sz * 0.95f, cy)
            ];
            using var b = new SolidBrush(color);
            g.FillPolygon(b, tri);
            return;
        }

        if (hovered)
        {
            float bw = Math.Max(2f, r.Width * 0.14f);
            float bh = r.Height * 0.58f;
            float gap = bw * 1.15f;
            using var b = new SolidBrush(color);
            using var p1 = SceneRenderer.CreateRoundedRect(new RectangleF(cx - gap * 0.5f - bw, cy - bh * 0.5f, bw, bh), bw * 0.5f);
            using var p2 = SceneRenderer.CreateRoundedRect(new RectangleF(cx + gap * 0.5f, cy - bh * 0.5f, bw, bh), bw * 0.5f);
            g.FillPath(b, p1);
            g.FillPath(b, p2);
            return;
        }

        float energy = Math.Clamp((levelL + levelR) * 0.9f, 0f, 1f);
        float barW = Math.Max(1.8f, r.Width * 0.11f);
        float spacing = r.Width * 0.23f;
        float maxH = r.Height * 0.72f;
        float[] weights = [0.55f, 1.0f, 0.80f, 0.45f];
        float[] phases = [0.0f, 1.3f, 2.5f, 3.9f];

        using var brush = new SolidBrush(color);
        for (int i = 0; i < 4; i++)
        {
            float idle = 0.24f + 0.12f * (0.5f + 0.5f * MathF.Sin(time * 2.6f + phases[i]));
            float live = energy * weights[i] * (0.58f + 0.42f * MathF.Sin(time * 11.5f + phases[i] * 2f));
            float h = Math.Clamp(idle + live, 0.18f, 1.0f) * maxH;
            float x = cx + (i - 1.5f) * spacing - barW * 0.5f;
            using var pill = SceneRenderer.CreateRoundedRect(new RectangleF(x, cy - h * 0.5f, barW, h), barW * 0.5f);
            g.FillPath(brush, pill);
        }
    }

    public static void DrawStageTiles(Graphics g, RectangleF r, Color color, float s)
    {
        float x0 = r.Left + r.Width * 0.12f;
        float y0 = r.Top + r.Height * 0.22f;
        float w = r.Width * 0.76f;
        float h = r.Height * 0.56f;
        using var pen = MakeStroke(color, 1.65f * s);
        g.DrawLine(pen, x0, y0, x0 + w * 0.46f, y0);
        g.DrawLine(pen, x0 + w * 0.18f, y0 + h * 0.5f, x0 + w * 0.78f, y0 + h * 0.5f);
        g.DrawLine(pen, x0 + w * 0.36f, y0 + h, x0 + w, y0 + h);
    }

    public static void DrawPearlMode(Graphics g, RectangleF r, Color color, float s)
    {
        float cx = r.Left + r.Width * 0.5f;
        float cy = r.Top + r.Height * 0.5f;
        float rad = Math.Min(r.Width, r.Height) * 0.25f;
        using var b = new SolidBrush(color);
        g.FillEllipse(b, cx - rad, cy - rad, rad * 2f, rad * 2f);
        float ringR = rad * 1.95f;
        using var pen = MakeStroke(Color.FromArgb((int)(color.A * 0.55f), color), 1.15f * s);
        g.DrawEllipse(pen, cx - ringR, cy - ringR, ringR * 2f, ringR * 2f);
    }

    public static void DrawPrismMode(Graphics g, RectangleF r, Color color, float s)
    {
        using var pen = MakeStroke(color, 1.45f * s);
        g.DrawLine(pen, r.Left + r.Width * 0.14f, r.Top + r.Height * 0.24f, r.Left + r.Width * 0.50f, r.Top + r.Height * 0.74f);
        g.DrawLine(pen, r.Left + r.Width * 0.50f, r.Top + r.Height * 0.74f, r.Left + r.Width * 0.86f, r.Top + r.Height * 0.28f);
        using var basePen = MakeStroke(Color.FromArgb((int)(color.A * 0.55f), color), 1.2f * s);
        g.DrawLine(basePen, r.Left + r.Width * 0.26f, r.Top + r.Height * 0.82f, r.Left + r.Width * 0.74f, r.Top + r.Height * 0.82f);
    }

    public static void DrawSlidersOrChevron(Graphics g, RectangleF r, Color color, float s, bool expanded)
    {
        float cx = r.Left + r.Width * 0.5f;
        float cy = r.Top + r.Height * 0.5f;
        if (expanded)
        {
            using var pen = MakeStroke(color, 1.65f * s);
            float dx = r.Width * 0.26f;
            float dy = r.Height * 0.14f;
            g.DrawLine(pen, cx - dx, cy + dy, cx, cy - dy);
            g.DrawLine(pen, cx, cy - dy, cx + dx, cy + dy);
            return;
        }
        float d = Math.Max(2.2f, 2.5f * s);
        float gap = 4.6f * s;
        using var b = new SolidBrush(color);
        g.FillEllipse(b, cx - gap - d * 0.5f, cy - d * 0.5f, d, d);
        g.FillEllipse(b, cx - d * 0.5f, cy - d * 0.5f, d, d);
        g.FillEllipse(b, cx + gap - d * 0.5f, cy - d * 0.5f, d, d);
    }

    public static void DrawClose(Graphics g, RectangleF r, Color color, float s)
    {
        float cx = r.Left + r.Width * 0.5f;
        float cy = r.Top + r.Height * 0.5f;
        float d = Math.Min(r.Width, r.Height) * 0.26f;
        using var pen = MakeStroke(color, 1.55f * s);
        g.DrawLine(pen, cx - d, cy - d, cx + d, cy + d);
        g.DrawLine(pen, cx + d, cy - d, cx - d, cy + d);
    }

    public static void DrawSpeaker(Graphics g, RectangleF r, Color color, float s, bool muted)
    {
        float x = r.Left, y = r.Top, w = r.Width, h = r.Height;
        PointF[] cone =
        [
            new(x + w * 0.14f, y + h * 0.38f),
            new(x + w * 0.34f, y + h * 0.38f),
            new(x + w * 0.56f, y + h * 0.18f),
            new(x + w * 0.56f, y + h * 0.82f),
            new(x + w * 0.34f, y + h * 0.62f),
            new(x + w * 0.14f, y + h * 0.62f)
        ];
        using var fill = new SolidBrush(color);
        g.FillPolygon(fill, cone);

        using var pen = MakeStroke(color, 1.4f * s);
        if (muted)
        {
            g.DrawLine(pen, x + w * 0.68f, y + h * 0.36f, x + w * 0.90f, y + h * 0.64f);
            g.DrawLine(pen, x + w * 0.90f, y + h * 0.36f, x + w * 0.68f, y + h * 0.64f);
        }
        else
        {
            g.DrawArc(pen, x + w * 0.44f, y + h * 0.28f, w * 0.30f, h * 0.44f, -52f, 104f);
            g.DrawArc(pen, x + w * 0.48f, y + h * 0.14f, w * 0.44f, h * 0.72f, -52f, 104f);
        }
    }

    public static void DrawReverb(Graphics g, RectangleF r, Color color, float s)
    {
        float cx = r.Left + r.Width * 0.5f;
        float cy = r.Top + r.Height * 0.5f;
        float rad = Math.Min(r.Width, r.Height) * 0.16f;
        using var pen = MakeStroke(color, 1.3f * s);
        g.DrawEllipse(pen, cx - rad, cy - rad, rad * 2f, rad * 2f);
        g.DrawEllipse(pen, cx - rad * 2.1f, cy - rad * 2.1f, rad * 4.2f, rad * 4.2f);
        using var pen2 = MakeStroke(Color.FromArgb((int)(color.A * 0.45f), color), 1.0f * s);
        g.DrawEllipse(pen2, cx - rad * 3.1f, cy - rad * 3.1f, rad * 6.2f, rad * 6.2f);
    }

    public static void DrawTempo(Graphics g, RectangleF r, Color color)
    {
        float cx = r.Left + r.Width * 0.5f;
        using var b = new SolidBrush(color);
        float d1 = 2.6f, d2 = 3.8f, d3 = 5.2f;
        float scale = Math.Min(r.Width, r.Height) / 14f;
        g.FillEllipse(b, cx - d1 * scale * 0.5f, r.Top + r.Height * 0.14f, d1 * scale, d1 * scale);
        g.FillEllipse(b, cx - d2 * scale * 0.5f, r.Top + r.Height * 0.42f, d2 * scale, d2 * scale);
        g.FillEllipse(b, cx - d3 * scale * 0.5f, r.Top + r.Height * 0.70f, d3 * scale, d3 * scale);
    }

    public static void DrawLock(Graphics g, RectangleF r, Color color, float s, bool locked)
    {
        float cx = r.Left + r.Width * 0.5f;
        float bw = r.Width * 0.62f;
        float bh = r.Height * 0.44f;
        float bx = cx - bw * 0.5f;
        float by = r.Top + r.Height * 0.46f;
        using var body = SceneRenderer.CreateRoundedRect(new RectangleF(bx, by, bw, bh), 2.2f * s);
        using var pen = MakeStroke(color, 1.35f * s);
        if (locked)
        {
            using var fill = new SolidBrush(color);
            g.FillPath(fill, body);
        }
        else
        {
            g.DrawPath(pen, body);
        }
        float sw = bw * 0.58f;
        float sh = r.Height * 0.34f;
        float sx = cx - sw * 0.5f;
        float sy = by - sh * 0.75f;
        g.DrawArc(pen, sx, sy, sw, sh, locked ? 180f : 205f, locked ? 180f : 130f);
        g.DrawLine(pen, sx, sy + sh * 0.5f, sx, by);
        if (locked)
            g.DrawLine(pen, sx + sw, sy + sh * 0.5f, sx + sw, by);
    }

    public static void DrawPresetGlyph(Graphics g, RectangleF r, ArrangementPreset preset, Color color, float s)
    {
        float x = r.Left, y = r.Top, w = r.Width, h = r.Height;
        using var pen = MakeStroke(color, 1.6f * s);
        switch (preset)
        {
            case ArrangementPreset.MajorWaterfall:
                g.DrawLine(pen, x + w * 0.12f, y + h * 0.22f, x + w * 0.46f, y + h * 0.22f);
                g.DrawLine(pen, x + w * 0.30f, y + h * 0.52f, x + w * 0.72f, y + h * 0.52f);
                g.DrawLine(pen, x + w * 0.44f, y + h * 0.82f, x + w * 0.90f, y + h * 0.82f);
                break;
            case ArrangementPreset.PentatonicChime:
                g.DrawLine(pen, x + w * 0.10f, y + h * 0.30f, x + w * 0.36f, y + h * 0.30f);
                g.DrawLine(pen, x + w * 0.62f, y + h * 0.30f, x + w * 0.90f, y + h * 0.30f);
                g.DrawLine(pen, x + w * 0.34f, y + h * 0.70f, x + w * 0.68f, y + h * 0.70f);
                break;
            case ArrangementPreset.PlasmaTowers:
                g.DrawLine(pen, x + w * 0.34f, y + h * 0.16f, x + w * 0.34f, y + h * 0.84f);
                g.DrawLine(pen, x + w * 0.66f, y + h * 0.16f, x + w * 0.66f, y + h * 0.84f);
                using (var dot = new SolidBrush(color))
                    g.FillEllipse(dot, x + w * 0.50f - 2.1f * s, y + h * 0.50f - 2.1f * s, 4.2f * s, 4.2f * s);
                break;
            case ArrangementPreset.LaserPrism:
                g.DrawLine(pen, x + w * 0.16f, y + h * 0.24f, x + w * 0.50f, y + h * 0.78f);
                g.DrawLine(pen, x + w * 0.50f, y + h * 0.78f, x + w * 0.84f, y + h * 0.24f);
                g.DrawLine(pen, x + w * 0.16f, y + h * 0.78f, x + w * 0.84f, y + h * 0.78f);
                break;
        }
    }
}
