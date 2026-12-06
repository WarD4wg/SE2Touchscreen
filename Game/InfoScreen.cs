using Keen.VRage.Library.Mathematics;
using Keen.VRage.Render.Contracts;
using Keen.VRage.UI.Shared;

namespace SE2Touchscreen.Game;

/// <summary>
/// Proof 23, client side: "Themed: Info" - a dashboard of tiles. An empty screen asks WIDGETS (a grid of tiles) or
/// FULLSCREEN (one tile fills it), then the ADD TILE picker. EDIT LAYOUT puts move / size / settings / remove on every
/// tile; a tile's settings page uses the grid list's controls (search, &lt; type &gt;) plus show toggles. Clicking a tile
/// shows it fullscreen; right click goes back.
/// </summary>
internal static partial class Hooks
{
    private static readonly (string Kind, string Label, string Blurb, bool Ready)[] InfoKinds =
    {
        ("cargo", "CARGO", "FILL OF THE CHOSEN CONTAINERS AND THEIR TOP ITEMS", true),
        ("prod", "PRODUCTION", "EVERY MACHINE: ITS PRODUCT, PROGRESS AND STATE", true),
        ("count", "ITEM COUNT", "CHOSEN ITEMS AGAINST A TARGET AMOUNT - RED WHEN SHORT", true),
        ("damage", "DAMAGE", "DAMAGED BLOCKS, WORST FIRST", false),
        ("power", "POWER", "GENERATION, USE, BATTERIES, TIME LEFT", false),
        ("gas", "GAS", "OXYGEN AND HYDROGEN TANKS", false),
    };

    private static string InfoLabel(string kind) => InfoKinds.FirstOrDefault(k => k.Kind == kind).Label ?? kind.ToUpperInvariant();

