using Keen.VRage.Library.Mathematics;
using Keen.VRage.Render.Contracts;
using Keen.VRage.UI.Shared;

namespace SE2Touchscreen.Game;

internal static partial class Hooks
{
    // InfoView, part: a widget's content (lists, gauges, numbers, graphs, controls)
    private sealed partial class InfoView
    {
        // ---- a widget's content; skip: rows already scrolled past above the screen (the title stays on top) ----
        void DrawTile(int i, float x, float y, float w, float h, int skip = 0)
        {
            var t = info.Tiles[i];
            var d = i < info.Data.Count ? info.Data[i] : new InfoTileData(0, 0, new(), null, new());
            float tu = u, pad = tu * 0.45f;
            if (sk.Decor == Decor.Belter)
            {
                // the mockup's cut corners: top right and bottom left
                float n = Math.Min(tu * 0.8f, Math.Min(w, h) * 0.3f);
                Poly(batch, Panel, new Vector2(x, y), new Vector2(x + w - n, y), new Vector2(x + w, y + n), new Vector2(x + w, y + h), new Vector2(x + n, y + h), new Vector2(x, y + h - n));
            }
            else Fill(batch, x, y, w, h, Panel);
            // step 3: on the dashboard each value (and the header) is its own target: right click it for its menu,
            // a left click still opens the widget. Hovered, it gets a faint patch behind it.
            bool vb = !bare && !layoutMode;
            // panel colour 35% of the way to the line colour: shows on near-black themes (Belter), where a darker patch could not
            var hoverPatch = new ColorSRGB((int)(Panel.R + (Line.R - Panel.R) * 0.35f), (int)(Panel.G + (Line.G - Panel.G) * 0.35f), (int)(Panel.B + (Line.B - Panel.B) * 0.35f), 255);
            void Target(string vkey, float tx, float ty, float tw, float th)
            {
                if (!vb) return;
                string id = $"info:v:{i}:{vkey}";
                if (v.Hover == id) Fill(batch, tx, ty, tw, th, hoverPatch);   // a patch behind what you point at
                btns.Add(new AnyScreen.Btn(id, tx / W, ty / H, tw / W, th / H));
            }
            // the mockup's sub line: where from (SELECT: how many ticked), then the count, joined by  ·
            int nTicked = t.TickedIds.Count();
            bool noFind = !WidgetKinds.Of(t.Kind).Has(WidgetOption.FindBy);   // reads the whole ship: no filter line
            string where = t.Selecting ? $"{nTicked} SELECTED"
                : IncludeLine(t) + (t.Has("fgrid") ? "GRID" : t.Has("fr") ? "GROUP" : "BLOCK") + " \"" + (t.Search != "" ? t.Search.ToUpperInvariant() : "*") + "\"";
            string filt = noFind ? "" : t.Type != "" ? t.Type.ToUpperInvariant() + "  ·  " + where : where;
            bool noHead = t.Has("nohead");   // the mockup: no name = no header
            float cy = y + pad * 0.6f + (noHead ? 0 : tu * HeadK), ch = y + h - pad * 0.4f - cy, cw = w - 2 * pad, cx = x + pad;
            // row text = the LCD's FONT SIZE setting; step 1: PER ROW columns, filled row by row
            float fp = fpx, rt = fp, rh = rt * 1.7f;   // row text, row height
            int pages = 1, pageNo = 0;
            // proof 26g: a widget is as tall as its rows (the dashboard scrolls)
            void Rows(int n, Action<int, float, float, float> draw)
            {
                int cols = PerRow(t, n, false);
                float colW = (cw - (cols - 1) * pad * 1.5f) / cols;
                int perCol = Math.Max(1, (int)((ch + rh * 0.05f) / rh)), lines = (n + cols - 1) / cols;
                int start = Math.Clamp(skip, 0, lines);   // in rows of the widget
                for (int k = start * cols; k < n && k / cols < start + perCol; k++)
                    draw(k, cx + k % cols * (colW + pad * 1.5f), cy + (k / cols - start) * rh, colW);
            }
            // one row: icon, name (cut), value on the right, optional thin bar; highlights on hover when opened
            void ItemRow(int k, float rx, float ry, float rw, string? icon, string name, string value, ColorSRGB vcol, double? bar = null, string id0 = "")
            {
                // step 3: SHOW parts, colour and name from the right-click menu (keyed by the row's id, else its name)
                string vk = InfoTile.Key(id0 != "" ? id0 : name.Trim());
                Target(vk, rx - pad * 0.3f, ry, rw + pad * 0.6f, rh * 0.94f);
                // card 6: on the widget the ship tree stays flat (Rikki: only the settings page steps in); ships and groups
                // in the accent colour
                var nameCol = IsParentRow(id0) ? Accent : Txt;
                name = TreeName(name).Name;
                if (t.ColorOf(vk) is { } vc) vcol = Hex(vc);
                if (t.NameOf(vk) is { } vn) name = vn;
                if (!t.Shows(vk, 'T')) name = "";
                bool centred = bar != null && t.Centred(vk, value);
                bool neg = value.TrimStart().StartsWith('-');
                if (bar is { } bf && ZoneCol(t, vk, neg ? -bf : bf, centred) is { } zc) vcol = zc;
                value = PresentLine(t, vk, value, bar);
                if (!t.Shows(vk, 'B')) bar = null;
                if (centred && bar is { } cb)
                {
                    // - 0 +: the bar grows from the middle, right = in / up, left = out / down
                    float bx0 = rx + (icon != null && Tuning.Current.ShowIcons ? rh : 0), bw0 = rw - (bx0 - rx), half = bw0 / 2, len = half * (float)Math.Clamp(cb, 0, 1);
                    float byy = ry + rh * 0.74f, bhh = rh * 0.12f;
                    Fill(batch, bx0, byy, bw0, bhh, Line);
                    Fill(batch, neg ? bx0 + half - len : bx0 + half, byy, len, bhh, vcol);
                    Fill(batch, bx0 + half - Math.Max(1, bhh * 0.3f), byy - bhh * 0.5f, Math.Max(2, bhh * 0.6f), bhh * 2, Txt);
                    bar = null;
                    float ixc = bx0 - rx, vwc = Math.Min(TextW(font, value, rt), rw * 0.45f), tyc = ry + (rh - rt) / 2 - rh * 0.12f;
                    if (icon != null && Tuning.Current.ShowIcons && IconOf(icon) is { } icc) Image(batch, icc, rx, ry + rh * 0.05f, rh * 0.85f, rh * 0.85f, name);
                    TextFit(batch, font, name, rx + ixc, tyc, rt, nameCol, rw - ixc - vwc - pad);
                    TextFit(batch, font, value, rx + rw, tyc, rt, vcol, vwc + 1, 2);
                    return;
                }
                float ix = 0;
                if (icon != null && Tuning.Current.ShowIcons && IconOf(icon) is { } ic) { Image(batch, ic, rx, ry + rh * 0.05f, rh * 0.85f, rh * 0.85f, name); ix = rh; }
                float vw = Math.Min(TextW(font, value, rt), rw * 0.45f);
                float ty = ry + (rh - rt) / 2 - (bar != null ? rh * 0.12f : 0);
                TextFit(batch, font, name, rx + ix, ty, rt, nameCol, rw - ix - vw - pad);
                TextFit(batch, font, value, rx + rw, ty, rt, vcol, vw + 1, 2);
                if (t.Shows(vk, 'L') && name.Trim() != "" && value != "")
                {
                    // the mockup's dotted leader from the name across to the value
                    float d0 = rx + ix + Math.Min(TextW(font, name, rt), rw - ix - vw - pad) + rt * 0.4f, d1 = rx + rw - vw - rt * 0.4f;
                    float ds = Math.Max(1.5f, rt * 0.12f);
                    for (float dx = d0; dx + ds <= d1; dx += ds * 2.6f) Fill(batch, dx, ty + rt * 0.78f, ds, ds, Line);
                }
                if (bar is { } f) Bar(rx + ix, ry + rh * 0.74f, rw - ix, rh * 0.12f, f, vcol);
            }
            // the product pop-up opens from here (ACTIVE RECIPE's big icon): a press target over the box. Not on a small
            // cockpit widget screen (bare): the pop-up is drawn only on a full dashboard
            void PopTarget(float bx, float by, float bw, float bh)
            {
                if (layoutMode || bare) return;
                string id = "info:pop:open:" + i;
                if (v.Hover == id) Outline(bx, by, bw, bh, Hover, rule);
                btns.Add(new AnyScreen.Btn(id, bx / W, by / H, bw / W, bh / H));
            }
            // PRODUCT PICKER, LAYOUT CHOOSE: one button showing what the machine makes now; a press opens the product pop-up
            void ChooseButton(InfoMachine? cur)
            {
                string id = "info:pop:open:" + i, nm = (cur?.Name ?? "CHOOSE PRODUCT").ToUpperInvariant();
                bool hov = v.Hover == id && !layoutMode && !bare, icon = cur?.ItemId != null && Tuning.Current.ShowIcons;
                float bh = Math.Min(ch, tu * 3.2f), isz = bh * 0.84f, ix = cx + bh * 0.08f;
                Fill(batch, cx, cy, cw, bh, hov ? Line : Panel);
                if (icon) BigIcon(cur!.ItemId!, ix, cy + (bh - isz) / 2, isz, nm);
                float tx = icon ? ix + isz + tu * 0.5f : cx + tu * 0.5f, tw = cx + cw - tx - tu * 0.5f;
                TextFit(batch, font, nm, tx, cy + bh * 0.18f, tu * 1.1f, hov ? Hover : Txt, tw);
                string sub = cur?.State is { Length: > 0 } st ? st + "  ·  CLICK TO CHANGE" : "CLICK TO CHOOSE";
                TextFit(batch, font, sub, tx, cy + bh * 0.18f + tu * 1.4f, tu * 0.75f, Muted, tw);
                if (!layoutMode && !bare) btns.Add(new AnyScreen.Btn(id, cx / W, cy / H, cw / W, bh / H));
            }
            // a big item icon: game icons carry a wide empty border, so it is drawn larger and cut to its box (Rikki: zoom)
            void BigIcon(string itemId, float bx, float by, float bs, string what)
            {
                if (IconOf(itemId) is not { } ic) return;
                float z = bs * 1.45f;
                batch.ScissorPush(new BoundingBox2I(new Vector2I((int)MathF.Floor(bx + _ox), (int)MathF.Floor(by + _oy)), new Vector2I((int)MathF.Ceiling(bx + bs + _ox), (int)MathF.Ceiling(by + bs + _oy))));
                Image(batch, ic, bx + (bs - z) / 2, by + (bs - z) / 2, z, z, what);
                batch.ScissorPop();
            }
            // ACTIVE RECIPE (Rikki 2026-12-15): what the machine makes, readable at a glance. LAYOUT: LINE (one row), CARD
            // (big icon, name, thick bar, % and time left, why it is stuck, what comes next) or ICON (the icon fills the
            // widget, progress as a ring round it); SHOW turns each part off and on (JobParts)
            void JobView(InfoMachine job, List<InfoMachine> next, string queued)
            {
                bool On(string flag) => JobShows(t, flag);
                var col = job.Level switch { 0 => Good, 1 => Warn, 2 => Bad, _ => Muted };
                bool making = job.Level == 0;
                string name = On("notxt") ? job.Name.ToUpperInvariant() : "";
                string? icon = On("noicon") && Tuning.Current.ShowIcons ? job.ItemId : null;
                // the bar shows whenever there is a job, stuck or not (Rikki: a waiting job still has its bar); off / idle: none
                double? bar = On("nobar") && job.ItemId != null && job.Level != 3 ? job.Progress : null;
                string pct = bar != null && On("nopct") ? $"{job.Progress * 100:0}%" : "";
                string time = making && On("notime") && job.Product is { Length: > 0 } tl ? tl + " LEFT" : "";
                string status = On("nostat") && !making ? job.State : "";
                string howMany = On("jcount") && queued != "" ? queued + " QUEUED" : "";
                string reading = string.Join("  ·  ", new[] { pct, time, howMany }.Where(part => part != ""));
                if (t.Has("jline"))
                {
                    ItemRow(0, cx, cy, cw, icon, name, status != "" ? status : reading, col, bar, "job");
                    return;
                }
                if (t.Has("jicon"))
                {
                    // the icon in a ring: the ring fills clockwise from the top as the job runs
                    float s = Math.Min(cw, Math.Max(JobH(t, cw), ch)), gx = cx + cw / 2, gy = cy + Math.Max(JobH(t, cw), ch) / 2, r1 = s * 0.48f, r0 = r1 * 0.88f;
                    if (bar is { } f)
                    {
                        Arc(gx, gy, r0, r1, 0, MathF.Tau, Line);
                        Arc(gx, gy, r0, r1, -MathF.PI / 2, -MathF.PI / 2 + MathF.Tau * (float)Math.Clamp(f, 0, 1), col);
                    }
                    // item icons carry a wide clear margin: draw them big inside the ring (Rikki: still tiny at 1.2)
                    float isz = r0 * 1.75f;   // the box may reach past the ring: an icon's corners are empty
                    if (icon != null) BigIcon(icon, gx - isz / 2, gy - isz * 0.56f, isz, name);
                    PopTarget(gx - r1, gy - r1, 2 * r1, 2 * r1);
                    string big = status != "" ? status : pct;
                    if (big != "") TextFit(batch, font, big, gx, gy + r0 * 0.72f, s * 0.09f, col, r0 * 1.6f, 1);
                    return;
                }
                // CARD: the icon on the left, the rest beside it; on a screen that gives it more room (a machine's own
                // screen) everything grows with it
                float jh = Math.Max(JobH(t, cw), ch), isz2 = icon != null ? Math.Min(jh, cw * 0.32f) : 0, fs = fp * Math.Clamp(jh / JobH(t, cw), 1, 3);
                if (icon != null) { BigIcon(icon, cx, cy + (jh - isz2) / 2, isz2, name); PopTarget(cx, cy + (jh - isz2) / 2, isz2, isz2); }
                float tx = cx + (isz2 > 0 ? isz2 + pad : 0), tw = cw - (tx - cx), ty = cy;
                if (name != "") { TextFit(batch, font, name, tx, ty, fs * 1.35f, Txt, tw); ty += fs * 1.35f * 1.25f; }
                if (status != "") { TextFit(batch, font, status, tx, ty, fs * 1.2f, col, tw); ty += fs * 1.2f * 1.3f; }
                if (bar is { } bf) { Bar(tx, ty + fs * 0.1f, tw, fs * 0.55f, bf, col); ty += fs * 1.0f; }
                if (reading != "") { TextFit(batch, font, reading, tx, ty, fs, making ? col : Muted, tw); ty += fs * 1.3f; }
                if (On("nonext") && next.Count > 0 && ty + fs * 1.2f <= cy + jh + 0.5f)
                {
                    // what comes next: small icons with how many, along the bottom
                    float nh = Math.Min(fs * 1.2f, cy + jh - ty), nx = tx;
                    TextFit(batch, font, "NEXT", nx, ty + (nh - fs * 0.7f) / 2, fs * 0.7f, Muted, tw);
                    nx += TextW(font, "NEXT", fs * 0.7f) + pad * 0.6f;
                    foreach (var n in next)
                    {
                        if (nx + nh > tx + tw) break;
                        if (n.ItemId != null && Tuning.Current.ShowIcons && IconOf(n.ItemId) is { } nic) { Image(batch, nic, nx, ty, nh, nh, n.Name); nx += nh * 1.05f; }
                        else { TextFit(batch, font, n.Name.ToUpperInvariant(), nx, ty + (nh - fs * 0.7f) / 2, fs * 0.7f, Txt, tx + tw - nx); nx += TextW(font, n.Name, fs * 0.7f) + pad * 0.3f; }
                        TextFit(batch, font, n.State, nx, ty + (nh - fs * 0.7f) / 2, fs * 0.7f, Muted, tx + tw - nx);
                        nx += TextW(font, n.State, fs * 0.7f) + pad;
                    }
                }
            }
            // card 4: one band of values - PER ROW gauges, numbers or graphs, or list rows
            void DrawBand(char style, List<WVal> vs, float by, float bh, bool stretch)
            {
                if (style == 'r')
                {
                    int cols = PerRow(t, vs.Count, false);
                    float colW = (cw - (cols - 1) * pad * 1.5f) / cols;
                    for (int k = 0; k < vs.Count; k++)
                        ItemRow(k, cx + k % cols * (colW + pad * 1.5f), by + k / cols * rh, colW, vs[k].Icon, vs[k].Name, vs[k].Reading, vs[k].Col, vs[k].Frac, vs[k].Id);
                    return;
                }
                // the gauges, numbers and graphs find a value by its label (its history's name)
                var byLabel = vs.ToDictionary(vv => vv.Label);
                var vals = vs.Select(vv => (vv.Label, (float)(vv.Frac ?? 0))).ToList();
                string KeyOf(string label) => byLabel[label].Key;
                string StateOf(string label) => byLabel[label].Reading;
                ColorSRGB[] pal = { Accent, Good, Warn, Bad, Txt };
                ColorSRGB ColOf(int k, string label, float val) => t.ColorOf(KeyOf(label)) is { } own ? Hex(own) : t.Kind switch
                {
                    "power" => label == "USING" ? (val > 0.9f ? Bad : Warn) : label == "GENERATING" ? Good : val < 0.15f ? Warn : Accent,
                    "cargo" => val > 0.9f ? Warn : Accent,
                    _ => val < 0.15f ? Warn : pal[k % pal.Length],
                };
                if (style == 'k') DrawGraph(cx, by, cw, bh, tu, d.Series ?? new(), vals, ColOf, RangeLabel(t), PerRow(t, vs.Count, false), t, KeyOf, StateOf, Target, stretch, BandTall(t, style, vs));
                else if (style == 'g') DrawGauges(cx, by, cw, bh, tu, vals, ColOf, PerRow(t, vs.Count, true), t, KeyOf, StateOf, Target);
                else DrawNumbers(cx, by, cw, bh, tu, vals, PerRow(t, vs.Count, true), t, KeyOf, StateOf, Target);
            }
            string count;
            if (Charts(t))
            {
                // card 4: every value in its own LOOK - the totals, then the rows; values of one LOOK share a band
                var all = ValuesOf(t, d);
                count = CountOf(t, d, all.Count(vv => !vv.Total));
                bool listLook = !t.Has("gauge") && !t.Has("number") && !t.Has("graph");
                if (listLook && t.Kind is "power" or "gas") { Bar(cx, cy - tu * 0.15f, cw, tu * 0.3f, d.Fill, d.Fill < 0.15 ? Warn : Accent); cy += tu * 0.5f; ch -= tu * 0.5f; }
                if (all.Count == 0) TextFit(batch, font, NothingText(t, d), cx, cy, tu * 0.8f, t.Kind == "damage" ? Good : Muted, cw);
                // graphs of HEIGHT FULL share what the other bands leave of the widget
                var bands = BandsOf(t, all);
                bool Full((char Style, List<WVal> Vals) b) => b.Style == 'k' && BandTall(t, b.Style, b.Vals) == 4;
                int graphs = bands.Count(Full);
                float fixedH = bands.Where(b => !Full(b)).Sum(b => BandH(t, b.Style, b.Vals.Count, cw, tu, rh, BandTall(t, b.Style, b.Vals))) + (bands.Count - 1) * tu * 0.4f;
                float by = cy;
                foreach (var (style, vs) in bands)
                {
                    float bh = BandH(t, style, vs.Count, cw, tu, rh, BandTall(t, style, vs));
                    bool stretch = Full((style, vs));
                    if (stretch) bh = Math.Max(bh, (ch - fixedH) / graphs);
                    DrawBand(style, vs, by, bh, stretch);
                    by += bh + tu * 0.4f;
                }
            }
            else switch (t.Kind)
            {
                case "switch": case "door": case "conn": case "battmode": case "tankmode": case "light": case "mpower": case "mmode": case "msrc": case "mpick": case "mqueue":
                {
                    // C1: one button per block - first state (ON / OPEN / LOCKED / AUTO) in full colour, the others dimmed;
                    // a click acts on the block, a right click opens its menu (colour, name, hide)
                    var rows = (d.Machines ?? new()).Where(r => Shown(t, r.Id) && r.Id != "cur").ToList();   // "cur": PRODUCT PICKER's CHOOSE button
                    if (t.Kind == "mpick" && t.Has("pchoose")) { count = d.Summary; ChooseButton(d.Machines?.FirstOrDefault(r => r.Id == "cur")); break; }
                    count = WidgetKinds.IsThisBlock(t.Kind) ? d.Summary : $"{rows.Count} {(rows.Any(r => r.Id.StartsWith("grp.")) ? "GROUPS" : "ITEMS")}";
                    if (rows.Count == 0) { TextFit(batch, font, "NO BLOCKS MATCH", cx, cy, tu * 0.8f, Muted, cw); break; }
                    int per = Math.Min(BtnPer(t), rows.Count);
                    bool bList = t.Has("blist"), bComp = t.Has("bcomp");
                    float bgap = g, bw0 = (cw - (per - 1) * bgap) / per, bh0 = tu * BtnHOf(t);
                    for (int k = 0; k < rows.Count; k++)
                    {
                        float bx = cx + (k % per) * (bw0 + bgap), by = cy + (k / per) * (bh0 + bgap);
                        if (by + bh0 > cy + ch + 0.5f) break;   // cut off at the bottom (the dashboard scrolls)
                        var r = rows[k];
                        // ASK FIRST (POWER SWITCH): the first press arms the button (CONFIRM?), the second acts
                        string vk = InfoTile.Key(r.Id), pid = $"info:do:press:{i}:{r.Id}";
                        bool askFirst = t.Kind == "switch" && t.Has("ask"), armed = askFirst && AnyScreen.AskOf(key) == pid;
                        string id = askFirst && !armed ? "ask:" + pid : pid, sTxt = armed ? "CONFIRM?" : r.State;
                        bool dead = ControlDead(t.Kind, r.Level), hov = v.Hover == id && !dead, first = r.Level == 0;
                        // the mockup's KIND colours: ON / OPEN / LOCKED / AUTO = the theme's on, OFF / CLOSED / UNLOCKED = its off,
                        // RECHARGE / FILL blue, DISCHARGE / EMPTY / READY / moving doors amber. An own colour: full in the first
                        // state, mixed 45% / 28% toward the background in the others. Can't be pressed: 75%.
                        ColorSRGB On = Hex(sk.BtnOn), Off = Hex(sk.BtnOff), Amber = Hex(0x8a6510), Blue = Hex(0x1f5f8a);
                        var fillC = t.ColorOf(vk) is { } oc ? (first ? Hex(oc) : MixBg(Hex(oc), r.Level == 1 ? 0.45f : 0.28f))
                            : r.Level == 0 ? On : t.Kind switch
                            {
                                "mpick" or "mqueue" or "msrc" when r.Level == 3 => Panel,   // not chosen: a plain button
                                "conn" => r.Level == 1 ? Amber : Off,
                                "battmode" or "tankmode" => r.Level == 1 ? Blue : Amber,
                                _ => r.Level == 1 ? Off : Amber,
                            };
                        if (dead) fillC = MixBg(fillC, 0.75f);
                        if (hov) fillC = new ColorSRGB((int)(fillC.R * 0.78f), (int)(fillC.G * 0.78f), (int)(fillC.B * 0.78f), 255);
                        if (sk.Decor == Decor.Belter)
                        {
                            float n2 = Math.Min(bh0 * 0.25f, tu * 0.6f);
                            Poly(batch, fillC, new Vector2(bx, by), new Vector2(bx + bw0 - n2, by), new Vector2(bx + bw0, by + n2), new Vector2(bx + bw0, by + bh0), new Vector2(bx + n2, by + bh0), new Vector2(bx, by + bh0 - n2));
                        }
                        else Fill(batch, bx, by, bw0, bh0, fillC);
                        if (hov)
                        {
                            float ow = Math.Max(1.5f, tu * 0.09f), n3 = sk.Decor == Decor.Belter ? Math.Min(bh0 * 0.25f, tu * 0.6f) : 0;
                            void Seg2(Vector2 p0, Vector2 p1) { var dv = Vector2.Normalize(p1 - p0); var nn = new Vector2(-dv.Y, dv.X) * ow; Poly(batch, Hover, p0, p1, p1 + nn, p0 + nn); }
                            var c0 = new Vector2(bx, by); var c1 = new Vector2(bx + bw0 - n3, by); var c2 = new Vector2(bx + bw0, by + n3);
                            var c3 = new Vector2(bx + bw0, by + bh0); var c4 = new Vector2(bx + n3, by + bh0); var c5 = new Vector2(bx, by + bh0 - n3);
                            Seg2(c0, c1); if (n3 > 0) Seg2(c1, c2); Seg2(c2, c3); Seg2(c3, c4); if (n3 > 0) Seg2(c4, c5); Seg2(c5, c0);
                        }
                        var btc = hov ? Hover : Txt;
                        string nm = (t.NameOf(vk) ?? r.Name).ToUpperInvariant();
                        float bp = tu * 0.5f, bold = Math.Max(1, tu * 0.05f);
                        if (t.Kind is "mpick" or "mqueue" or "msrc")
                        {
                            // THIS BLOCK product / source buttons: item icon, name, and the state (x3, ASSIGNED, IN USE) on the right
                            float ioff = 0;
                            if (r.ItemId != null && Tuning.Current.ShowIcons && IconOf(r.ItemId) is { } bic)
                            {
                                float isz = bh0 * 0.84f;
                                Image(batch, bic, bx + bp * 0.4f, by + (bh0 - isz) / 2, isz, isz, r.Name);
                                ioff = isz;
                            }
                            float tp2 = Math.Min(tu * 0.85f, bh0 * 0.55f), sw = sTxt != "" ? TextW(font, sTxt, tp2) + bp : 0;
                            TextFit(batch, font, nm, bx + bp + ioff, by + (bh0 - tp2) / 2, tp2, btc, bw0 - 2 * bp - ioff - sw);
                            if (sTxt != "")
                            {
                                TextFit(batch, font, sTxt, bx + bw0 - bp, by + (bh0 - tp2) / 2, tp2, btc, sw, 2);
                                TextFit(batch, font, sTxt, bx + bw0 - bp + bold, by + (bh0 - tp2) / 2, tp2, btc, sw, 2);
                            }
                        }
                        else if (bComp) TextFit(batch, font, nm, bx + bw0 / 2, by + (bh0 - tu * 0.8f) / 2, tu * 0.8f, btc, bw0 - 2 * bp, 1);
                        else if (bList)
                        {
                            float sw = TextW(font, sTxt, tu * 0.85f);
                            TextFit(batch, font, nm, bx + bp, by + (bh0 - tu * 0.85f) / 2, tu * 0.85f, btc, bw0 - 3 * bp - sw);
                            TextFit(batch, font, sTxt, bx + bw0 - bp, by + (bh0 - tu * 0.85f) / 2, tu * 0.85f, btc, sw + 1, 2);
                            TextFit(batch, font, sTxt, bx + bw0 - bp + bold, by + (bh0 - tu * 0.85f) / 2, tu * 0.85f, btc, sw + 1, 2);
                        }
                        else
                        {
                            // TILES: the name small, the state big and bold under it, both from the left
                            float ny = by + (bh0 - tu * 2.05f) / 2;
                            TextFit(batch, font, nm, bx + bp, ny, tu * 0.75f, btc, bw0 - 2 * bp);
                            TextFit(batch, font, sTxt, bx + bp, ny + tu * 0.9f, tu * 1.15f, btc, bw0 - 2 * bp);
                            TextFit(batch, font, sTxt, bx + bp + bold, ny + tu * 0.9f, tu * 1.15f, btc, bw0 - 2 * bp);
                        }
                        if (!layoutMode) btns.Add(new AnyScreen.Btn(id, bx / W, by / H, bw0 / W, bh0 / H));   // a cockpit's small screens press too
                    }
                    break;
                }
                case "monitor": case "alerts": case "queue":
                {
                    // BLOCK MONITOR, ALERTS, PRODUCTION QUEUE: one row each
                    var rows = (d.Machines ?? new()).Where(r => Shown(t, r.Id)).ToList();
                    count = t.Kind != "monitor" && d.Summary != "" ? d.Summary : $"{rows.Count} ITEMS";
                    if (rows.Count == 0) TextFit(batch, font, t.Kind == "queue" ? "NO MACHINES MATCH" : t.Has("pick") ? "TICK BLOCKS IN ITS SETTINGS" : "NO BLOCKS MATCH", cx, cy, tu * 0.8f, Muted, cw);
                    Rows(rows.Count, (k, rx, ry, rw) => ItemRow(k, rx, ry, rw, t.Kind == "queue" ? rows[k].ItemId : null, rows[k].Name, rows[k].State,
                        rows[k].Level switch { 0 => Good, 1 => Warn, 2 => Bad, _ => Muted }, rows[k].Progress >= 0 ? rows[k].Progress : null, rows[k].Id));
                    break;
                }
                case "finder":
                {
                    // C2 ITEM FINDER: the item (icon, name), where it is and how many
                    var rows = (d.Machines ?? new()).Where(r => !t.IsHidden(r.Id)).ToList();
                    count = d.Summary != "" ? d.Summary : $"{rows.Count} PLACES";
                    if (rows.Count == 0) TextFit(batch, font, "NOT FOUND", cx, cy, tu * 0.8f, Muted, cw);
                    Rows(rows.Count, (k, rx, ry, rw) => ItemRow(k, rx, ry, rw, rows[k].ItemId, rows[k].Name.ToUpperInvariant(), rows[k].State.ToUpperInvariant() + "  " + rows[k].Detail, Good, null, rows[k].Id));
                    break;
                }
                case "clock":
                {
                    // C2 CLOCK: the time big, STATION TIME under it
                    var r = (d.Machines ?? new()).FirstOrDefault();
                    count = t.Has("h12") ? "12 H" : "24 H";
                    float bp = NumPx(1, tu);
                    Target("time", cx, cy, cw, bp * 1.1f + fp * 1.1f);
                    TextFit(batch, font, r?.State ?? "--:--", cx, cy, bp, t.ColorOf("time") is { } tc ? Hex(tc) : Txt, cw);
                    TextFit(batch, font, "STATION TIME", cx, cy + bp * 1.1f, fp * 0.8f, Muted, cw);
                    break;
                }
                case "notice":
                {
                    // C2 NOTICE BOARD: the text you wrote, wrapped
                    count = "";
                    var lines = WrapText(NoteText(t), fp, cw);
                    if (lines.Count == 0) TextFit(batch, font, "NOTHING WRITTEN YET", cx, cy, fp, Muted, cw);
                    for (int k = 0; k < lines.Count; k++) TextFit(batch, font, lines[k], cx, cy + k * fp * 1.3f, fp, Txt, cw);
                    break;
                }
                case "mjob":
                {
                    var ms = d.Machines ?? new();
                    if (ms.FirstOrDefault(r => r.Id == "job") is not { } job) { count = ""; TextFit(batch, font, ms.FirstOrDefault()?.Name ?? "NO JOB", cx, cy, tu * 0.8f, Muted, cw); break; }
                    count = job.State;
                    JobView(job, ms.Where(r => r.Id.StartsWith("next.")).ToList(), ms.FirstOrDefault(r => r.Id == "count")?.State ?? "");
                    break;
                }
                case "mneeds":
                {
                    // THIS MACHINE: its job / its inputs - recipe icon, name, status
                    var ms = (d.Machines ?? new()).Where(r => Shown(t, r.Id)).ToList();
                    count = $"{ms.Count(mm => mm.Level == 0)} WORKING";
                    if (ms.Count == 0) TextFit(batch, font, "NO MACHINES MATCH", cx, cy, tu * 0.8f, Muted, cw);
                    Rows(ms.Count, (k, rx, ry, rw) =>
                    {
                        var mm = ms[k];
                        var col = mm.Level switch { 0 => Good, 1 => Warn, 2 => Bad, _ => Muted };
                        ItemRow(k, rx, ry, rw, mm.ItemId, mm.Name.ToUpperInvariant(), mm.State, col, mm.Level == 0 ? mm.Progress : null, mm.Id);
                    });
                    break;
                }
                default:
                {
                    // ITEM COUNT: every item not hidden here, grouped by category (server order); short of the grid quota in red
                    var shown = d.Items.Where(it => !t.IsHidden(it.Id)).ToList();
                    count = $"{shown.Count} ITEMS";
                    if (shown.Count == 0) TextFit(batch, font, d.Items.Count == 0 ? "NO ITEMS IN THESE BLOCKS" : "EVERY ITEM IS HIDDEN", cx, cy, tu * 0.8f, Muted, cw);
                    Rows(shown.Count, (k, rx, ry, rw) =>
                    {
                        var it = shown[k];
                        double q = Quota(it.Id);
                        bool shortOf = q > 0 && it.Amount < q;
                        bool sq = t.Has("quota") && q > 0, sp = t.Has("pct") && q > 0;
                        string pc = q > 0 ? $"{it.Amount / q * 100:0}%" : "";
                        string amt = sp && sq ? $"{pc} OF {Amount(q)}" : sp ? pc : sq ? $"{Amount(it.Amount)} / {Amount(q)}" : Amount(it.Amount);
                        ItemRow(k, rx, ry, rw, it.Id, it.Name.ToUpperInvariant(), amt, shortOf ? Bad : Good, t.Has("bar") && q > 0 ? it.Amount / q : null, it.Id);
                    });
                    break;
                }
            }
            // title last, so it can say how many rows did not fit
            // the mockup's head: TITLE ......... PWR-01, a rule with an accent start, then the sub line (filter / count)
            if (noHead) return;
            float hy = y + pad * 0.6f;
            string code = WidgetKinds.CodeOf(t.Kind) + "-" + (i + 1).ToString("00");   // the home category's code (WidgetKinds.cs)
            float codeW = Math.Min(TextW(font, code, tu * 0.55f), w * 0.3f);
            Target("*title", x + pad * 0.5f, hy - pad * 0.3f, w - 2.5f * pad - codeW, tu * 1.2f);
            TextFit(batch, font, (t.Title != "" ? t.Title : InfoLabel(t.Kind)).ToUpperInvariant(), x + pad, hy, tu, t.ColorOf("*title") is { } hc ? Hex(hc) : Accent, w - 3 * pad - codeW);
            TextFit(batch, font, code, x + w - pad, hy + tu * 0.35f, tu * 0.55f, Muted, codeW + 1, 2);
            float ry0 = hy + tu * 1.15f, rth = Math.Max(1, tu * 0.06f);
            Fill(batch, x + pad, ry0, w - 2 * pad, rth, Line);
            Fill(batch, x + pad, ry0, (w - 2 * pad) * 0.24f, rth, Accent);
            string sub = string.Join("  ·  ", new[] { filt, count, pages > 1 ? $"{pageNo + 1}/{pages}" : "" }.Where(z => z != ""));
            TextFit(batch, font, sub, x + pad, ry0 + tu * 0.3f, tu * 0.6f, Muted, w - 2 * pad);
        }

