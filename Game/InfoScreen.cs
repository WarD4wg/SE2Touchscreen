using Keen.VRage.Library.Mathematics;
using Keen.VRage.Render.Contracts;
using Keen.VRage.UI.Shared;

namespace SE2Touchscreen.Game;

/// <summary>
/// Proofs 23 + 25, client side: the dashboard of tiles ("Themed: Info", and the OS DASHBOARD app).
///
/// Responsive (proof 25), like a web page: text size comes from the screen's SMALLER side (so a rotated or tall screen
/// gets the same text as a wide one), the number of columns from its width (4 / 3 / 2 / 1), tile heights from fixed
/// cell rows, and when the tiles do not fit the body scrolls with the wheel. Long names are cut, never squashed.
///
/// Pages (AnyScreen.InfoPageOf): "" view (click a tile = fullscreen it), "zoom:i", "add" (tile kinds),
/// "layout" / "layout:i" (EDIT LAYOUT; i = the selected tile, its controls in the footer), "set:i" (that tile's
/// settings, drawn INSIDE the tile, which grows to the full width while it is open).
/// </summary>
internal static partial class Hooks
{
    private static readonly (string Kind, string Label, string Blurb, bool Ready)[] InfoKinds =
    {
        ("cargo", "CARGO", "FILL OF THE CHOSEN CONTAINERS AND THEIR TOP ITEMS", true),
        ("prod", "PRODUCTION", "EVERY MACHINE: ITS PRODUCT, PROGRESS AND STATE", true),
        ("count", "ITEM COUNT", "EVERY ITEM AND ITS AMOUNT - HIDE WHAT YOU DO NOT NEED, SET TARGETS", true),
        ("damage", "DAMAGE", "DAMAGED BLOCKS, WORST FIRST", false),
        ("power", "POWER", "GENERATION, USE, BATTERIES, TIME LEFT", false),
        ("gas", "GAS", "OXYGEN AND HYDROGEN TANKS", false),
    };

    private static string InfoLabel(string kind) => InfoKinds.FirstOrDefault(k => k.Kind == kind).Label ?? kind.ToUpperInvariant();

    /// <summary>Text that never overflows: shrinks a little (to 80 %), then cuts with "..". align 0 left, 1 centre, 2 right.</summary>
    private static void TextFit(IDrawBatch batch, Font font, string text, float x, float y, float px, ColorSRGB col, float maxW, int align = 0)
    {
        if (maxW <= 0 || text == "") return;
        float w = TextW(font, text, px);
        if (w > maxW && w * 0.8f <= maxW) { float k = maxW / w; y += px * (1 - k) / 2; px *= k; w = maxW; }
        else if (w > maxW)
        {
            px *= 0.8f; y += px * 0.1f;
            int n = text.Length;
            while (n > 1 && TextW(font, text[..n] + "..", px) > maxW) n--;
            text = text[..n] + "..";
            w = TextW(font, text, px);
        }
        float tx = align == 1 ? x - w / 2 : align == 2 ? x - w : x;
        Text(batch, font, text, tx, y, px, col, false);
    }

