using Keen.VRage.Library.Mathematics;
using Keen.VRage.Render.Contracts;
using Keen.VRage.UI.Shared;

namespace SE2Touchscreen.Game;

/// <summary>Skin decoration drawn in code (no texture assets needed): bubbles, logos, stripes, frames.</summary>
internal static partial class Hooks
{
    private static ColorSRGB Hex(uint rgb, float a = 1f) => C((int)((rgb >> 16) & 0xff), (int)((rgb >> 8) & 0xff), (int)(rgb & 0xff), a);

    /// <summary>A skin's colours, converted once per skin. Deconstructs to the ten every screen uses
    /// (Bg, Panel, Line, Text, Muted, Accent, Good, Warn, Bad, Hover = Good).</summary>
    private sealed record Palette(ColorSRGB Bg, ColorSRGB Panel, ColorSRGB Line, ColorSRGB Text, ColorSRGB Muted, ColorSRGB Accent,
                                  ColorSRGB Good, ColorSRGB Warn, ColorSRGB Bad, ColorSRGB BtnOn, ColorSRGB BtnOff, ColorSRGB TabActive,
                                  ColorSRGB Strip, ColorSRGB Running)
    {
        /// <summary>The LcdGamma these colours were made with.</summary>
        public float Gamma { get; init; }
        public void Deconstruct(out ColorSRGB bg, out ColorSRGB panel, out ColorSRGB line, out ColorSRGB text, out ColorSRGB muted,
                                out ColorSRGB accent, out ColorSRGB good, out ColorSRGB warn, out ColorSRGB bad, out ColorSRGB hover)
            => (bg, panel, line, text, muted, accent, good, warn, bad, hover) = (Bg, Panel, Line, Text, Muted, Accent, Good, Warn, Bad, Good);
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Skin, Palette> Palettes = new();

    /// <summary>A scroll bar: the track, and a thumb sized by how much is shown (shown of total, at least minThumb)
    /// placed at pos (0 = top .. 1 = bottom).</summary>
    private static void DrawScrollBar(IDrawBatch batch, float x, float y, float w, float h, float shown, float total, float pos,
                                      float minThumb, ColorSRGB track, ColorSRGB thumb)
    {
        float th = Math.Max(h * shown / Math.Max(total, 1e-3f), minThumb);
        Fill(batch, x, y, w, h, track);
        Fill(batch, x, y + (h - th) * Math.Clamp(pos, 0, 1), w, th, thumb);
    }

    private static Palette PaletteOf(Skin sk)
    {
        // colours depend on LcdGamma (touchscreen.json, reloaded live): a palette made with another gamma is made again
        float gamma = Tuning.Current.LcdGamma;
        if (Palettes.TryGetValue(sk, out var p) && p.Gamma == gamma) return p;
        p = new Palette(Hex(sk.Bg), Hex(sk.Panel), Hex(sk.Line), Hex(sk.Text), Hex(sk.Muted), Hex(sk.Accent), Hex(sk.Good), Hex(sk.Warn),
            Hex(sk.Bad), Hex(sk.BtnOn), Hex(sk.BtnOff), Hex(sk.TabActive), Hex(sk.Strip), Hex(sk.Running)) { Gamma = gamma };
        Palettes.AddOrUpdate(sk, p);
        return p;
    }

    /// <summary>Filled polygon (render-target pixels).</summary>
    private static void Poly(IDrawBatch batch, ColorSRGB color, params Vector2[] pts)
    {
        if (_cullY1 > _cullY0)
        {
            float lo = float.MaxValue, hi = float.MinValue;
            foreach (var p in pts) { lo = Math.Min(lo, p.Y); hi = Math.Max(hi, p.Y); }
            if (Culled(lo, hi - lo)) return;
        }
        Span<QuadraticBezier2> span = stackalloc QuadraticBezier2[pts.Length];
        var off = new Vector2(_ox, _oy);
        for (int i = 0; i < pts.Length; i++) span[i] = new QuadraticBezier2(pts[i] + off, pts[(i + 1) % pts.Length] + off);
        batch.DrawFill(span, color, null, ignoreBounds: true);
    }

    /// <summary>Circle outline from 8 quadratic arcs.</summary>
    private static void Ring(IDrawBatch batch, float cx, float cy, float r, ColorSRGB color, float width)
    {
        if (Culled(cy - r - width, 2 * (r + width))) return;
        Span<QuadraticBezier2> span = stackalloc QuadraticBezier2[8];
        float k = r / MathF.Cos(MathF.PI / 8);   // control point distance for a 45-degree arc
        cx += _ox; cy += _oy;
        for (int i = 0; i < 8; i++)
        {
            float a0 = i * MathF.PI / 4, a1 = (i + 1) * MathF.PI / 4, am = (a0 + a1) / 2;
            span[i] = new QuadraticBezier2(new Vector2(cx + r * MathF.Cos(a0), cy + r * MathF.Sin(a0)),
                                           new Vector2(cx + r * MathF.Cos(a1), cy + r * MathF.Sin(a1)),
                                           new Vector2(cx + k * MathF.Cos(am), cy + k * MathF.Sin(am)));
        }
        batch.DrawPath(span, color, width, ignoreBounds: true);
    }

    // fixed bubble field (x, y in 0..1, radius as a fraction of the screen's short side)
    private static readonly (float X, float Y, float R)[] Bubbles =
    {
        (0.04f, 0.18f, 0.035f), (0.09f, 0.31f, 0.018f), (0.03f, 0.52f, 0.05f), (0.08f, 0.66f, 0.022f), (0.05f, 0.86f, 0.03f),
        (0.95f, 0.12f, 0.03f), (0.92f, 0.27f, 0.045f), (0.97f, 0.45f, 0.02f), (0.93f, 0.61f, 0.035f), (0.96f, 0.80f, 0.026f),
        (0.30f, 0.05f, 0.02f), (0.70f, 0.04f, 0.028f), (0.83f, 0.95f, 0.02f), (0.16f, 0.95f, 0.025f),
    };

    private static void BubbleField(IDrawBatch batch, Skin sk, float W, float H)
    {
        float s = Math.Min(W, H);
        foreach (var b in Bubbles)
        {
            float r = b.R * s * (W > H ? 1.4f : 1f);
            Ring(batch, b.X * W, b.Y * H, r, Hex(sk.Accent, 0.22f), Math.Max(1.5f, r * 0.12f));
            Fill(batch, b.X * W - r * 0.45f, b.Y * H - r * 0.55f, r * 0.22f, r * 0.22f, Hex(0xffffff, 0.25f));   // glint
        }
    }

    /// <summary>The Eros chevron logo (roof + chevron band) in a box of width w, top-left (x, y).</summary>
    private static void ErosLogo(IDrawBatch batch, float x, float y, float w, ColorSRGB color)
    {
        Vector2 P(float u, float v) => new(x + u * w, y + v * w);
        Poly(batch, color, P(0.5f, 0f), P(1f, 0.40f), P(0.5f, 0.28f), P(0f, 0.40f));
        Poly(batch, color, P(0.10f, 0.47f), P(0.5f, 0.36f), P(0.90f, 0.47f), P(0.90f, 0.56f), P(0.5f, 0.45f), P(0.10f, 0.56f));
    }

    /// <summary>Barcode decoration: a few bars in a rectangle.</summary>
    private static void Barcode(IDrawBatch batch, float x, float y, float w, float h, ColorSRGB color)
    {
        ReadOnlySpan<float> bars = stackalloc float[] { 0.00f, 0.08f, 0.13f, 0.24f, 0.30f, 0.41f, 0.52f, 0.58f, 0.70f, 0.77f, 0.88f, 0.95f };
        ReadOnlySpan<float> widths = stackalloc float[] { 0.04f, 0.02f, 0.06f, 0.02f, 0.05f, 0.03f, 0.02f, 0.07f, 0.03f, 0.05f, 0.02f, 0.04f };
        for (int i = 0; i < bars.Length; i++) Fill(batch, x + bars[i] * w, y, Math.Max(1, widths[i] * w), h, color);
    }

    /// <summary>Background decoration behind the panel (drawn after the background fill).</summary>
    private static void DecorBackground(IDrawBatch batch, Font font, Skin sk, float W, float H, float headerH)
    {
        switch (sk.Decor)
        {
            case Decor.Plain:
                Fill(batch, 0, 0, W, Math.Max(3, H * 0.012f), Hex(sk.Accent));
                break;
            case Decor.Eros:
                BubbleField(batch, sk, W, H);
                Fill(batch, 0, 0, W, Math.Max(3, H * 0.008f), Hex(sk.Warn));
                break;
            case Decor.Belter:
            {
                // hazard stripes across the header's right end
                float sh = headerH * 0.34f, x0 = W * 0.62f, top = headerH * 0.70f;
                int n = 9;
                float step = (W * 0.35f) / n;
                for (int i = 0; i < n; i++)
                {
                    float x = x0 + i * step;
                    Poly(batch, i % 2 == 0 ? Hex(sk.Accent, 0.9f) : Hex(sk.Bg),
                         new Vector2(x, top + sh), new Vector2(x + step * 0.5f, top), new Vector2(x + step * 1.5f, top), new Vector2(x + step, top + sh));
                }
                Fill(batch, 0, 0, W, Math.Max(3, H * 0.006f), Hex(sk.Accent));
                break;
            }
        }
    }

    /// <summary>Logo in front of the header title; returns the x where the title starts.</summary>
    private static float DecorLogo(IDrawBatch batch, Skin sk, float W, float H, float headerH)
    {
        if (sk.Decor != Decor.Eros) return W * 0.03f;
        float lw = headerH * 0.95f;
        ErosLogo(batch, W * 0.03f, headerH * 0.12f, lw, Hex(0xffffff));
        return W * 0.03f + lw * 1.15f;
    }

    /// <summary>Frame and footer drawn last (over the content, under the cursor).</summary>
    private static void DecorFrame(IDrawBatch batch, Font font, Skin sk, float W, float H)
    {
        float s = Math.Min(W, H);
        switch (sk.Decor)
        {
            case Decor.Belter:
            {
                // corner brackets
                float L = s * 0.08f, t = Math.Max(2, s * 0.008f), m = s * 0.015f;
                var c = Hex(sk.Accent);
                foreach (var (cx, cy, dx, dy) in new[] { (m, m, 1, 1), (W - m, m, -1, 1), (m, H - m, 1, -1), (W - m, H - m, -1, -1) })
                {
                    Fill(batch, dx > 0 ? cx : cx - L, dy > 0 ? cy : cy - t, L, t, c);
                    Fill(batch, dx > 0 ? cx : cx - t, dy > 0 ? cy : cy - L, t, L, c);
                }
                Text(batch, font, "OYE BELTALOWDA // TERMINAL", W - s * 0.05f - W * 0.3f, H - s * 0.045f, s * 0.026f, Hex(sk.Muted), false, W * 0.3f);
                break;
            }
            case Decor.Eros:
                Text(batch, font, "EROS STATION // SYSTEM AUTOMAT", W * 0.03f, H - s * 0.045f, s * 0.026f, Hex(sk.Muted), false, W * 0.45f);
                Barcode(batch, W * 0.62f, H - s * 0.045f, W * 0.16f, s * 0.03f, Hex(sk.Muted, 0.7f));
                break;
        }
    }
}
