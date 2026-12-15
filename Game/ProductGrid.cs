using Keen.VRage.Library.Mathematics;
using Keen.VRage.Render.Contracts;
using Keen.VRage.UI.Shared;

namespace SE2Touchscreen.Game;

/// <summary>One product in the picker grid: the button id it presses, its name and icon, a badge (how many are
/// queued, "" = none), whether it is the assigned product, and a source chip for products with more than one recipe
/// (SourceId null = no chip).</summary>
internal readonly record struct ProductTile(string Id, string Name, string? ItemId, string Badge, bool Assigned,
                                            string? SourceId = null, string SourceLabel = "", bool Locked = false);

/// <summary>
/// The product icon grid, drawn the same way by the terminal page's product picker and the PRODUCT PICKER / ACTIVE
/// RECIPE pop-up (Rikki 2026-12-15): square tiles with the item icon and name, the queued count as a badge, the
/// assigned product outlined. It scrolls by rows with the wheel (<paramref name="scrollKey"/>).
/// </summary>
internal static partial class Hooks
{
    /// <summary>Draws the grid in the box and adds its buttons; returns the index of the tile under the pointer (-1 none).
    /// <paramref name="m"/> is the screen's margin unit (gaps and the scroll bar).</summary>
    private static int DrawProductGrid(IDrawBatch batch, Font font, Skin sk, string? hover, List<AnyScreen.Btn> btns, float W, float H,
        List<ProductTile> tiles, float x, float y, float w, float h, int cols, string scrollKey, float px, float m)
    {
        ColorSRGB Panel = Hex(sk.Panel), Line = Hex(sk.Line), Txt = Hex(sk.Text), Accent = Hex(sk.Accent), Warn = Hex(sk.Warn),
            Bg = Hex(sk.Bg), Hover = Hex(sk.Good);
        float tg = m * 0.25f, sbw = m * 0.3f, ts = (w - sbw - m * 0.3f - tg * (cols - 1)) / cols;
        int rowsFit = Math.Max(1, (int)((h + tg) / (ts + tg)));
        int totalRows = (tiles.Count + cols - 1) / cols;
        int scroll = Math.Clamp(AnyScreen.ScrollOf(scrollKey), 0, Math.Max(0, totalRows - rowsFit));
        AnyScreen.SetScroll(scrollKey, scroll);
        int hovered = -1;
        for (int k = scroll * cols; k < tiles.Count && k < (scroll + rowsFit) * cols; k++)
        {
            var p = tiles[k];
            int slot = k - scroll * cols;
            float tx = x + slot % cols * (ts + tg), ty = y + slot / cols * (ts + tg);
            bool hov = hover == p.Id, srcHov = p.SourceId != null && hover == p.SourceId;
            if (hov || srcHov) hovered = k;
            Fill(batch, tx, ty, ts, ts, hov ? Line : Panel);
            if (Tuning.Current.ShowIcons && p.ItemId != null && IconOf(p.ItemId) is { } ic) Image(batch, ic, tx + ts * 0.1f, ty + ts * 0.02f, ts * 0.8f, ts * 0.8f, p.Name);
            float nb = ts * 0.24f;
            Fill(batch, tx, ty + ts - nb, ts, nb, Hex(sk.Bg, 0.8f));
            Text(batch, font, p.Name.ToUpperInvariant(), tx + ts / 2, ty + ts - nb + (nb - px * 0.62f) / 2, px * 0.62f, hov ? Hover : Txt, true, ts * 0.92f);
            if (p.Assigned) { float e = Math.Max(2, ts * 0.04f); Fill(batch, tx, ty, ts, e, Accent); Fill(batch, tx, ty + ts - e, ts, e, Accent); Fill(batch, tx, ty, e, ts, Accent); Fill(batch, tx + ts - e, ty, e, ts, Accent); }
            if (p.Badge != "")
            {
                float bw = TextW(font, p.Badge, px * 0.7f) + px * 0.5f;
                Fill(batch, tx + ts - bw - ts * 0.04f, ty + ts * 0.04f, bw, px * 0.95f, Warn);
                Text(batch, font, p.Badge, tx + ts - bw / 2 - ts * 0.04f, ty + ts * 0.04f + px * 0.12f, px * 0.7f, Bg, true, bw);
            }
            if (p.SourceId != null)
            {
                // recipe merger: source chip (top left) - AUTO or the locked source; click = next, right click = AUTO
                float sh = ts * 0.24f, sp = sh * 0.55f, sw = ts * 0.92f, sx = tx + ts * 0.04f, sy = ty + ts * 0.04f;
                Fill(batch, sx, sy, sw, sh, srcHov ? Hover : p.Locked ? Accent : Hex(sk.Bg, 0.85f));
                Text(batch, font, p.SourceLabel + "  >", sx + sw / 2, sy + (sh - sp) / 2, sp, srcHov || p.Locked ? Bg : Txt, true, sw * 0.92f);
                btns.Add(new AnyScreen.Btn(p.SourceId, sx / W, sy / H, sw / W, sh / H));   // before the tile: first hit wins
            }
            btns.Add(new AnyScreen.Btn(p.Id, tx / W, ty / H, ts / W, ts / H));
        }
        if (totalRows > rowsFit)
        {
            // scroll bar: where the shown rows sit among all of them
            float sbx = x + w - sbw, thumb = Math.Max(h * rowsFit / totalRows, sbw * 2);
            Fill(batch, sbx, y, sbw, h, Panel);
            Fill(batch, sbx, y + (h - thumb) * scroll / Math.Max(1, totalRows - rowsFit), sbw, thumb, Accent);
        }
        return hovered;
    }
}