    /// <param name="y0">0 = the whole screen (Themed: Info); else the OS DASHBOARD app, drawn below the OS header at y0.</param>
    private static void RenderInfo(IDrawBatch batch, Font font, float W, float H, PanelState st, AnyScreen.View v, Skin sk, string key, List<AnyScreen.Btn> btns, float y0 = 0)
    {
        var info = st.Info!;
        ColorSRGB Bg = Hex(sk.Bg), Panel = Hex(sk.Panel), Line = Hex(sk.Line), Txt = Hex(sk.Text), Muted = Hex(sk.Muted),
            Accent = Hex(sk.Accent), Good = Hex(sk.Good), Warn = Hex(sk.Warn), Bad = Hex(sk.Bad), Hover = Hex(sk.Good);

        // ---- responsive units: everything from the smaller side ----
        float S = Math.Min(W, H);
        float u = Math.Max(11f, S * 0.036f);          // base text height
        float m = S * 0.02f, g = u * 0.35f;           // margin, gap
        float rowH = u * 1.9f;                        // a control row
        float rule = Math.Max(2, u * 0.12f);
        string page = AnyScreen.InfoPageOf(key);
        int Sel(string prefix) => page.StartsWith(prefix) && int.TryParse(page[prefix.Length..], out int k) && k >= 0 && k < info.Tiles.Count ? k : -1;
        int selected = Sel("layout:"), setting = Sel("set:");
        if (setting >= 0) selected = setting;
        bool layoutMode = page == "layout" || page.StartsWith("layout:") || setting >= 0;

        bool embedded = y0 > 0;
        Fill(batch, 0, y0, W, H - y0, Bg);

        void Btn(string id, float x, float y, float w, float h, string label, ColorSRGB edge, ColorSRGB fill, ColorSRGB text, float size = 0)
        {
            bool hov = v.Hover == id;
            Fill(batch, x, y, w, h, hov ? Hover : edge);
            float b = Math.Max(1.5f, h * (hov ? 0.08f : 0.045f));
            Fill(batch, x + b, y + b, w - 2 * b, h - 2 * b, fill);
            float s = size > 0 ? size : u;
            TextFit(batch, font, label, x + w / 2, y + (h - s) / 2, s, hov ? Hover : text, w * 0.9f, 1);
            btns.Add(new AnyScreen.Btn(id, x / W, y / H, w / W, h / H));
        }
        float BtnW(string label, float size = 0) => TextW(font, label, size > 0 ? size : u) + u * 1.4f;
        void Bar(float x, float y, float w, float h, double f, ColorSRGB col)
        {
            Fill(batch, x, y, w, h, Line);
            if (f > 0) Fill(batch, x, y, w * (float)Math.Clamp(f, 0, 1), h, col);
        }
        void Outline(float x, float y, float w, float h, ColorSRGB c, float e) { Fill(batch, x, y, w, e, c); Fill(batch, x, y + h - e, w, e, c); Fill(batch, x, y, e, h, c); Fill(batch, x + w - e, y, e, h, c); }
        void Plus(float cx, float cy, float s, ColorSRGB c) { Fill(batch, cx - s / 2, cy - s * 0.08f, s, s * 0.16f, c); Fill(batch, cx - s * 0.08f, cy - s / 2, s * 0.16f, s, c); }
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
        bool Hidden(InfoTile t, string id) => t.Items.Any(z => z.Id == id && z.Target < 0);
        double TargetOf(InfoTile t, string id) => Math.Max(0, t.Items.FirstOrDefault(z => z.Id == id).Target);

        // ---- header (embedded: an app bar under the OS header) ----
        float barY, barH;
        if (!embedded)
        {
            barY = 0; barH = u * 3.2f;
            Fill(batch, 0, 0, W, barH, Panel);
            Fill(batch, 0, barH - rule, W, rule, Accent);
            TextFit(batch, font, st.Name.ToUpperInvariant(), m, barH * 0.14f, u * 1.35f, Accent, W * 0.5f);
            TextFit(batch, font, $"INFO  //  {info.Grid.ToUpperInvariant()}", m, barH * 0.6f, u * 0.75f, Muted, W * 0.5f);
        }
        else
        {
            barY = y0 + m * 0.4f; barH = rowH;
            TextFit(batch, font, layoutMode ? "DASHBOARD  //  EDITING" : "DASHBOARD", m, barY + (barH - u) / 2, u, Accent, W * 0.4f);
        }
        if (info.Locked)
        {
            TextFit(batch, font, "ACCESS DENIED", W / 2, H * 0.38f, u * 2.5f, Bad, W - 2 * m, 1);
            TextFit(batch, font, "SORRY, YOUR BIOMETRICS ARE NOT RECOGNISED", W / 2, H * 0.52f, u * 1.1f, Txt, W - 2 * m, 1);
            return;
        }
        {
            // right of the bar: EDIT LAYOUT / DONE, and SET AS HOME (OS, plain LCDs)
            float bh = embedded ? barH : barH * 0.6f, by = barY + (barH - bh) / 2;
            string lab = layoutMode ? "DONE" : "EDIT LAYOUT";
            float bw = BtnW(lab, u * 0.9f), bx = W - m - bw;
            if (page == "" || layoutMode)
                Btn("info:layout", bx, by, bw, bh, lab, layoutMode ? Accent : Line, layoutMode ? Accent : Bg, layoutMode ? Bg : Txt, u * 0.9f);
            if (embedded && !layoutMode)
            {
                float hw = BtnW("SET AS HOME", u * 0.8f);
                OsHomeButton(batch, font, W, H, bx - g * 2 - hw, by, hw, bh, u * 1.15f, "dash", st, v, sk, btns);
            }
        }

        // ---- footer: tips, or (edit layout) the selected tile's controls ----
        var fb = new List<(string Id, string Label, ColorSRGB Col, bool On)>();   // Col: edge and text colour
        if (layoutMode)
        {
            if (selected >= 0)
            {
                var t = info.Tiles[selected];
                if (!info.Full)
                {
                    fb.Add(($"info:do:move:{selected}:-1", "< MOVE", Line, false));
                    fb.Add(($"info:do:move:{selected}:1", "MOVE >", Line, false));
                    fb.Add(($"info:do:size:{selected}", $"SIZE {t.W}x{t.H}", Line, false));
                }
                fb.Add((setting >= 0 ? $"info:done:{selected}" : $"info:page:set:{selected}", setting >= 0 ? "CLOSE SETTINGS" : "SETTINGS", Accent, setting >= 0));
                fb.Add((AnyScreen.AskOf(key) == $"info:do:del:{selected}" ? $"info:do:del:{selected}" : $"ask:info:do:del:{selected}",
                        AnyScreen.AskOf(key) == $"info:do:del:{selected}" ? "CONFIRM REMOVE" : "REMOVE", Bad, false));
            }
            fb.Add(("|", "", Line, false));   // right-hand group
            fb.Add(("info:page:add:l", info.Full ? "CHANGE TILE" : "+ ADD TILE", Accent, false));
            fb.Add(("info:do:layout:" + (info.Full ? "widgets" : "full"), info.Full ? "MODE: FULLSCREEN" : "MODE: WIDGETS", Line, false));
            fb.Add((AnyScreen.AskOf(key) == "info:do:reset" ? "info:do:reset" : "ask:info:do:reset", AnyScreen.AskOf(key) == "info:do:reset" ? "CONFIRM CLEAR" : "CLEAR ALL", Bad, false));
        }
        float fu = u * 0.85f, fbh = rowH * 0.85f;
        // lay the footer buttons out in as many rows as they need
        var placed = new List<(float X, int Row, float W, int I)>();
        int frows = 1;
        if (fb.Count > 0)
        {
            float fx = m; int row = 0;
            int split = fb.FindIndex(b => b.Id == "|");
            float rightW = fb.Skip(split + 1).Sum(b => BtnW(b.Label, fu) + g);
            for (int k = 0; k < fb.Count; k++)
            {
                if (k == split)
                {
                    // right group: same row, pushed right, if it fits; else a new row
                    if (fx + rightW > W - m) { row++; }
                    fx = W - m - rightW + g;
                    continue;
                }
                float bw = BtnW(fb[k].Label, fu);
                if (fx + bw > W - m && fx > m) { row++; fx = m; }
                placed.Add((fx, row, bw, k));
                fx += bw + g;
            }
            frows = row + 1;
        }
        float footH = fb.Count > 0 ? frows * (fbh + g) + g : u * 1.6f;
        float fy = H - footH;
        Fill(batch, 0, fy, W, footH, Panel);
        Fill(batch, 0, fy, W, Math.Max(1, rule * 0.5f), Line);
        if (fb.Count > 0)
            foreach (var (x, row, bw, k) in placed)
            {
                var b = fb[k];
                Btn(b.Id, x, fy + g + row * (fbh + g), bw, fbh, b.Label, b.Col, b.On ? b.Col : Bg, b.On ? Bg : b.Label.StartsWith("<") || b.Label.StartsWith("MOVE") || b.Label.StartsWith("SIZE") || b.Label.StartsWith("MODE") ? Txt : b.Col, fu);
            }
        else
        {
            string tips = v.Status != "" ? v.Status.ToUpperInvariant()
                : AnyScreen.TypingKey == key ? "TYPE A NAME     BACKSPACE  DELETE     ENTER  DONE     ESC  CLEAR"
                : page.StartsWith("add") ? "CLICK  ADD THIS TILE     RIGHT CLICK  BACK"
                : page.StartsWith("zoom:") ? "RIGHT CLICK  BACK TO THE DASHBOARD"
                : info.Empty && info.Tiles.Count == 0 ? "CLICK  CHOOSE A LAYOUT"
                : "CLICK TILE  FULLSCREEN     EDIT LAYOUT  ARRANGE AND SET UP TILES     WHEEL  SCROLL";
            TextFit(batch, font, tips, W / 2, fy + (footH - u * 0.75f) / 2, u * 0.75f, v.Status != "" ? Warn : Muted, W - 2 * m, 1);
        }

        float top = barY + barH + m * 0.6f, bottom = fy - m * 0.5f;
        float ax = m, aw = W - 2 * m, ay = top, ah = bottom - top;

        // ---- a tile's content ----
        void DrawTile(int i, float x, float y, float w, float h, bool big)
        {
            var t = info.Tiles[i];
            var d = i < info.Data.Count ? info.Data[i] : new InfoTileData(0, 0, new(), null, new());
            float tu = big ? u * 1.25f : u, pad = tu * 0.45f;
            Fill(batch, x, y, w, h, Panel);
            string filt = t.Type != "" ? t.Type : t.Search != "" ? "\"" + t.Search + "\"" : t.Kind == "prod" ? "ALL MACHINES" : "ALL BLOCKS";
            var shownItems = t.Kind == "count" ? d.Items.Where(it => !Hidden(t, it.Id)).ToList() : d.Items;
            string count = t.Kind == "prod" ? $"{d.Machines?.Count(mm => mm.Level == 0) ?? 0} WORKING"
                         : t.Kind == "count" ? $"{shownItems.Count} ITEMS" : $"{d.Blocks} BLOCKS";
            float cw0 = TextW(font, count, tu * 0.75f);
            TextFit(batch, font, $"{InfoLabel(t.Kind)}  //  {filt}".ToUpperInvariant(), x + pad, y + pad * 0.6f, tu * 0.85f, Accent, w - 3 * pad - cw0);
            TextFit(batch, font, count, x + w - pad, y + pad * 0.6f + tu * 0.05f, tu * 0.75f, Muted, cw0 + 1, 2);
            float cy = y + pad * 0.6f + tu * 1.35f, ch = y + h - pad * 0.4f - cy, cw = w - 2 * pad, cx = x + pad;
            int cols = w > tu * 30 ? 2 : 1;
            float colW = (cw - (cols - 1) * pad) / cols;
            float rh = tu * 1.55f;
            void Rows(int n, Action<int, float, float, float> draw)
            {
                int perCol = Math.Max(1, (int)(ch / rh));
                int fit = perCol * cols;
                if (n > fit) fit = Math.Max(1, fit - 1);   // keep a line for "+N MORE"
                for (int k = 0; k < n && k < fit; k++) draw(k, cx + k / perCol * (colW + pad), cy + k % perCol * rh, colW);
                if (n > fit) TextFit(batch, font, $"+{n - fit} MORE", x + w - pad, y + h - pad * 0.4f - tu * 0.75f, tu * 0.65f, Muted, w * 0.4f, 2);
            }
            // one row: icon, name (cut), value on the right
            void ItemRow(float rx, float ry, float rw, string? icon, string name, string value, ColorSRGB vcol, double? bar = null)
            {
                float ix = 0;
                if (icon != null && Tuning.Current.ShowIcons && IconOf(icon) is { } ic) { Image(batch, ic, rx, ry + rh * 0.05f, rh * 0.85f, rh * 0.85f, name); ix = rh; }
                float vw = Math.Min(TextW(font, value, tu * 0.9f), rw * 0.45f);
                TextFit(batch, font, name, rx + ix, ry + (rh - tu * 0.9f) / 2 - (bar != null ? rh * 0.12f : 0), tu * 0.9f, Txt, rw - ix - vw - pad);
                TextFit(batch, font, value, rx + rw, ry + (rh - tu * 0.9f) / 2 - (bar != null ? rh * 0.12f : 0), tu * 0.9f, vcol, vw + 1, 2);
                if (bar is { } f) Bar(rx + ix, ry + rh * 0.74f, rw - ix, rh * 0.12f, f, vcol);
            }
            switch (t.Kind)
            {
                case "cargo":
                {
                    if (t.Has("bar"))
                    {
                        string pc = $"{d.Fill * 100:0}%";
                        float pw = TextW(font, pc, tu * 1.5f);
                        Text(batch, font, pc, cx, cy, tu * 1.5f, d.Fill > 0.9 ? Warn : Txt, false);
                        Bar(cx + pw + pad, cy + tu * 0.55f, cw - pw - pad, tu * 0.45f, d.Fill, d.Fill > 0.9 ? Warn : Accent);
                        cy += tu * 2.0f; ch -= tu * 2.0f;
                    }
                    if (t.Has("items"))
                    {
                        if (d.Items.Count == 0) TextFit(batch, font, "EMPTY", cx, cy, tu * 0.8f, Muted, cw);
                        Rows(d.Items.Count, (k, rx, ry, rw) => ItemRow(rx, ry, rw, d.Items[k].Id, d.Items[k].Name.ToUpperInvariant(), Amount(d.Items[k].Amount), Good));
                    }
                    break;
                }
                case "prod":
                {
                    var ms = d.Machines ?? new();
                    if (ms.Count == 0) TextFit(batch, font, "NO MACHINES MATCH", cx, cy, tu * 0.8f, Muted, cw);
                    Rows(ms.Count, (k, rx, ry, rw) =>
                    {
                        var mm = ms[k];
                        var col = mm.Level switch { 0 => Good, 1 => Warn, 2 => Bad, _ => Muted };
                        string name = mm.Name.ToUpperInvariant() + (mm.Product != null ? "  " + mm.Product.ToUpperInvariant() : "");
                        ItemRow(rx, ry, rw, mm.ItemId, name, mm.State, col, mm.Level == 0 ? mm.Progress : null);
                    });
                    break;
                }
                case "count":
                {
                    if (shownItems.Count == 0) TextFit(batch, font, d.Items.Count == 0 ? "NO ITEMS IN THESE BLOCKS" : "EVERY ITEM IS HIDDEN", cx, cy, tu * 0.8f, Muted, cw);
                    // short of target first, then by name
                    var rows = shownItems.OrderBy(it => TargetOf(t, it.Id) > 0 && it.Amount < TargetOf(t, it.Id) ? 0 : 1).ThenBy(it => it.Name).ToList();
                    Rows(rows.Count, (k, rx, ry, rw) =>
                    {
                        var it = rows[k];
                        double target = TargetOf(t, it.Id);
                        bool shortOf = target > 0 && it.Amount < target;
                        string amt = target > 0 ? $"{Amount(it.Amount)} / {Amount(target)}" : Amount(it.Amount);
                        ItemRow(rx, ry, rw, it.Id, it.Name.ToUpperInvariant(), amt, shortOf ? Bad : Good, t.Has("bar") && target > 0 ? it.Amount / target : null);
                    });
                    break;
                }
            }
        }

        // ---- a tile's settings, drawn inside the tile ----
        void DrawSettings(int i, float x, float y, float w, float h)
        {
            var t = info.Tiles[i];
            var d = i < info.Data.Count ? info.Data[i] : new InfoTileData(0, 0, new(), null, new());
            float pad = u * 0.5f, fh = rowH * 0.85f, lx = x + pad, lw = w - 2 * pad;
            Fill(batch, x, y, w, h, Panel);
            Outline(x, y, w, h, Accent, rule);
            float yy = y + pad;
            TextFit(batch, font, $"{InfoLabel(t.Kind)}  //  SETTINGS", lx, yy, u, Accent, lw);
            yy += u * 1.5f;
            bool wide = lw > u * 34;
            float lab = TextW(font, "MATCHES", u * 0.8f) + pad;

            // search
            float sw = wide ? lw * 0.42f : lw;
            TextFit(batch, font, "SEARCH", lx, yy + (fh - u * 0.8f) / 2, u * 0.8f, Muted, lab);
            {
                string q = AnyScreen.HasSearch(key) ? AnyScreen.SearchOf(key) : t.Search;
                bool typing = AnyScreen.TypingKey == key, hov = v.Hover == "filt:search";
                float sx = lx + lab, sww = sw - lab;
                Fill(batch, sx, yy, sww, fh, typing ? Accent : hov ? Hover : Line);
                float bd = Math.Max(1.5f, fh * 0.05f);
                Fill(batch, sx + bd, yy + bd, sww - 2 * bd, fh - 2 * bd, Bg);
                TextFit(batch, font, q == "" && !typing ? "ANY NAME..." : q.ToUpperInvariant() + (typing ? "_" : ""), sx + fh * 0.3f, yy + (fh - u) / 2, u, q == "" && !typing ? Muted : Txt, sww - fh * 0.6f);
                btns.Add(new AnyScreen.Btn("filt:search", sx / W, yy / H, sww / W, fh / H));
            }
            // type
            float tx0 = wide ? lx + sw + pad * 2 : lx, tw0 = wide ? lw * 0.36f : lw;
            if (!wide) yy += fh + g;
            if (!wide) TextFit(batch, font, "TYPE", lx, yy + (fh - u * 0.8f) / 2, u * 0.8f, Muted, lab);
            float tbx = wide ? tx0 : lx + lab, tbw = wide ? tw0 : lw - lab;
            Btn($"info:do:type:{i}:-1", tbx, yy, fh, fh, "<", Line, Panel, Txt);
            TextFit(batch, font, t.Type == "" ? "ALL TYPES" : t.Type.ToUpperInvariant(), tbx + tbw / 2, yy + (fh - u * 0.9f) / 2, u * 0.9f, t.Type == "" ? Muted : Accent, tbw - 2.4f * fh, 1);
            Btn($"info:do:type:{i}:1", tbx + tbw - fh, yy, fh, fh, ">", Line, Panel, Txt);
            // matches
            string matches = t.Kind == "prod" ? $"{d.Machines?.Count ?? 0} MACHINES" : $"{d.Blocks} BLOCKS";
            if (wide) TextFit(batch, font, matches, lx + lw, yy + (fh - u * 0.9f) / 2, u * 0.9f, d.Blocks > 0 ? Good : Warn, lw * 0.2f - pad, 2);
            yy += fh + g;
            if (!wide) { TextFit(batch, font, "MATCHES  " + matches, lx, yy, u * 0.85f, d.Blocks > 0 ? Good : Warn, lw); yy += u * 1.4f; }

            // show toggles
            var flags = t.Kind switch
            {
                "cargo" => new[] { ("bar", "FILL BAR"), ("items", "ITEMS") },
                "prod" => new[] { ("idle", "IDLE / OFF") },
                _ => new[] { ("bar", "TARGET BARS") },
            };
            TextFit(batch, font, "SHOW", lx, yy + (fh - u * 0.8f) / 2, u * 0.8f, Muted, lab);
            float fx = lx + lab;
            foreach (var (f, label) in flags)
            {
                bool on = t.Has(f);
                float bw = BtnW(label, u * 0.85f);
                Btn($"info:do:flag:{i}:{f}", fx, yy, bw, fh, label, on ? Accent : Line, on ? Accent : Panel, on ? Bg : Muted, u * 0.85f);
                fx += bw + g;
            }
            yy += fh + g * 2;

            float listY = yy, listH = y + h - pad - listY;
            if (t.Kind == "count")
            {
                // every item: tick = shown (click hides), name, amount, target (click +, right click -)
                TextFit(batch, font, "ITEMS  //  TICK SHOWS IT     TARGET: CLICK +  RIGHT CLICK -  (CTRL x10  SHIFT x100)", lx, listY, u * 0.7f, Accent, lw);
                listY += u * 1.2f; listH -= u * 1.2f;
                float lh = rowH * 0.8f;
                int fit = Math.Max(1, (int)((listH + g * 0.5f) / (lh + g * 0.5f)));
                var all = d.Items;
                int scroll = Math.Clamp(AnyScreen.ScrollOf(key), 0, Math.Max(0, all.Count - fit));
                AnyScreen.SetScroll(key, scroll);
                for (int k = scroll; k < all.Count && k < scroll + fit; k++)
                {
                    var it = all[k];
                    float ry = listY + (k - scroll) * (lh + g * 0.5f);
                    bool shown = !Hidden(t, it.Id);
                    string eid = $"info:do:item:{i}:{it.Id}", tid = $"info:tgt:{i}:{it.Id}";
                    bool eh = v.Hover == eid, th = v.Hover == tid;
                    // tick box
                    Fill(batch, lx, ry, lh, lh, eh ? Hover : Line);
                    Fill(batch, lx + lh * 0.12f, ry + lh * 0.12f, lh * 0.76f, lh * 0.76f, shown ? Accent : Panel);
                    btns.Add(new AnyScreen.Btn(eid, lx / W, ry / H, lh / W, lh / H));
                    float nx = lx + lh + g;
                    if (Tuning.Current.ShowIcons && IconOf(it.Id) is { } ic) { Image(batch, ic, nx, ry, lh, lh, it.Name); nx += lh + g; }
                    double target = TargetOf(t, it.Id);
                    string tgt = target > 0 ? $"TARGET {Amount(target)}" : "NO TARGET";
                    float tbw2 = Math.Min(BtnW("TARGET 00.0K", u * 0.75f), lw * 0.3f), amw = Math.Min(TextW(font, "00.0K", u * 0.9f) + pad, lw * 0.15f);
                    float tbx2 = lx + lw - tbw2;
                    TextFit(batch, font, it.Name.ToUpperInvariant(), nx, ry + (lh - u * 0.9f) / 2, u * 0.9f, shown ? Txt : Muted, tbx2 - amw - nx - pad);
                    TextFit(batch, font, Amount(it.Amount), tbx2 - pad, ry + (lh - u * 0.9f) / 2, u * 0.9f, shown ? Good : Muted, amw, 2);
                    Fill(batch, tbx2, ry, tbw2, lh, th ? Hover : target > 0 ? Accent : Line);
                    Fill(batch, tbx2 + rule * 0.6f, ry + rule * 0.6f, tbw2 - rule * 1.2f, lh - rule * 1.2f, Panel);
                    TextFit(batch, font, tgt, tbx2 + tbw2 / 2, ry + (lh - u * 0.75f) / 2, u * 0.75f, th ? Hover : target > 0 ? Accent : Muted, tbw2 * 0.9f, 1);
                    btns.Add(new AnyScreen.Btn(tid, tbx2 / W, ry / H, tbw2 / W, lh / H));
                }
                if (all.Count == 0) TextFit(batch, font, "NO ITEMS IN THE MATCHING BLOCKS", lx, listY, u * 0.85f, Muted, lw);
                if (all.Count > fit)
                {
                    float bx = x + w - pad * 0.6f, th2 = Math.Max(listH * fit / all.Count, lh);
                    Fill(batch, bx, listY, pad * 0.35f, listH, Bg);
                    Fill(batch, bx, listY + (listH - th2) * scroll / Math.Max(1, all.Count - fit), pad * 0.35f, th2, Line);
                }
            }
            else if (listH > rowH * 2)
            {
                TextFit(batch, font, "PREVIEW", lx, listY, u * 0.7f, Accent, lw);
                DrawTile(i, lx, listY + u * 1.2f, lw, listH - u * 1.2f, false);
            }
        }

        // ---- pages ----
        if (info.Empty && info.Tiles.Count == 0 && page == "")
        {
            // first time: how should this screen be laid out? (side by side on wide screens, stacked on tall ones)
            TextFit(batch, font, "SET UP THIS SCREEN", W / 2, ay, u * 1.4f, Accent, aw, 1);
            bool side = aw > ah;
            float cy0 = ay + u * 2.2f, bw = side ? (aw - g * 3) / 2 : aw, bh = side ? ah - u * 2.2f : (ah - u * 2.2f - g) / 2;
            void Choice(string id, float x, float y, string label, string blurb, bool full)
            {
                bool hov = v.Hover == id;
                Fill(batch, x, y, bw, bh, hov ? Line : Panel);
                float ps = Math.Min(bw, bh) * 0.4f, px0 = x + (bw - ps * 1.4f) / 2, py0 = y + bh * 0.1f, pw = ps * 1.4f, ph = ps, gg = ps * 0.06f;
                if (full) Fill(batch, px0, py0, pw, ph, hov ? Hover : Muted);
                else { Fill(batch, px0, py0, pw / 2 - gg, ph / 2 - gg, hov ? Hover : Muted); Fill(batch, px0 + pw / 2, py0, pw / 2, ph / 2 - gg, hov ? Hover : Muted); Fill(batch, px0, py0 + ph / 2, pw, ph / 2, hov ? Hover : Muted); }
                TextFit(batch, font, label, x + bw / 2, py0 + ph + u * 0.6f, u * 1.3f, hov ? Hover : Txt, bw * 0.9f, 1);
                TextFit(batch, font, blurb, x + bw / 2, py0 + ph + u * 2.2f, u * 0.75f, Muted, bw * 0.9f, 1);
                btns.Add(new AnyScreen.Btn(id, x / W, y / H, bw / W, bh / H));
            }
            Choice("info:do:layout:widgets", ax, cy0, "WIDGETS", "A GRID OF TILES", false);
            if (side) Choice("info:do:layout:full", ax + bw + g * 3, cy0, "FULLSCREEN", "ONE TILE FILLS THE SCREEN", true);
            else Choice("info:do:layout:full", ax, cy0 + bh + g, "FULLSCREEN", "ONE TILE FILLS THE SCREEN", true);
            return;
        }
        if (page.StartsWith("add"))
        {
            TextFit(batch, font, info.Full ? "CHOOSE WHAT THIS SCREEN SHOWS" : "ADD TILE", ax, ay, u * 1.2f, Accent, aw - rowH * 2);
            Btn("info:back", W - m - rowH, ay - u * 0.2f, rowH, rowH, "X", Line, Panel, Muted);
            float y1 = ay + rowH * 1.2f;
            int kc = Math.Clamp((int)(aw / (u * 7)), 2, InfoKinds.Length);
            float ts = (aw - g * (kc - 1)) / kc;
            int krows = (InfoKinds.Length + kc - 1) / kc;
            ts = Math.Min(ts, (ah - rowH * 2.6f - g * (krows - 1)) / krows);
            string? blurb = null;
            for (int k = 0; k < InfoKinds.Length; k++)
            {
                var kd = InfoKinds[k];
                float tx = ax + k % kc * (ts + g), ty = y1 + k / kc * (ts + g);
                string id = "info:do:add:" + kd.Kind;
                bool hov = kd.Ready && v.Hover == id;
                if (hov) blurb = kd.Blurb;
                Fill(batch, tx, ty, ts, ts, hov ? Line : Panel);
                Glyph(kd.Kind, tx + ts * 0.3f, ty + ts * 0.14f, ts * 0.4f, !kd.Ready ? Line : hov ? Hover : Txt);
                TextFit(batch, font, kd.Label, tx + ts / 2, ty + ts * 0.62f, u * 0.85f, kd.Ready ? (hov ? Hover : Txt) : Line, ts * 0.9f, 1);
                if (!kd.Ready) TextFit(batch, font, "SOON", tx + ts / 2, ty + ts * 0.8f, u * 0.65f, Line, ts * 0.9f, 1);
                if (kd.Ready) btns.Add(new AnyScreen.Btn(id, tx / W, ty / H, ts / W, ts / H));
            }
            float iy = y1 + krows * (ts + g) + g;
            Fill(batch, ax, iy, aw, rowH, Panel);
            TextFit(batch, font, blurb ?? "HOVER A TILE TYPE", ax + u, iy + (rowH - u * 0.85f) / 2, u * 0.85f, blurb != null ? Txt : Muted, aw - 2 * u);
            return;
        }
        if (page.StartsWith("zoom:") && int.TryParse(page[5..], out int zi) && zi < info.Tiles.Count)
        {
            DrawTile(zi, ax, ay, aw, ah, true);
            return;
        }

        // ---- the dashboard: tiles packed into columns that fit the width; rows scroll ----
        int cols = info.Full ? 1 : Math.Clamp((int)(aw / (u * 11)), 1, 4);
        float cw = (aw - (cols - 1) * g) / cols, chh = u * 5f;
        int vis = Math.Max(1, (int)((ah + g) / (chh + g)));                 // cell rows that fit on screen
        if (info.Full) { chh = ah; vis = 1; }
        var used = new List<bool[]>();
        bool Free(int c, int r, int w, int h)
        {
            for (int b = 0; b < h; b++) { while (used.Count <= r + b) used.Add(new bool[cols]); for (int a = 0; a < w; a++) if (used[r + b][c + a]) return false; }
            return true;
        }
        (int C, int R) Place(int w, int h)
        {
            for (int r = 0; ; r++)
                for (int c = 0; c + w <= cols; c++)
                    if (Free(c, r, w, h)) { for (int b = 0; b < h; b++) for (int a = 0; a < w; a++) used[r + b][c + a] = true; return (c, r); }
        }
        var spots = new List<(int I, int C, int R, int Wc, int Hc)>();
        int setRows = Math.Clamp((int)Math.Ceiling((u * 17) / (chh + g)), 2, Math.Max(2, vis));
        for (int i = 0; i < info.Tiles.Count && (!info.Full || i == 0); i++)
        {
            var t = info.Tiles[i];
            int wc = info.Full ? 1 : Math.Min(t.W, cols), hc = info.Full ? 1 : Math.Min(t.H, vis);
            if (i == setting && !info.Full) { wc = cols; hc = Math.Max(hc, setRows); }   // settings open: the tile grows to the full width
            var (c, r) = Place(wc, hc);
            spots.Add((i, c, r, wc, hc));
        }
        (int C, int R)? addSpot = !info.Full && (layoutMode || info.Tiles.Count == 0) ? Place(1, 1) : null;
        int totalRows = Math.Max(1, used.Count);
        int scroll = 0;
        if (setting >= 0) scroll = spots.First(s => s.I == setting).R;   // keep the open settings in view
        else
        {
            scroll = Math.Clamp(AnyScreen.ScrollOf(key), 0, Math.Max(0, totalRows - vis));
            AnyScreen.SetScroll(key, scroll);
        }
        float CellX(int c) => ax + c * (cw + g);
        float CellY(int r) => ay + (r - scroll) * (chh + g);
        bool OnScreen(int r, int h) => r >= scroll && r + h <= scroll + vis;

        foreach (var (i, c, r, wc, hc) in spots)
        {
            if (!OnScreen(r, hc)) continue;
            float x = CellX(c), y = CellY(r), w = wc * cw + (wc - 1) * g, h = hc * chh + (hc - 1) * g;
            if (i == setting) { DrawSettings(i, x, y, w, h); continue; }
            DrawTile(i, x, y, w, h, info.Full);
            if (layoutMode)
            {
                if (i == selected) Outline(x, y, w, h, Accent, rule);
                else
                {
                    Fill(batch, x, y, w, h, Hex(sk.Bg, 0.45f));   // others dim while one is selected / edited
                    if (v.Hover == "info:page:layout:" + i) Outline(x, y, w, h, Hover, rule);
                }
                btns.Add(new AnyScreen.Btn(i == selected ? $"info:page:set:{i}" : "info:page:layout:" + i, x / W, y / H, w / W, h / H));
            }
            else
            {
                if (v.Hover == "info:zoom:" + i) Outline(x, y, w, h, Hover, rule);
                if (!info.Full) btns.Add(new AnyScreen.Btn("info:zoom:" + i, x / W, y / H, w / W, h / H));
            }
        }
        if (addSpot is { } ad && OnScreen(ad.R, 1))
        {
            float x = CellX(ad.C), y = CellY(ad.R);
            bool hov = v.Hover == "info:page:add:l";
            Fill(batch, x, y, cw, chh, hov ? Line : Panel);
            Plus(x + cw / 2, y + chh * 0.4f, Math.Min(cw, chh) * 0.3f, hov ? Hover : Muted);
            TextFit(batch, font, "ADD TILE", x + cw / 2, y + chh * 0.72f, u * 0.85f, hov ? Hover : Muted, cw * 0.9f, 1);
            btns.Add(new AnyScreen.Btn(layoutMode ? "info:page:add:l" : "info:page:add", x / W, y / H, cw / W, chh / H));
        }
        if (info.Full && info.Tiles.Count == 0)
        {
            bool hov = v.Hover == "info:page:add";
            Fill(batch, ax, ay, aw, ah, hov ? Line : Panel);
            Plus(W / 2, ay + ah * 0.42f, Math.Min(aw, ah) * 0.25f, hov ? Hover : Muted);
            TextFit(batch, font, "CHOOSE WHAT THIS SCREEN SHOWS", W / 2, ay + ah * 0.68f, u, hov ? Hover : Muted, aw, 1);
            btns.Add(new AnyScreen.Btn("info:page:add", ax / W, ay / H, aw / W, ah / H));
        }
        // scroll bar when the tiles run past the screen
        if (setting < 0 && totalRows > vis)
        {
            float bx = W - m * 0.7f, th = Math.Max(ah * vis / totalRows, rowH);
            Fill(batch, bx, ay, m * 0.4f, ah, Panel);
            Fill(batch, bx, ay + (ah - th) * scroll / Math.Max(1, totalRows - vis), m * 0.4f, th, Line);
        }
    }
}