    /// <param name="y0">0 = the whole screen (Themed: Info); else the OS Dashboard app (proof 24): drawn below the OS
    /// header at y0, with its buttons in an app bar instead of its own header.</param>
    private static void RenderInfo(IDrawBatch batch, Font font, float W, float H, PanelState st, AnyScreen.View v, Skin sk, string key, List<AnyScreen.Btn> btns, float y0 = 0)
    {
        var info = st.Info!;
        ColorSRGB Bg = Hex(sk.Bg), Panel = Hex(sk.Panel), Line = Hex(sk.Line), Txt = Hex(sk.Text), Muted = Hex(sk.Muted),
            Accent = Hex(sk.Accent), Good = Hex(sk.Good), Warn = Hex(sk.Warn), Bad = Hex(sk.Bad), Hover = Hex(sk.Good);
        float m = Math.Min(W, H) * 0.035f, hh = H * 0.11f, rule = Math.Max(2, H * 0.004f);
        float rowH = Math.Max(H * 0.075f, 18f), px = rowH * 0.46f, gap = rowH * 0.12f;
        string page = AnyScreen.InfoPageOf(key);
        bool layoutMode = page == "layout";

        bool embedded = y0 > 0;
        if (!embedded) Fill(batch, 0, 0, W, H, Bg);
        else Fill(batch, 0, y0, W, H - y0, Bg);
        void Btn(string id, float x, float y, float w, float h, string label, ColorSRGB edge, ColorSRGB fill, ColorSRGB text, float size = 0)
        {
            bool hov = v.Hover == id;
            Fill(batch, x, y, w, h, hov ? Hover : edge);
            float b = Math.Max(1.5f, h * (hov ? 0.08f : 0.04f));
            Fill(batch, x + b, y + b, w - 2 * b, h - 2 * b, fill);
            float s = size > 0 ? size : px;
            Text(batch, font, label, x + w / 2, y + (h - s) / 2, s, hov ? Hover : text, true, w * 0.9f);
            btns.Add(new AnyScreen.Btn(id, x / W, y / H, w / W, h / H));
        }
        void Bar(float x, float y, float w, float h, double f, ColorSRGB col)
        {
            Fill(batch, x, y, w, h, Line);
            if (f > 0) Fill(batch, x, y, w * (float)Math.Clamp(f, 0, 1), h, col);
        }
        void Plus(float cx, float cy, float s, ColorSRGB c) { Fill(batch, cx - s / 2, cy - s * 0.08f, s, s * 0.16f, c); Fill(batch, cx - s * 0.08f, cy - s / 2, s * 0.16f, s, c); }
        // tile-kind glyphs drawn as shapes
        void Glyph(string kind, float x, float y, float s, ColorSRGB c)
        {
            Vector2 P(float a, float b) => new(x + a * s, y + b * s);
            switch (kind)
            {
                case "cargo":
                    Fill(batch, x, y + s * 0.12f, s, s * 0.22f, c); Fill(batch, x + s * 0.07f, y + s * 0.38f, s * 0.86f, s * 0.56f, c);
                    Fill(batch, x + s * 0.36f, y + s * 0.48f, s * 0.28f, s * 0.09f, Panel); break;
                case "prod":
                    Fill(batch, x, y + s * 0.45f, s, s * 0.55f, c); Fill(batch, x + s * 0.68f, y + s * 0.05f, s * 0.18f, s * 0.45f, c);
                    Poly(batch, c, P(0, 0.45f), P(0.33f, 0.22f), P(0.33f, 0.45f)); Poly(batch, c, P(0.33f, 0.45f), P(0.66f, 0.22f), P(0.66f, 0.45f)); break;
                case "count":
                    for (int k = 0; k < 4; k++) { float bh = s * (0.3f + 0.18f * k); Fill(batch, x + k * s * 0.26f, y + s - bh, s * 0.18f, bh, c); }
                    break;
                case "damage":
                    Poly(batch, c, P(0.5f, 0), P(1, 0.92f), P(0, 0.92f)); Fill(batch, x + s * 0.45f, y + s * 0.3f, s * 0.1f, s * 0.35f, Panel); Fill(batch, x + s * 0.45f, y + s * 0.72f, s * 0.1f, s * 0.1f, Panel); break;
                case "power":
                    Poly(batch, c, P(0.6f, 0), P(0.15f, 0.58f), P(0.48f, 0.58f), P(0.38f, 1), P(0.85f, 0.4f), P(0.52f, 0.4f)); break;
                default:
                    Poly(batch, c, P(0.5f, 0), P(0.85f, 0.55f), P(0.75f, 0.85f), P(0.5f, 1), P(0.25f, 0.85f), P(0.15f, 0.55f)); break;
            }
        }

        // ---- header (embedded: an app bar under the OS header) ----
        float barY = 0, barH = hh;
        if (!embedded)
        {
            Fill(batch, 0, 0, W, hh, Panel);
            Fill(batch, 0, hh - rule, W, rule, Accent);
            Text(batch, font, st.Name.ToUpperInvariant(), m, hh * 0.12f, hh * 0.42f, Accent, false, W * 0.5f);
            Text(batch, font, $"INFO  //  {info.Grid.ToUpperInvariant()}", m, hh * 0.6f, hh * 0.24f, Muted, false, W * 0.5f);
        }
        else
        {
            barY = y0 + m * 0.3f; barH = rowH * 0.95f;
            Text(batch, font, "DASHBOARD", m, barY + (barH - px) / 2, px, Accent, false, W * 0.3f);
            OsHomeButton(batch, font, W, H, m, barY, barH, px, "dash", st, v, sk, btns);
        }
        float footH = rowH * 0.7f, top = barY + barH + m * 0.6f, bottom = H - footH - m * 0.4f;
        if (info.Locked)
        {
            Text(batch, font, "ACCESS DENIED", W / 2, H * 0.38f, H * 0.09f, Bad, true, W - 2 * m);
            Text(batch, font, "SORRY, YOUR BIOMETRICS ARE NOT RECOGNISED", W / 2, H * 0.52f, H * 0.045f, Txt, true, W - 2 * m);
            return;
        }
        {
            float bh = barH * 0.6f / (embedded ? 0.75f : 1f), by = barY + (barH - bh) / 2, bw = W * 0.16f, bx = W - m - bw;
            if (page == "" || layoutMode)
                Btn("info:layout", bx, by, bw, bh, layoutMode ? "DONE" : "EDIT LAYOUT", layoutMode ? Accent : Line, layoutMode ? Accent : Bg, layoutMode ? Bg : Txt, px * 0.8f);
            if (layoutMode)
            {
                Btn("info:do:reset", bx - bw * 0.7f - m * 0.3f, by, bw * 0.7f, bh, "CLEAR ALL", Bad, Bg, Bad, px * 0.75f);
                string other = info.Full ? "WIDGETS" : "FULLSCREEN";
                Btn("info:do:layout:" + (info.Full ? "widgets" : "full"), bx - bw * 1.7f - m * 0.6f, by, bw, bh, "MODE: " + (info.Full ? "FULLSCREEN" : "WIDGETS"), Line, Bg, Muted, px * 0.7f);
            }
        }

        // ---- a tile's content in a rectangle ----
        void DrawTile(int i, float x, float y, float w, float h, bool big)
        {
            var t = info.Tiles[i];
            var d = i < info.Data.Count ? info.Data[i] : new InfoTileData(0, 0, new(), null, new());
            float u = (big ? rowH * 0.62f : rowH * 0.5f), pad = u * 0.5f;   // text size inside the tile
            Fill(batch, x, y, w, h, Panel);
            string filt = t.Type != "" ? t.Type : t.Search != "" ? "\"" + t.Search + "\"" : t.Kind == "prod" ? "ALL MACHINES" : "ALL BLOCKS";
            string count = t.Kind == "prod" ? $"{d.Machines?.Count(mm => mm.Level == 0) ?? 0} WORKING" : $"{d.Blocks} BLOCKS";
            Text(batch, font, $"{InfoLabel(t.Kind)}  //  {filt}".ToUpperInvariant(), x + pad, y + pad * 0.7f, u * 0.85f, Accent, false, w * 0.66f);
            Text(batch, font, count, x + w - pad - w * 0.15f, y + pad * 0.7f, u * 0.75f, Muted, true, w * 0.28f);
            float cy = y + pad * 0.7f + u * 1.4f, ch = y + h - pad * 0.5f - cy, cw = w - 2 * pad, cx = x + pad;
            int cols = w > h * 2.6f ? 2 : 1;
            float colW = (cw - (cols - 1) * pad) / cols;
            float rh = u * 1.55f;
            void Rows(int n, Action<int, float, float, float> draw)
            {
                int perCol = Math.Max(1, (int)(ch / rh));
                for (int k = 0; k < n && k < perCol * cols; k++) draw(k, cx + k / perCol * (colW + pad), cy + k % perCol * rh, colW);
                if (n > perCol * cols) Text(batch, font, $"+{n - perCol * cols} MORE", x + w - pad, y + h - pad * 0.4f - u * 0.7f, u * 0.6f, Muted, false, w * 0.2f);
            }
            switch (t.Kind)
            {
                case "cargo":
                {
                    if (t.Has("bar"))
                    {
                        Text(batch, font, $"{d.Fill * 100:0}%", cx, cy, u * 1.6f, d.Fill > 0.9 ? Warn : Txt, false, cw * 0.25f);
                        Bar(cx + cw * 0.27f, cy + u * 0.55f, cw * 0.73f, u * 0.45f, d.Fill, d.Fill > 0.9 ? Warn : Accent);
                        cy += u * 2.1f; ch -= u * 2.1f;
                    }
                    if (t.Has("items"))
                    {
                        if (d.Items.Count == 0) Text(batch, font, "EMPTY", cx, cy, u * 0.8f, Muted, false, cw);
                        Rows(d.Items.Count, (k, rx, ry, rw) =>
                        {
                            var it = d.Items[k];
                            if (Tuning.Current.ShowIcons && IconOf(it.Id) is { } ic) Image(batch, ic, rx, ry, rh * 0.9f, rh * 0.9f, it.Name);
                            Text(batch, font, it.Name.ToUpperInvariant(), rx + rh, ry + (rh - u) / 2, u * 0.9f, Txt, false, rw * 0.62f - rh);
                            Text(batch, font, Amount(it.Amount), rx + rw - rw * 0.15f, ry + (rh - u) / 2, u * 0.9f, Good, true, rw * 0.3f);
                        });
                    }
                    break;
                }
                case "prod":
                {
                    var ms = d.Machines ?? new();
                    if (ms.Count == 0) Text(batch, font, "NO MACHINES MATCH", cx, cy, u * 0.8f, Muted, false, cw);
                    Rows(ms.Count, (k, rx, ry, rw) =>
                    {
                        var mm = ms[k];
                        var col = mm.Level switch { 0 => Good, 1 => Warn, 2 => Bad, _ => Muted };
                        if (Tuning.Current.ShowIcons && mm.ItemId != null && IconOf(mm.ItemId) is { } ic) Image(batch, ic, rx, ry, rh * 0.9f, rh * 0.9f, mm.Product ?? "");
                        else Fill(batch, rx + rh * 0.1f, ry + rh * 0.1f, rh * 0.7f, rh * 0.7f, Line);
                        float tx = rx + rh, tw = rw - rh;
                        Text(batch, font, mm.Name.ToUpperInvariant(), tx, ry + rh * 0.04f, u * 0.8f, Txt, false, tw * 0.5f);
                        Text(batch, font, (mm.Product ?? "-").ToUpperInvariant(), tx + tw * 0.52f, ry + rh * 0.04f, u * 0.7f, Muted, false, tw * 0.48f);
                        Bar(tx, ry + rh * 0.62f, tw * 0.5f, rh * 0.16f, mm.Progress, col);
                        Text(batch, font, mm.State, tx + tw * 0.52f, ry + rh * 0.5f, u * 0.7f, col, false, tw * 0.48f);
                    });
                    break;
                }
                case "count":
                {
                    if (d.Items.Count == 0) Text(batch, font, "NO ITEMS CHOSEN - EDIT LAYOUT > SETTINGS", cx, cy, u * 0.75f, Muted, false, cw);
                    Rows(d.Items.Count, (k, rx, ry, rw) =>
                    {
                        var it = d.Items[k];
                        double target = t.Items.FirstOrDefault(z => z.Id == it.Id).Target;
                        bool shortOf = target > 0 && it.Amount < target;
                        if (Tuning.Current.ShowIcons && IconOf(it.Id) is { } ic) Image(batch, ic, rx, ry, rh * 0.9f, rh * 0.9f, it.Name);
                        float tx = rx + rh, tw = rw - rh;
                        Text(batch, font, it.Name.ToUpperInvariant(), tx, ry + rh * 0.04f, u * 0.8f, Txt, false, tw * 0.55f);
                        string amt = target > 0 ? $"{Amount(it.Amount)} / {Amount(target)}" : Amount(it.Amount);
                        Text(batch, font, amt, tx + tw - tw * 0.2f, ry + rh * 0.04f, u * 0.8f, shortOf ? Bad : Good, true, tw * 0.4f);
                        if (t.Has("bar") && target > 0) Bar(tx, ry + rh * 0.62f, tw, rh * 0.16f, it.Amount / target, shortOf ? Bad : Good);
                    });
                    break;
                }
            }
        }

        // ---- pages ----
        float ax = m, aw = W - 2 * m, ay = top, ah = bottom - top;
        if (info.Empty && info.Tiles.Count == 0 && page == "")
        {
            // first time: how should this screen be laid out?
            Text(batch, font, "SET UP THIS SCREEN", W / 2, ay + ah * 0.05f, px * 1.3f, Accent, true, aw);
            float bw = aw * 0.36f, bh = ah * 0.55f, by = ay + ah * 0.22f;
            void Choice(string id, float x, string label, string blurb, bool full)
            {
                bool hov = v.Hover == id;
                Fill(batch, x, by, bw, bh, hov ? Line : Panel);
                // little picture of the layout
                float px0 = x + bw * 0.25f, py0 = by + bh * 0.1f, pw = bw * 0.5f, ph = bh * 0.42f, g = pw * 0.04f;
                if (full) Fill(batch, px0, py0, pw, ph, hov ? Hover : Muted);
                else { Fill(batch, px0, py0, pw / 2 - g, ph / 2 - g, hov ? Hover : Muted); Fill(batch, px0 + pw / 2, py0, pw / 2, ph / 2 - g, hov ? Hover : Muted); Fill(batch, px0, py0 + ph / 2, pw, ph / 2, hov ? Hover : Muted); }
                Text(batch, font, label, x + bw / 2, by + bh * 0.6f, px * 1.2f, hov ? Hover : Txt, true, bw * 0.9f);
                Text(batch, font, blurb, x + bw / 2, by + bh * 0.78f, px * 0.7f, Muted, true, bw * 0.9f);
                btns.Add(new AnyScreen.Btn(id, x / W, by / H, bw / W, bh / H));
            }
            Choice("info:do:layout:widgets", W / 2 - bw - m, "WIDGETS", "A GRID OF TILES", false);
            Choice("info:do:layout:full", W / 2 + m, "FULLSCREEN", "ONE TILE FILLS THE SCREEN", true);
        }
        else if (page == "add")
        {
            Text(batch, font, info.Full ? "CHOOSE WHAT THIS SCREEN SHOWS" : "ADD TILE", ax, ay, px * 1.1f, Accent, false, aw * 0.6f);
            Btn("info:back", W - m - rowH * 0.9f, ay - rowH * 0.1f, rowH * 0.9f, rowH * 0.9f, "X", Line, Panel, Muted);
            float ky = ay + rowH * 1.1f;
            int cols = 6; float tg = m * 0.3f, ts = Math.Min((aw - tg * (cols - 1)) / cols, ah - rowH * 2.6f);
            string? hovBlurb = null;
            for (int k = 0; k < InfoKinds.Length; k++)
            {
                var kd = InfoKinds[k];
                float tx = ax + k * (ts + tg);
                string id = "info:do:add:" + kd.Kind;
                bool hov = kd.Ready && v.Hover == id;
                if (hov || (!kd.Ready && v.Hover == null)) hovBlurb = hov ? kd.Blurb : hovBlurb;
                Fill(batch, tx, ky, ts, ts, hov ? Line : Panel);
                Glyph(kd.Kind, tx + ts * 0.28f, ky + ts * 0.14f, ts * 0.44f, !kd.Ready ? Line : hov ? Hover : Txt);
                Text(batch, font, kd.Label, tx + ts / 2, ky + ts * 0.68f, px * 0.75f, kd.Ready ? (hov ? Hover : Txt) : Line, true, ts * 0.9f);
                if (!kd.Ready) Text(batch, font, "SOON", tx + ts / 2, ky + ts * 0.82f, px * 0.6f, Line, true, ts);
                if (kd.Ready) btns.Add(new AnyScreen.Btn(id, tx / W, ky / H, ts / W, ts / H));
            }
            float iy = ky + ts + gap * 3;
            Fill(batch, ax, iy, aw, rowH, Panel);
            Text(batch, font, hovBlurb ?? "HOVER A TILE TYPE", ax + px, iy + (rowH - px * 0.85f) / 2, px * 0.85f, hovBlurb != null ? Txt : Muted, false, aw - 2 * px);
        }
        else if (page.StartsWith("edit:") && int.TryParse(page[5..], out int ei) && ei < info.Tiles.Count)
        {
            var t = info.Tiles[ei];
            var d = ei < info.Data.Count ? info.Data[ei] : new InfoTileData(0, 0, new(), null, new());
            float lw = aw * 0.5f, y = ay, lab = lw * 0.22f, fh = rowH * 0.85f;
            Text(batch, font, $"{InfoLabel(t.Kind)} TILE  //  SETTINGS", ax, y, px * 1.05f, Accent, false, lw);
            y += rowH * 0.9f;
            // which blocks: search + type
            Text(batch, font, "SEARCH", ax, y + (fh - px * 0.8f) / 2, px * 0.8f, Muted, false, lab);
            {
                string q = AnyScreen.HasSearch(key) ? AnyScreen.SearchOf(key) : t.Search;
                bool typing = AnyScreen.TypingKey == key, hov = v.Hover == "filt:search";
                float sx = ax + lab, sw = lw - lab;
                Fill(batch, sx, y, sw, fh, typing ? Accent : hov ? Hover : Line);
                float bd = Math.Max(1.5f, fh * 0.05f);
                Fill(batch, sx + bd, y + bd, sw - 2 * bd, fh - 2 * bd, Bg);
                Text(batch, font, q == "" && !typing ? "ANY NAME..." : q.ToUpperInvariant() + (typing ? "_" : ""), sx + fh * 0.3f, y + (fh - px) / 2, px, q == "" && !typing ? Muted : Txt, false, sw - fh * 0.6f);
                btns.Add(new AnyScreen.Btn("filt:search", sx / W, y / H, sw / W, fh / H));
            }
            y += fh + gap * 2;
            Text(batch, font, "TYPE", ax, y + (fh - px * 0.8f) / 2, px * 0.8f, Muted, false, lab);
            Btn($"info:do:type:{ei}:-1", ax + lab, y, fh, fh, "<", Line, Panel, Txt);
            Text(batch, font, t.Type == "" ? "ALL TYPES" : t.Type.ToUpperInvariant(), ax + lab + (lw - lab) / 2, y + (fh - px) / 2, px, t.Type == "" ? Muted : Accent, true, lw - lab - 2.4f * fh);
            Btn($"info:do:type:{ei}:1", ax + lw - fh, y, fh, fh, ">", Line, Panel, Txt);
            y += fh + gap * 2;
            Text(batch, font, "MATCHES", ax, y + (fh - px * 0.8f) / 2, px * 0.8f, Muted, false, lab);
            Text(batch, font, t.Kind == "prod" ? $"{d.Machines?.Count ?? 0} MACHINES" : $"{d.Blocks} BLOCKS", ax + lab, y + (fh - px) / 2, px, d.Blocks > 0 ? Good : Warn, false, lw - lab);
            y += fh + gap * 4;
            // show toggles
            Text(batch, font, "SHOW", ax, y + (fh - px * 0.8f) / 2, px * 0.8f, Muted, false, lab);
            var flags = t.Kind switch
            {
                "cargo" => new[] { ("bar", "FILL BAR"), ("items", "ITEMS") },
                "prod" => new[] { ("idle", "IDLE / OFF") },
                _ => new[] { ("bar", "TARGET BARS") },
            };
            float fx = ax + lab, fw = (lw - lab - gap * (flags.Length - 1)) / Math.Max(2, flags.Length);
            foreach (var (f, label) in flags)
            {
                bool on = t.Has(f);
                Btn($"info:do:flag:{ei}:{f}", fx, y, fw, fh, label, on ? Accent : Line, on ? Accent : Panel, on ? Bg : Muted, px * 0.8f);
                fx += fw + gap;
            }
            y += fh + gap * 2;
            if (!info.Full)
            {
                Text(batch, font, "SIZE", ax, y + (fh - px * 0.8f) / 2, px * 0.8f, Muted, false, lab);
                Btn($"info:do:size:{ei}", ax + lab, y, fw, fh, $"{t.W} x {t.H}", Line, Panel, Txt, px * 0.85f);
                y += fh + gap * 2;
            }
            float by2 = bottom - fh;
            Btn($"info:do:del:{ei}", ax, by2, lw * 0.3f, fh, "REMOVE", Bad, Panel, Bad, px * 0.85f);
            Btn($"info:done:{ei}", ax + lw * 0.7f, by2, lw * 0.3f, fh, "DONE", Accent, Accent, Bg, px * 0.85f);

            // right: item picker (count) or a live preview
            float rx = ax + lw + m, rw = W - m - rx;
            if (t.Kind == "count")
            {
                float yy = ay;
                Text(batch, font, "COUNTED  //  CLICK +  RIGHT CLICK -  (CTRL x10  SHIFT x100)", rx, yy, px * 0.7f, Accent, false, rw);
                yy += px * 1.3f;
                float rh = rowH * 0.8f;
                foreach (var (id, target) in t.Items)
                {
                    if (yy + rh > ay + ah * 0.5f) break;
                    string tid = $"info:tgt:{ei}:{id}";
                    bool hov = v.Hover == tid;
                    Fill(batch, rx, yy, rw, rh, hov ? Line : Panel);
                    if (Tuning.Current.ShowIcons && IconOf(id) is { } ic) Image(batch, ic, rx + rh * 0.05f, yy + rh * 0.05f, rh * 0.9f, rh * 0.9f, id);
                    var have = info.AllItems.FirstOrDefault(a => a.Id == id);
                    Text(batch, font, (have?.Name ?? "?").ToUpperInvariant(), rx + rh * 1.1f, yy + (rh - px * 0.8f) / 2, px * 0.8f, Txt, false, rw * 0.45f);
                    Text(batch, font, target > 0 ? $"TARGET {Amount(target)}" : "NO TARGET", rx + rw - rw * 0.2f, yy + (rh - px * 0.8f) / 2, px * 0.8f, hov ? Hover : target > 0 ? Accent : Muted, true, rw * 0.36f);
                    btns.Add(new AnyScreen.Btn(tid, rx / W, yy / H, rw / W, rh / H));
                    yy += rh + gap;
                }
                if (t.Items.Count == 0) { Text(batch, font, "NONE YET - PICK ITEMS BELOW", rx, yy, px * 0.75f, Muted, false, rw); yy += px * 1.3f; }
                yy = Math.Max(yy, ay + ah * 0.5f) + gap;
                Text(batch, font, "ITEMS ON THIS GRID  //  CLICK TO COUNT", rx, yy, px * 0.7f, Accent, false, rw);
                yy += px * 1.3f;
                // proof 23b: fit the icons to the space left (on wide, short screens 6 columns ran off the bottom)
                float tg = gap, room = Math.Max(rowH, bottom - yy);
                float ts = Math.Min((rw - tg * 5) / 6, (room + tg) / 2 - tg);
                if (ts > room) ts = room;
                int cols = Math.Max(1, (int)((rw + tg) / (ts + tg)));
                int rowsFit = Math.Max(1, (int)((room + tg) / (ts + tg)));
                int total = (info.AllItems.Count + cols - 1) / cols;
                int scroll = Math.Clamp(AnyScreen.ScrollOf(key), 0, Math.Max(0, total - rowsFit));
                AnyScreen.SetScroll(key, scroll);
                for (int k = scroll * cols; k < info.AllItems.Count && k < (scroll + rowsFit) * cols; k++)
                {
                    var it = info.AllItems[k];
                    int slot = k - scroll * cols;
                    float tx = rx + slot % cols * (ts + tg), ty = yy + slot / cols * (ts + tg);
                    string id = $"info:do:item:{ei}:{it.Id}";
                    bool on = t.Items.Any(z => z.Id == it.Id), hov = v.Hover == id;
                    Fill(batch, tx, ty, ts, ts, hov ? Line : Panel);
                    if (Tuning.Current.ShowIcons && IconOf(it.Id) is { } ic) Image(batch, ic, tx + ts * 0.1f, ty + ts * 0.02f, ts * 0.8f, ts * 0.8f, it.Name);
                    if (on) { float e = Math.Max(2, ts * 0.05f); Fill(batch, tx, ty, ts, e, Accent); Fill(batch, tx, ty + ts - e, ts, e, Accent); Fill(batch, tx, ty, e, ts, Accent); Fill(batch, tx + ts - e, ty, e, ts, Accent); }
                    if (hov) Text(batch, font, it.Name.ToUpperInvariant(), tx + ts / 2, ty + ts - px * 0.75f, px * 0.55f, Hover, true, ts * 0.95f);
                    btns.Add(new AnyScreen.Btn(id, tx / W, ty / H, ts / W, ts / H));
                }
                if (info.AllItems.Count == 0) Text(batch, font, "NO ITEMS ON THIS GRID", rx, yy, px * 0.75f, Muted, false, rw);
            }
            else
            {
                Text(batch, font, "PREVIEW", rx, ay, px * 0.8f, Accent, false, rw);
                float ph = Math.Min(ah - px * 1.4f, rw * t.H / Math.Max(1, t.W) * 0.9f);
                DrawTile(ei, rx, ay + px * 1.4f, rw, Math.Max(ph, rowH * 3), false);
            }
        }
        else if (info.Full || page.StartsWith("zoom:"))
        {
            int zi = page.StartsWith("zoom:") && int.TryParse(page[5..], out var z) ? z : 0;
            if (zi < info.Tiles.Count)
            {
                DrawTile(zi, ax, ay, aw, ah, true);
                if (info.Full && page == "")
                {
                    // fullscreen: a small settings corner (no edit-layout grid)
                    float sb = rowH * 0.8f;
                    Btn($"info:page:edit:{zi}", W - m - sb * 3.2f, bottom - sb, sb * 3.2f, sb, "SETTINGS", Line, Panel, Muted, px * 0.7f);
                }
            }
            else
            {
                bool hov = v.Hover == "info:page:add";
                Fill(batch, ax, ay, aw, ah, hov ? Line : Panel);
                Plus(W / 2, ay + ah * 0.42f, ah * 0.25f, hov ? Hover : Muted);
                Text(batch, font, "CHOOSE WHAT THIS SCREEN SHOWS", W / 2, ay + ah * 0.68f, px, hov ? Hover : Muted, true, aw);
                btns.Add(new AnyScreen.Btn("info:page:add", ax / W, ay / H, aw / W, ah / H));
            }
        }
        else
        {
            // ---- the dashboard: tiles packed into a 4-column grid ----
            float g = m * 0.35f;
            float cw = (aw - 3 * g) / 4;
            int R = Math.Clamp((int)Math.Round(ah / (cw * 0.5f)), 2, 4);
            float chh = (ah - (R - 1) * g) / R;
            var used = new bool[4, R];
            bool Place(int w, int h, out int px0, out int py0)
            {
                for (int r = 0; r + h <= R; r++)
                    for (int c = 0; c + w <= 4; c++)
                    {
                        bool free = true;
                        for (int a = 0; a < w && free; a++) for (int b = 0; b < h && free; b++) free = !used[c + a, r + b];
                        if (!free) continue;
                        for (int a = 0; a < w; a++) for (int b = 0; b < h; b++) used[c + a, r + b] = true;
                        px0 = c; py0 = r; return true;
                    }
                px0 = py0 = -1; return false;
            }
            int hidden = 0;
            for (int i = 0; i < info.Tiles.Count; i++)
            {
                var t = info.Tiles[i];
                if (!Place(t.W, t.H, out int c, out int r)) { hidden++; continue; }
                float x = ax + c * (cw + g), y = ay + r * (chh + g), w = t.W * cw + (t.W - 1) * g, h = t.H * chh + (t.H - 1) * g;
                DrawTile(i, x, y, w, h, false);
                if (layoutMode)
                {
                    // edit overlay: move, size, settings, remove
                    Fill(batch, x, y, w, h, Hex(sk.Bg, 0.6f));
                    float s = Math.Min(rowH * 0.9f, h * 0.3f), oy = y + (h - s) / 2, bw2 = Math.Min(w * 0.24f, s * 2.6f);
                    float total = s * 2 + bw2 * 2 + s + g * 4, ox = x + (w - total) / 2;
                    Btn($"info:do:move:{i}:-1", ox, oy, s, s, "<", Line, Panel, Txt);
                    Btn($"info:do:size:{i}", ox + s + g, oy, bw2, s, $"{t.W}x{t.H}", Line, Panel, Txt, px * 0.75f);
                    Btn($"info:page:edit:{i}", ox + s + bw2 + g * 2, oy, bw2, s, "SETTINGS", Accent, Panel, Accent, px * 0.7f);
                    Btn($"info:do:move:{i}:1", ox + s + bw2 * 2 + g * 3, oy, s, s, ">", Line, Panel, Txt);
                    Btn($"info:do:del:{i}", ox + s * 2 + bw2 * 2 + g * 4, oy, s, s, "X", Bad, Panel, Bad);
                }
                else
                {
                    if (v.Hover == "info:zoom:" + i) { float e = Math.Max(2, rule); Fill(batch, x, y, w, e, Hover); Fill(batch, x, y + h - e, w, e, Hover); Fill(batch, x, y, e, h, Hover); Fill(batch, x + w - e, y, e, h, Hover); }
                    btns.Add(new AnyScreen.Btn("info:zoom:" + i, x / W, y / H, w / W, h / H));
                }
            }
            // the + tile in the first free cell
            if (Place(1, 1, out int pc, out int pr))
            {
                float x = ax + pc * (cw + g), y = ay + pr * (chh + g);
                bool hov = v.Hover == "info:page:add";
                Fill(batch, x, y, cw, chh, hov ? Line : Panel);
                Plus(x + cw / 2, y + chh * 0.42f, Math.Min(cw, chh) * 0.3f, hov ? Hover : Muted);
                Text(batch, font, "ADD TILE", x + cw / 2, y + chh * 0.72f, px * 0.8f, hov ? Hover : Muted, true, cw * 0.9f);
                btns.Add(new AnyScreen.Btn("info:page:add", x / W, y / H, cw / W, chh / H));
            }
            if (hidden > 0) Text(batch, font, $"{hidden} TILE(S) DO NOT FIT - EDIT LAYOUT TO RESIZE", W / 2, bottom - px * 0.8f, px * 0.7f, Warn, true, aw);
        }

        // ---- footer ----
        Fill(batch, 0, H - footH, W, footH, Panel);
        Fill(batch, 0, H - footH, W, Math.Max(1, H * 0.002f), Line);
        float fpx = footH * 0.45f;
        if (v.Status != "") Text(batch, font, v.Status.ToUpperInvariant(), W / 2, H - footH + (footH - fpx) / 2, fpx, Warn, true, W * 0.9f);
        else
        {
            string tips = AnyScreen.TypingKey == key ? "TYPE A NAME     BACKSPACE  DELETE     ENTER  DONE     ESC  CLEAR"
                : page == "layout" ? "<  >  MOVE     SIZE  CYCLE     SETTINGS  FILTERS AND OPTIONS     X  REMOVE     RIGHT CLICK  DONE"
                : page == "add" ? "CLICK  ADD THIS TILE     RIGHT CLICK  BACK"
                : page.StartsWith("edit:") ? "CLICK SEARCH  TYPE A NAME     < >  BLOCK TYPE     RIGHT CLICK  BACK     WHEEL  SCROLL ITEMS"
                : page.StartsWith("zoom:") ? "RIGHT CLICK  BACK TO THE DASHBOARD"
                : info.Empty && info.Tiles.Count == 0 ? "CLICK  CHOOSE A LAYOUT"
                : "CLICK TILE  FULLSCREEN     EDIT LAYOUT  MOVE / SIZE / SETTINGS / REMOVE";
            Text(batch, font, tips, W / 2, H - footH + (footH - fpx) / 2, fpx, Muted, true, W * 0.94f);
        }
    }
}