        // ---- proof 31: gauges (segmented 240-degree arcs) and graphs (last 15 minutes) ----
        void Seg(float gx, float gy, float r0, float r1, float a0, float a1, ColorSRGB c)
        {
            Poly(batch, c, new Vector2(gx + r0 * MathF.Cos(a0), gy + r0 * MathF.Sin(a0)), new Vector2(gx + r1 * MathF.Cos(a0), gy + r1 * MathF.Sin(a0)),
                           new Vector2(gx + r1 * MathF.Cos(a1), gy + r1 * MathF.Sin(a1)), new Vector2(gx + r0 * MathF.Cos(a1), gy + r0 * MathF.Sin(a1)));
        }
        // a smooth band of a ring from angle a0 to a1 (one polygon, a point every 2 degrees)
        void Arc(float gx, float gy, float r0, float r1, float a0, float a1, ColorSRGB c)
        {
            if (a1 - a0 < 0.001f) return;
            int n = Math.Clamp((int)MathF.Ceiling((a1 - a0) / (MathF.PI / 90)), 1, 120);
            var pts = new Vector2[2 * (n + 1)];
            for (int j = 0; j <= n; j++)
            {
                float a = a0 + (a1 - a0) * j / n, cs = MathF.Cos(a), sn = MathF.Sin(a);
                pts[j] = new Vector2(gx + r1 * cs, gy + r1 * sn);
                pts[2 * (n + 1) - 1 - j] = new Vector2(gx + r0 * cs, gy + r0 * sn);
            }
            Poly(batch, c, pts);
        }
        void DrawGauges(float gx, float gy, float gw, float gh, float gu, List<(string Name, float Val)> vals, Func<int, string, float, ColorSRGB> colOf, int per,
                        InfoTile t, Func<string, string> keyOf, Func<string, string> stateOf, Action<string, float, float, float, float> target)
        {
            // step 1: PER ROW gauges in a row, then the next row
            int n = vals.Count;
            if (n == 0) return;
            per = Math.Clamp(per, 1, n);
            int rowsN = (n + per - 1) / per;
            float cellW = gw / per;
            float r = GaugeR(cellW, gu), cellH = GaugeCellH(r, gu);
            const int Steps = 60;   // zone tint resolution along the arc
            float start = MathF.PI * 5 / 6, sweep = MathF.PI * 4 / 3, gap = sweep / 24 * 0.22f;
            for (int k = 0; k < n; k++)
            {
                var (name, val) = vals[k];
                float f = Math.Clamp(val, 0, 1);
                if ((k / per + 1) * cellH > gh + 0.5f) break;   // cut off at the bottom (the dashboard scrolls)
                float ox = gx + cellW * (k % per + 0.5f), oy = gy + k / per * cellH + r * 1.05f;
                var col = colOf(k, name, f);
                // step 3: right click a gauge for its menu; SHOW: DIAL, TXT (name), # + UNIT (its reading), %
                string vk = keyOf(name);
                target(vk, ox - cellW / 2, gy + k / per * cellH, cellW, cellH);
                // step 4: centred (- 0 +) fills from the top either way; warn zones tint the empty segments and colour the value
                string reading = stateOf(name);
                bool centred = t.Centred(vk, reading), neg = reading.TrimStart().StartsWith('-');
                if (ZoneCol(t, vk, neg ? -f : f, centred) is { } zc) col = zc;
                if (t.Shows(vk, 'D'))
                {
                    // the mockup's smooth arc: the track, the warn zones tinted on it, then the value on top
                    float ri = r * 0.78f;
                    if (sk.Decor == Decor.Belter)
                    {
                        // the mockup's Belter dial: a dashed track, the warn zones as faint dashes on it
                        const int Dash = 33;
                        for (int s = 0; s < Dash; s++)
                        {
                            float a0 = start + sweep * s / Dash, a1 = a0 + sweep / Dash * 0.73f, pos = (s + 0.5f) / Dash;
                            var zc3 = ZoneCol(t, vk, centred ? (pos - 0.5) * 2 : pos, centred);
                            Arc(ox, oy, ri, r, a0, a1, zc3 is { } z3 ? Mix(z3, 0.45f) : Line);
                        }
                    }
                    else Arc(ox, oy, ri, r, start, start + sweep, Line);
                    int runFrom = 0; ColorSRGB? runCol = null;
                    if (sk.Decor != Decor.Belter)
                    for (int s = 0; s <= Steps; s++)
                    {
                        ColorSRGB? zc2 = null;
                        if (s < Steps)
                        {
                            float pos = (s + 0.5f) / Steps;
                            zc2 = ZoneCol(t, vk, centred ? (pos - 0.5) * 2 : pos, centred) is { } bandc ? Mix(bandc, 0.35f) : null;
                        }
                        if (s == Steps || !Equals(zc2, runCol))
                        {
                            if (runCol is { } rc) Arc(ox, oy, ri, r, start + sweep * runFrom / Steps, start + sweep * s / Steps, rc);
                            runFrom = s; runCol = zc2;
                        }
                    }
                    if (centred) Arc(ox, oy, ri, r, start + sweep * (neg ? 0.5f - f / 2 : 0.5f), start + sweep * (neg ? 0.5f : 0.5f + f / 2), col);
                    else Arc(ox, oy, ri, r, start, start + sweep * f, col);
                    if (centred)
                    {
                        float am = start + sweep / 2;
                        Seg(ox, oy, r * 0.7f, r * 1.08f, am - gap * 0.35f, am + gap * 0.35f, Txt);   // zero mark
                    }
                }
                var (main, pc) = Present(t, vk, reading, f, dial: true);   // card 4: the same text as every LOOK
                string l1 = main != "" ? main : pc, l2 = main != "" ? pc : "";
                var txtCol = t.ColorOf(vk) is { } ownCol ? Hex(ownCol) : Txt;   // the mockup: the reading in the text colour
                // the mockup's reading: text sized to the widget's text (not to the dial), the % under it, smaller
                float p1 = Math.Min(gu * (l1.Length > 7 ? 0.75f : 0.95f), r * 0.6f), p2 = p1 * 0.7f;
                float blockH = p1 + (l2 != "" ? p2 * 1.1f : 0), mid2 = t.Shows(vk, 'D') ? oy - r * 0.15f : oy;
                float ty = mid2 - blockH / 2;
                if (l1 != "") TextFit(batch, font, l1, ox, ty, p1, txtCol, r * 1.4f, 1);
                if (l2 != "") TextFit(batch, font, l2, ox, ty + p1 * 1.1f, p2, Muted, r * 1.3f, 1);
                if (t.Shows(vk, 'T')) TextFit(batch, font, (t.NameOf(vk) ?? Plain(name)).ToUpperInvariant(), ox, oy + r * 0.45f, gu * 0.8f, Muted, cellW * 0.92f, 1);
            }
        }
        void DrawNumbers(float gx, float gy, float gw, float gh, float gu, List<(string Name, float Val)> vals, int per,
                         InfoTile t, Func<string, string> keyOf, Func<string, string> stateOf, Action<string, float, float, float, float> target)
        {
            int n = vals.Count;
            if (n == 0) return;
            per = Math.Clamp(per, 1, n);
            int rowsN = (n + per - 1) / per;
            float gapX = gu * 1.2f, cellW = (gw - (per - 1) * gapX) / per, px = NumPx(n, gu), cellH = NumCellH(n, gu);
            for (int k = 0; k < n; k++)
            {
                if ((k / per + 1) * cellH > gh + 0.5f) break;   // cut off at the bottom (the dashboard scrolls)
                var (name, val) = vals[k];
                float f = Math.Clamp(val, 0, 1), x0 = gx + (k % per) * (cellW + gapX), y0 = gy + k / per * cellH;
                string vk = keyOf(name), reading = stateOf(name);
                target(vk, x0, y0, cellW, cellH - gu * 0.3f);
                bool centred = t.Centred(vk, reading), neg = reading.TrimStart().StartsWith('-');
                var col = t.ColorOf(vk) is { } own ? Hex(own) : Txt;
                if (ZoneCol(t, vk, neg ? -f : f, centred) is { } zc) col = zc;
                string shown = PresentLine(t, vk, reading, f);   // card 4: the same text as every LOOK
                if (shown != "") TextFit(batch, font, shown, x0, y0, px, col, cellW);
                if (t.Shows(vk, 'T')) TextFit(batch, font, (t.NameOf(vk) ?? Plain(name)).ToUpperInvariant(), x0, y0 + px * 1.1f, gu * 0.75f, Muted, cellW);
            }
        }
        // the mockup's GRAPH: small multiples - one sparkline per value with its name and reading, PER ROW in a row,
        // all on the same time axis
        void DrawGraph(float gx, float gy, float gw, float gh, float gu, List<(string Name, float[] Vals)> series, List<(string Name, float Val)> now, Func<int, string, float, ColorSRGB> colOf, string rangeLabel,
                       int per, InfoTile t, Func<string, string> keyOf, Func<string, string> stateOf, Action<string, float, float, float, float> target, bool fit, int tall = 1)
        {
            int n = now.Count;
            if (n == 0) return;
            per = Math.Clamp(per, 1, n);
            int rowsN = (n + per - 1) / per;
            float gapX = gu * 1.2f, cellW = (gw - (per - 1) * gapX) / per, axisH = gu * 0.9f;
            if (tall == 4) tall = 1;   // FULL: stretched to the band below
            float cellH = SparkCellH(gu, tall), headH = gu * 1.1f, sparkH = gu * 2.2f * tall;
            if (fit) { cellH = Math.Max(gu * 2.2f, (gh - axisH) / rowsN); sparkH = Math.Max(gu * 0.6f, cellH - headH - gu * 0.5f); }
            int shownRows = 0;
            float lineW = Math.Max(1.5f, gu * 0.12f);
            for (int k = 0; k < n; k++)
            {
                int row = k / per;
                if (!fit && (row + 1) * cellH + axisH > gh + 0.5f) break;   // cut off at the bottom (the dashboard scrolls)
                shownRows = row + 1;
                var (name, val) = now[k];
                float x0 = gx + (k % per) * (cellW + gapX), y0 = gy + row * cellH;
                var col = colOf(k, name, val);
                string vk = keyOf(name);
                target(vk, x0, y0, cellW, headH + sparkH);
                // card 4: the value's own name and the same reading text as every LOOK
                string reading = PresentLine(t, vk, stateOf(name), val), shownName = t.Shows(vk, 'T') ? (t.NameOf(vk) ?? Plain(name)).ToUpperInvariant() : "";
                float hp = gu * 0.8f, vw = Math.Min(TextW(font, reading, hp), cellW * 0.5f);
                TextFit(batch, font, shownName, x0, y0 + (headH - hp) / 2, hp, Muted, cellW - vw - gu * 0.5f);
                TextFit(batch, font, reading, x0 + cellW, y0 + (headH - hp) / 2, hp, Txt, vw + 1, 2);
                float py = y0 + headH;
                Fill(batch, x0, py + sparkH - Math.Max(1, gu * 0.06f), cellW, Math.Max(1, gu * 0.06f), Line);   // base line
                var vs = series.FirstOrDefault(s => s.Name == name).Vals;
                if (vs == null || vs.Length == 0) continue;
                float step = cellW / (GraphPoints - 1);
                float X(int j) => x0 + cellW - (vs.Length - 1 - j) * step;
                float Y(float vv) => py + sparkH * (1 - 0.08f - 0.84f * Math.Clamp(vv, 0, 1));
                if (vs.Length == 1) { Fill(batch, X(0) - lineW, Y(vs[0]) - lineW, lineW * 2, lineW * 2, col); continue; }
                // the area under the line (faint), then the line
                var area = new Vector2[vs.Length + 2];
                for (int j = 0; j < vs.Length; j++) area[j] = new Vector2(X(j), Y(vs[j]));
                area[vs.Length] = new Vector2(X(vs.Length - 1), py + sparkH);
                area[vs.Length + 1] = new Vector2(X(0), py + sparkH);
                Poly(batch, new ColorSRGB(col, 0.14f), area);
                for (int j = 1; j < vs.Length; j++)
                {
                    float xa = X(j - 1), ya = Y(vs[j - 1]), xb = X(j), yb = Y(vs[j]);
                    Poly(batch, col, new Vector2(xa, ya - lineW / 2), new Vector2(xb, yb - lineW / 2), new Vector2(xb, yb + lineW / 2), new Vector2(xa, ya + lineW / 2));
                }
            }
            if (shownRows > 0)
            {
                float ay3 = gy + shownRows * cellH - gu * 0.3f;
                TextFit(batch, font, rangeLabel, gx, ay3, gu * 0.6f, Muted, gw * 0.3f);
                TextFit(batch, font, "NOW", gx + gw, ay3, gu * 0.6f, Muted, gw * 0.3f, 2);
            }
        }
    }
}
