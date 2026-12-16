using Keen.VRage.Library.Mathematics;
using Keen.VRage.Render.Contracts;
using Keen.VRage.UI.Shared;

namespace SE2Touchscreen.Game;

internal static partial class Hooks
{
    // InfoView, part: a widget's settings page
    private sealed partial class InfoView
    {
        // ---- a tile's settings page ----
        void DrawSettings(int i, float x, float y, float w, float h)
        {
            var t = info.Tiles[i];
            var d = i < info.Data.Count ? info.Data[i] : new InfoTileData(0, 0, new(), null, new());
            // the mockup's settings: no box - rows on the screen, a line under each, a label column on the left
            float pad = u * 0.5f, fh = rowH * 0.8f, lx = x, lw = w - pad;
            float yy = y;
            bool wide = lw > u * 34;
            float lab = Math.Min(lw * 0.26f, u * 8.5f);
            string? typingField = AnyScreen.TypeFieldOf(key);
            // a text box: click to type, ENTER (or a click elsewhere) saves, ESC clears, right click cancels
            void Field(string field, float fx, float fy, float fw, float fhh, string value, string placeholder, float ts, int align = 0)
            {
                string id = "info:type:" + field;
                bool typing = typingField == field, hov = v.Hover == id;
                Fill(batch, fx, fy, fw, fhh, typing ? Accent : hov ? Hover : Line);
                float bd = Math.Max(1.5f, fhh * 0.05f);
                Fill(batch, fx + bd, fy + bd, fw - 2 * bd, fhh - 2 * bd, Bg);
                string shown = typing ? AnyScreen.TypeShown : value;
                bool empty = !typing && value == "";
                float tx = align == 1 ? fx + fw / 2 : fx + fhh * 0.3f;
                TextFit(batch, font, empty ? placeholder : shown.ToUpperInvariant(), tx, fy + (fhh - ts) / 2, ts, empty ? Muted : typing ? Accent : Txt, fw - fhh * 0.6f, align);
                btns.Add(new AnyScreen.Btn(id, fx / W, fy / H, fw / W, fhh / H));
            }

            // the whole page scrolls: the wheel first moves past the rows at the top (one at a time), then the list
            int pageScroll = AnyScreen.ScrollOf(key), rowNo = 0;
            void RowEnd() { yy += fh + u * 0.3f; Fill(batch, lx, yy, lw, Math.Max(1, rule * 0.5f), Line); yy += u * 0.3f + Math.Max(1, rule * 0.5f); }
            bool Row() => rowNo++ >= pageScroll;
            // proof 31b: VISUAL (list / gauge / graph) and, for graphs, the time RANGE - their own rows
            void Choice(string label, (string Act, string Text, bool On)[] opts, string note = "")
            {
                if (!Row()) return;
                TextFit(batch, font, label, lx, yy + (fh - u * 0.75f) / 2, u * 0.75f, Muted, lab - u * 0.3f);
                float ox = lx + lab;
                foreach (var (act, text, on) in opts)
                {
                    float bw2 = BtnW(text, u * 0.85f);
                    if (ox + bw2 > lx + lw + 0.5f) break;   // no room left on the row
                    Btn($"info:do:{act}", ox, yy, bw2, fh, text, on ? Accent : Line, on ? Accent : Bg, on ? Bg : Txt, u * 0.85f);
                    ox += bw2 + g;
                }
                if (note != "") TextFit(batch, font, note, ox + g, yy + (fh - u * 0.6f) / 2, u * 0.6f, Muted, lx + lw - ox - g);
                RowEnd();
            }
            // card 2 (Rikki): this page holds the DATA choices only (what the widget reads); its name, look and size are
            // set from the right-click menu, where the change shows at once
            yy += u * 0.3f;
            if (Row())
            {
                TextFit(batch, font, "NAME, LOOK AND SIZE: RIGHT-CLICK THE WIDGET", lx, yy + (fh - u * 0.7f) / 2, u * 0.7f, Muted, lw);
                RowEnd();
            }
            // NOTICE BOARD: its TEXT (no blocks to find)
            var sheet = WidgetKinds.Of(t.Kind);   // which options this kind has (WidgetKinds.cs): the menu asks the same
            bool noBlocks = !sheet.Has(WidgetOption.FindBy);
            if (t.Kind is "twr" or "cmass") Choice("LIFT WITH", new[] { (t.Has("main") ? $"flag:{i}:main" : "noop", "BELLY (UP)", !t.Has("main")), (!t.Has("main") ? $"flag:{i}:main" : "noop", "MAIN (FORWARD)", t.Has("main")) });
            if (t.Kind == "notice" && Row())
            {
                TextFit(batch, font, "TEXT", lx, yy + (fh - u * 0.75f) / 2, u * 0.75f, Muted, lab - u * 0.3f);
                Field($"note:{i}", lx + lab, yy, lw - lab, fh, NoteText(t), "WRITE A NOTICE", u);
                RowEnd();
            }

            // card 6 (Rikki 2026-12-14): INCLUDE - which parts of the system the widget reads besides its own grid (a
            // part left out takes the grids hanging from it along)
            if (!noBlocks)
                Choice("INCLUDE", new[] { ("noop", "THIS GRID", true), ($"flag:{i}:nosub", "SUB GRIDS", !t.Has("nosub")),
                    ($"flag:{i}:dock", "DOCKED", t.Has("dock")), ($"flag:{i}:mag", "MAG LOCKED", t.Has("mag")) });

            // FIND BY (from the mockup): what one row is - a GRID (the tree: sub grids and docked ships under the grid
            // they hang from), a block GROUP, or a BLOCK; the name box filters blocks (GROUP: group names)
            string matches = t.Kind == "prod" ? $"{d.Machines?.Count ?? 0} MACHINES" : $"{d.Blocks} BLOCKS";
            char by = t.Has("fgrid") ? 'g' : t.Has("fr") ? 'r' : 'b';
            // ITEM FINDER: no TEXT FILTER row (Rikki); its third choice is ITEM, the name box the item to find
            var findOpts = new[] { ($"find:{i}:grid", "GRID", by == 'g'), ($"find:{i}:r", "GROUP", by == 'r'), ($"find:{i}:b", t.Kind == "finder" ? "ITEM" : "BLOCK", by == 'b') };
            if (noBlocks) { }
            else if (Row())
            {
                // GROUP / BLOCK: the name box on the same row as the FIND BY chips (below them when the row is too narrow)
                TextFit(batch, font, "FIND BY", lx, yy + (fh - u * 0.75f) / 2, u * 0.75f, Muted, lab - u * 0.3f);
                float ox = lx + lab;
                foreach (var (act, text, on) in findOpts)
                {
                    float bw2 = BtnW(text, u * 0.85f);
                    Btn($"info:do:{act}", ox, yy, bw2, fh, text, on ? Accent : Line, on ? Accent : Bg, on ? Bg : Txt, u * 0.85f);
                    ox += bw2 + g;
                }
                ox += g;
                if (lx + lw - ox < u * 9) { yy += fh + g; ox = lx + lab; }
                Field($"search:{i}", ox, yy, lx + lw - ox, fh, t.Search, by == 'r' ? "ANY GROUP NAME..." : t.Kind == "finder" ? "ANY ITEM NAME..." : t.Kind == "prod" ? "ANY MACHINE NAME..." : "ANY BLOCK NAME...", u);
                RowEnd();
            }
            // ITEM COUNT keeps its item category, TANKS its gas: a TYPE row
            if (t.Kind is "count" or "gas" && Row())
            {
                TextFit(batch, font, t.Kind == "count" ? "CATEGORY" : "TYPE", lx, yy + (fh - u * 0.75f) / 2, u * 0.75f, Muted, lab - u * 0.3f);
                float tbx = lx + lab, tbw = Math.Min(lw - lab, u * 18);
                Btn($"info:do:type:{i}:-1", tbx, yy, fh, fh, "<", Line, Panel, Txt);
                TextFit(batch, font, t.Type == "" ? (t.Kind == "count" ? "ALL CATEGORIES" : "ALL TYPES") : t.Type.ToUpperInvariant(), tbx + tbw / 2, yy + (fh - u * 0.9f) / 2, u * 0.9f, t.Type == "" ? Muted : Accent, tbw - 2.4f * fh, 1);
                Btn($"info:do:type:{i}:1", tbx + tbw - fh, yy, fh, fh, ">", Line, Panel, Txt);
                RowEnd();
            }
            // ALL = every match; SELECT = only the blocks ticked in the list below
            bool picking = t.Selecting;
            if (sheet.Has(WidgetOption.Select))
                Choice("ON THE WIDGET", new[] { (picking ? $"flag:{i}:pick" : "noop", "ALL", !picking), (!picking ? $"flag:{i}:pick" : "noop", "SELECT", picking) },
                    picking ? "TICKED ONES STAY ON TOP  ·  FILTER AGAIN TO ADD MORE" : "EVERY MATCH, NEW ONES TOO");

            // show toggles
            var flags = t.Kind switch
            {
                "cargo" => new[] { ("!nobars", "PROGRESS BARS"), ("!amt", "AS %"), ("tanks", "TANKS") },
                "prod" => new[] { ("idle", "IDLE / OFF") },
                "power" => new[] { ("!nogen", "GENERATORS"), ("!nobat", "BATTERIES"), ("use", "CONSUMERS") },
                "battery" or "flow" => Array.Empty<(string, string)>(),
                "monitor" => Hooks.MonFields.Select(m => (m.Default ? "!" + m.Flag : m.Flag, m.Label)).ToArray(),
                "alerts" => Hooks.AlertSources.Select(m => ("!" + m.Flag, m.Label)).ToArray(),
                "reserves" => new[] { ("!nopwr", "POWER"), ("!noh2", "HYDROGEN"), ("!noo2", "OXYGEN") },
                "short" => new[] { ("!nomax", "OVER MAX") },
                "flight" => Hooks.FlightMetrics.Select(m => (m.Default ? "!" + m.Flag : m.Flag, m.Label)).ToArray(),
                "twr" => Hooks.TwrMetrics.Select(m => (m.Default ? "!" + m.Flag : m.Flag, m.Label)).ToArray(),
                "docked" => new[] { ("!nopwr", "POWER"), ("!noh2", "HYDROGEN"), ("!noo2", "OXYGEN"), ("!noice", "ICE"), ("!noammo", "AMMO") },
                "gas" => new[] { ("!nobars", "PROGRESS BARS"), ("!amt", "AS %") },
                "damage" => new[] { ("off", "OFF / NOT WORKING") },
                "mjob" => Hooks.JobParts.Select(m => (m.Default ? "!" + m.Flag : m.Flag, m.Label)).ToArray(),
                "switch" or "door" or "conn" or "battmode" or "tankmode" or "light" or "mneeds" or "msrc" or "mmode" or "mpower" or "mpick" or "mqueue" => Array.Empty<(string, string)>(),
                _ => new[] { ("quota", "QUOTA"), ("bar", "QUOTA BARS"), ("pct", "AS %") },
            };
            if (t.Kind == "switch")
                Choice("ASK FIRST", new[] { (t.Has("ask") ? $"flag:{i}:ask" : "noop", "NO", !t.Has("ask")), (!t.Has("ask") ? $"flag:{i}:ask" : "noop", "YES", t.Has("ask")) });
            if (sheet.Has(WidgetOption.Buttons) && sheet.Has(WidgetOption.FindBy))   // buttons for the blocks it found
                Choice("BUTTONS", new[] { ($"bmode:{i}:each", "EACH BLOCK", t.Has("bEach")), ($"bmode:{i}:group", "PER GROUP", !t.Has("bEach") && !t.Has("bOne")), ($"bmode:{i}:one", "ONE BUTTON", t.Has("bOne")) });
            if (t.Kind == "battery") Choice("READ", new[] { (t.Has("flow") ? $"flag:{i}:flow" : "noop", "LEVEL", !t.Has("flow")), (!t.Has("flow") ? $"flag:{i}:flow" : "noop", "FLOW IN / OUT", t.Has("flow")) });
            if (flags.Length > 0 && Row())
            {
            TextFit(batch, font, "SHOW", lx, yy + (fh - u * 0.75f) / 2, u * 0.75f, Muted, lab - u * 0.3f);
            float fx = lx + lab;
            foreach (var (f0, label) in flags)
            {
                // "!flag": the toggle is ON while the flag is NOT set (so older widgets keep their look)
                bool inv = f0.StartsWith("!"); string f = inv ? f0[1..] : f0;
                bool on = inv ? !t.Has(f) : t.Has(f);
                float bw = BtnW(label, u * 0.85f);
                if (fx + bw > lx + lw + 0.5f && fx > lx + lab) { yy += fh + g; fx = lx + lab; }   // many chips: wrap to a new line
                Btn($"info:do:flag:{i}:{f}", fx, yy, bw, fh, label, on ? Accent : Line, on ? Accent : Bg, on ? Bg : Txt, u * 0.85f);
                fx += bw + g;
            }
            RowEnd();
            }
            int formRows = rowNo;   // rows at the top the wheel can scroll past

            float listY = yy, listH = y + h - pad - listY;
            if (t.Kind == "count")
            {
                // proof 26b: every item is shown; hover a row for HIDE (SHOW on hidden ones, which sit dimmed at the end).
                // QUOTA is the whole grid's wanted amount: click it and type a number, or turn the wheel over it.
                TextFit(batch, font, "HOVER A ROW TO HIDE IT     QUOTA (WHOLE GRID): CLICK AND TYPE, OR WHEEL UP / DOWN", lx, listY, u * 0.7f, Accent, lw);
                listY += u * 1.2f; listH -= u * 1.2f;
                float lh = rowH * 0.8f, step = lh + g * 0.4f;
                // rows: a category heading (Id null) where the category changes, then its items; hidden items last
                var rows = new List<(string? Cat, PanelItem? It)>();
                string? lastCat = null;
                foreach (var it in d.Items.Where(z => !t.IsHidden(z.Id)).Concat(d.Items.Where(z => t.IsHidden(z.Id))))
                {
                    string cat = t.IsHidden(it.Id) ? "HIDDEN" : ItemCat(it.Id);
                    if (cat != lastCat) { rows.Add((cat, null)); lastCat = cat; }
                    rows.Add((null, it));
                }
                int fit = Math.Max(1, (int)((listH + g * 0.4f) / step));
                int scroll = Math.Clamp(pageScroll - formRows, 0, Math.Max(0, rows.Count - fit));
                AnyScreen.SetScroll(key, Math.Min(pageScroll, formRows) + scroll);
                float qw = Math.Min(BtnW("QUOTA 000000", u * 0.8f), lw * 0.3f), hw = Math.Min(BtnW("SHOW", u * 0.8f), lw * 0.15f);
                float amw = Math.Min(TextW(font, "00.0K", u * 0.9f) + pad, lw * 0.15f);
                for (int k = scroll; k < rows.Count && k < scroll + fit; k++)
                {
                    float ry = listY + (k - scroll) * step;
                    if (rows[k].It is not { } it)
                    {
                        TextFit(batch, font, rows[k].Cat!, lx, ry + (lh - u * 0.75f) / 2 + lh * 0.15f, u * 0.75f, Accent, lw * 0.5f);
                        Fill(batch, lx, ry + lh - rule * 0.5f, lw, Math.Max(1, rule * 0.4f), Line);
                        continue;
                    }
                    bool shown = !t.IsHidden(it.Id);
                    string rid = $"info:row:{i}:{k}", hid = $"info:do:item:{i}:{it.Id}", qf = $"quota:{i}:{it.Id}";
                    bool rowHov = v.Hover == rid || v.Hover == hid || v.Hover == "info:type:" + qf;
                    float qx = lx + lw - qw, hx = qx - g - hw;
                    if (rowHov) Fill(batch, lx - pad * 0.3f, ry, lw + pad * 0.6f, lh, Line);
                    // quota field and HIDE / SHOW first: the first button under the pointer wins over the row
                    double q = Quota(it.Id);
                    Field(qf, qx, ry, qw, lh, q > 0 ? $"QUOTA {q:0}" : "", "NO QUOTA", u * 0.8f, 1);
                    if (rowHov || !shown)
                        Btn(hid, hx, ry, hw, lh, shown ? "HIDE" : "SHOW", shown ? Bad : Accent, Panel, shown ? Bad : Accent, u * 0.8f);
                    btns.Add(new AnyScreen.Btn(rid, (lx - pad * 0.3f) / W, ry / H, (lw + pad * 0.6f) / W, lh / H));
                    float nx = lx;
                    if (Tuning.Current.ShowIcons && IconOf(it.Id) is { } ic) { Image(batch, ic, nx, ry, lh, lh, it.Name); nx += lh + g; }
                    bool shortOf = q > 0 && it.Amount < q;
                    TextFit(batch, font, it.Name.ToUpperInvariant(), nx, ry + (lh - u * 0.9f) / 2, u * 0.9f, shown ? Txt : Muted, hx - amw - nx - pad);
                    TextFit(batch, font, Amount(it.Amount), hx - pad, ry + (lh - u * 0.9f) / 2, u * 0.9f, !shown ? Muted : shortOf ? Bad : Good, amw, 2);
                }
                if (d.Items.Count == 0) TextFit(batch, font, "NO ITEMS IN THE MATCHING BLOCKS", lx, listY, u * 0.85f, Muted, lw);
                if (rows.Count > fit)
                {
                    float bx = x + w - pad * 0.6f, th2 = Math.Max(listH * fit / rows.Count, lh);
                    Fill(batch, bx, listY, pad * 0.35f, listH, Bg);
                    Fill(batch, bx, listY + (listH - th2) * scroll / Math.Max(1, rows.Count - fit), pad * 0.35f, th2, Line);
                }
            }
            else if (!noBlocks)
            {
                // proof 26d: every container / machine; hover a row for HIDE (hidden ones sit dimmed at the end with SHOW)
                // the mockup's match list: a tick, the name, what it is on the right; SELECT keeps the ticked ones on top
                listY += g; listH -= g;
                float lh = rowH * 0.75f, step = lh + g * 0.5f;
                var all = d.Machines ?? new();
                bool Tk(InfoMachine r) => t.IsTicked(r.Id);
                var rows = IsTree(t) ? Unfolded(all)   // the ship tree keeps its order (hidden and unticked rows dim in place)
                         : picking ? all.Where(Tk).Concat(all.Where(r => !Tk(r))).ToList()
                                   : all.Where(r => !t.IsHidden(r.Id)).Concat(all.Where(r => t.IsHidden(r.Id))).ToList();
                // card 6: a folded ship or group row hides the rows under it (those deeper than it, until the next at its level)
                List<InfoMachine> Unfolded(List<InfoMachine> tree)
                {
                    var open = new List<InfoMachine>();
                    int shutAt = -1;
                    foreach (var r in tree)
                    {
                        int dep = TreeName(r.Name).Depth;
                        if (shutAt >= 0 && dep > shutAt) continue;
                        shutAt = IsParentRow(r.Id) && AnyScreen.IsFolded(key, r.Id) ? dep : -1;
                        open.Add(r);
                    }
                    return open;
                }
                // the fold arrow: pointing right when folded shut, down when open
                void FoldArrow(string id, float ax, float ay, float ah, bool shut)
                {
                    float s = u * 0.7f, cx0 = ax + s / 2, cy0 = ay + ah / 2;
                    var c = v.Hover == id ? Hover : Accent;
                    if (shut) Poly(batch, c, new Vector2(cx0 - s * 0.3f, cy0 - s * 0.4f), new Vector2(cx0 + s * 0.35f, cy0), new Vector2(cx0 - s * 0.3f, cy0 + s * 0.4f));
                    else Poly(batch, c, new Vector2(cx0 - s * 0.4f, cy0 - s * 0.3f), new Vector2(cx0 + s * 0.4f, cy0 - s * 0.3f), new Vector2(cx0, cy0 + s * 0.35f));
                    btns.Add(new AnyScreen.Btn(id, ax / W, ay / H, s / W, ah / H));
                }
                int fit = Math.Max(1, (int)((listH + g * 0.4f) / step));
                int scroll = Math.Clamp(pageScroll - formRows, 0, Math.Max(0, rows.Count - fit));
                AnyScreen.SetScroll(key, Math.Min(pageScroll, formRows) + scroll);
                float hw = Math.Min(BtnW("SHOW", u * 0.8f), lw * 0.15f), sw2 = Math.Min(TextW(font, "WAITING: MISSING ITEMS", u * 0.85f), lw * 0.4f);
                for (int k = scroll; k < rows.Count && k < scroll + fit; k++)
                {
                    var r = rows[k];
                    float ry = listY + (k - scroll) * step;
                    bool ticked = t.IsTicked(r.Id);
                    bool shown = picking ? ticked || r.Id == "" || r.Id.StartsWith("sum:") : !t.IsHidden(r.Id);
                    string rid = picking && r.Id != "" && !r.Id.StartsWith("sum:") ? $"info:do:tick:{i}:{r.Id}" : $"info:row:{i}:{k}", hid = $"info:do:item:{i}:{r.Id}";
                    bool rowHov = v.Hover == rid || v.Hover == hid;
                    float hx = lx + lw - hw;
                    Fill(batch, lx, ry, lw, lh, rowHov ? Line : Panel);
                    if (!picking && (rowHov || !shown) && r.Id != "")
                        Btn(hid, hx, ry, hw, lh, shown ? "HIDE" : "SHOW", shown ? Bad : Accent, Panel, shown ? Bad : Accent, u * 0.8f);
                    var (depth, plainName) = TreeName(r.Name);
                    bool tree = IsTree(t), fold = tree && IsParentRow(r.Id);
                    float nx = lx + u * 0.4f + (tree ? u * 1.2f : 0) + depth * u * 1.2f;
                    if (fold) FoldArrow($"fold:{r.Id}", nx - u * 1.15f, ry, lh, AnyScreen.IsFolded(key, r.Id));   // before the row: the arrow wins
                    else if (depth > 0) Elbow(nx, ry, lh, u);
                    btns.Add(new AnyScreen.Btn(rid, (lx - pad * 0.3f) / W, ry / H, (lw + pad * 0.6f) / W, lh / H));
                    if (r.Id != "" && !r.Id.StartsWith("sum:"))
                    {
                        // a tick box (ALL: every match is on, the ticks dimmed)
                        float bs = u * 0.8f, bt = Math.Max(1.5f, rowH * 0.045f);
                        bool on = !picking ? shown : ticked;
                        var tc = on ? (picking ? Accent : Mix(Accent, 0.55f)) : Line;
                        Fill(batch, nx, ry + (lh - bs) / 2, bs, bs, tc);
                        if (!on) Fill(batch, nx + bt, ry + (lh - bs) / 2 + bt, bs - 2 * bt, bs - 2 * bt, Panel);
                        nx += bs + u * 0.5f;
                    }
                    if (r.ItemId != null && Tuning.Current.ShowIcons && IconOf(r.ItemId) is { } ic) { Image(batch, ic, nx, ry, lh, lh, r.Name); nx += lh + g; }
                    var col = !shown ? Muted : t.Kind == "cargo" ? (r.Level == 1 ? Warn : Good) : r.Level switch { 0 => Good, 1 => Warn, 2 => Bad, _ => Muted };
                    TextFit(batch, font, plainName.ToUpperInvariant(), nx, ry + (lh - u * 0.85f) / 2, u * 0.85f, !shown ? Muted : IsParentRow(r.Id) ? Accent : Txt, hx - sw2 - nx - pad * 2);
                    // right: controls say what the block is (TYPE · GRID, or BLOCK GROUP · N BLOCKS); the rest their reading
                    if (WidgetKinds.IsButtons(t.Kind)) TextFit(batch, font, r.Detail, hx - pad, ry + (lh - u * 0.55f) / 2, u * 0.55f, Muted, sw2, 2);
                    else TextFit(batch, font, t.Has("amt") && r.Detail != "" ? r.Detail : r.State, hx - pad, ry + (lh - u * 0.85f) / 2, u * 0.85f, col, sw2, 2);
                }
                if (rows.Count == 0) TextFit(batch, font, "NOTHING MATCHES", lx, listY, u * 0.6f, Muted, lw);
                if (rows.Count > fit)
                {
                    float bx = x + w - pad * 0.6f, th2 = Math.Max(listH * fit / rows.Count, lh);
                    Fill(batch, bx, listY, pad * 0.35f, listH, Bg);
                    Fill(batch, bx, listY + (listH - th2) * scroll / Math.Max(1, rows.Count - fit), pad * 0.35f, th2, Line);
                }
            }
        }
    }
}
