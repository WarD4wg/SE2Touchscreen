using Keen.VRage.Library.Mathematics;
using Keen.VRage.Render.Contracts;
using Keen.VRage.UI.Shared;

namespace SE2Touchscreen.Game;

internal static partial class Hooks
{
    // InfoView, part: the right-click menu on a widget and the product pop-up
    private sealed partial class InfoView
    {
        private void WidgetMenu()
        {
            // ---- step 2: the right-click menu on a widget (from the mockup): name, WIDTH, LOOK, PER ROW, EDIT SETTINGS,
            // LEFT | RIGHT, REMOVE. It stays open while used; its buttons go first in the hit list so they win over the widgets ----
            if (!bare && page == "" && AnyScreen.MenuOf(key) is { } mn && mn.I >= 0 && mn.I < info.Tiles.Count)
            {
                int i = mn.I, first = btns.Count;
                var t = info.Tiles[i];
                var d = i < info.Data.Count ? info.Data[i] : null;
                bool isCount = t.Kind == "count", gg = Charts(t) && t.Has("graph"), ga = Charts(t) && t.Has("gauge") && !gg, gn = Charts(t) && t.Has("number") && !gg && !ga;
                bool ctl = WidgetKinds.IsButtons(t.Kind);
                var wv = d != null && Charts(t) ? ValuesOf(t, d) : new List<WVal>();   // card 4: the widget's values, each in its LOOK
                int nv = (ga || gg || gn) && wv.Count > 0 ? BandsOf(t, wv).Max(b => b.Vals.Count) : 6, perNow = ctl ? BtnPer(t) : PerRow(t, ga || gg || gn ? nv : 99, ga || gn);
                // step 3: what was right-clicked - the widget, its header ("*title") or one value
                string K = mn.K;
                bool onWidget = K == "", onTitle = K == "*title", onVal = !onWidget && !onTitle;
                // the widget's values (keys + own names), as its list or its gauges draw them
                var vals = new List<(string Key, string Name, string Reading)>();
                if (d != null)
                {
                    if (Charts(t)) vals.AddRange(wv.Select(vv => (vv.Key, vv.Name.Trim(), vv.Reading)));
                    else if (isCount) vals.AddRange(d.Items.Where(it => !t.IsHidden(it.Id)).Select(it => (InfoTile.Key(it.Id), it.Name, "")));
                    else vals.AddRange((d.Machines ?? new()).Where(r => Shown(t, r.Id)).Select(r => (InfoTile.Key(r.Id != "" ? r.Id : r.Name), r.Name, r.State)));
                }
                string ReadingOf(string kk) => vals.FirstOrDefault(x => x.Key == kk).Reading ?? "";
                var keys = onVal ? new List<string> { K } : onWidget ? vals.Select(x => x.Key).ToList() : new();
                // what was clicked decides the menu (Rikki 2026-12-14): a value or button gets only its own options (THIS VALUE,
                // SHOW, COLOUR, HIDE); the widget and its header get the widget's (title, WIDTH, LOOK, PER ROW, graphs, moves)
                bool parent = !onVal;
                var sheet = WidgetKinds.Of(t.Kind);   // the same options as the settings page (WidgetKinds.cs)
                // card 4: one value's own LOOK (ROW / GAUGE / NUMBER / GRAPH, only what it can be; the arrow = the widget's again)
                int vi = onVal ? wv.FindIndex(vv => vv.Key == K) : -1;
                bool hasStyle = vi >= 0, anyGraph = wv.Any(vv => StyleIn(t, vv) == 'k');   // any graph: TIME and HEIGHT
                char lookOf = vi >= 0 ? StyleIn(t, wv[vi]) : gg ? 'k' : ga ? 'g' : gn ? 'n' : 'r';
                bool hasPer = parent && sheet.Has(WidgetOption.PerRow), hasShow = keys.Count > 0 && lookOf != 'k' && !ctl && t.Kind != "mjob", hasCol = !onWidget, hideBtn = onVal;
                // SCALE (0 - MAX or - 0 +) only for a value that can go below zero (Rikki: show what makes sense)
                bool hasScale = hasShow && keys.Any(kk => ReadingOf(kk).TrimStart() is ['-' or '+', ..]);
                // ITEM COUNT: a counter's menu sets its grid-wide QUOTA (MIN) and MAX; its name is the item's (not renamed)
                string? qItem = isCount && onVal ? d?.Items.FirstOrDefault(it => InfoTile.Key(it.Id) == K)?.Id : null;
                bool hasQuota = qItem != null;
                bool hasLook = sheet.Has(WidgetOption.ChartLook);   // buttons have their own LOOK
                // this menu is for look and feel (card 2, Rikki); two data choices sit here on purpose: BLOCK MONITOR's SHOW
                // fields and an ITEM COUNT row's QUOTA (Rikki asked for both)
                var fields = t.Kind == "monitor" ? Hooks.MonFields : t.Kind == "mjob" ? Hooks.JobParts : null;
                bool hasFields = parent && fields != null, hasJobLook = parent && t.Kind == "mjob";   // ACTIVE RECIPE: LAYOUT + SHOW parts
                bool hasPickLook = parent && t.Kind == "mpick";   // PRODUCT PICKER: LAYOUT BUTTONS / CHOOSE
                bool hasFormat = parent && t.Kind == "clock";   // 24 H / 12 H
                bool hasColumn = parent && !bare && info.Sided && t.W < 4;   // COLUMN LEFT / RIGHT (none on a full-width widget)
                int sections = (parent ? 1 + (hasLook || ctl ? 1 : 0) + (anyGraph && !ctl ? 2 : 0) : 0) + (hasStyle ? (lookOf == 'k' ? 2 : 1) : 0) + (hasFields ? 1 : 0) + (hasJobLook ? 1 : 0) + (hasPickLook ? 1 : 0) + (hasFormat ? 1 : 0) + (hasColumn ? 1 : 0) + (hasPer ? 1 : 0) + (hasShow ? 2 : 0) + (hasScale ? 1 : 0) + (hasCol ? 1 : 0) + (hasQuota ? 1 : 0);   // SHOW + SCALE + WARN ZONES
                // too tall for the screen: only the name stays on top; everything below it (settings and actions) scrolls
                // with the wheel, one row at a time - the text keeps its size
                float q = u * 0.95f, avail = H - 2 * m;   // it may sit over the screen's header too
                var chartKeys = d != null && !isCount ? ChartValues(t.Kind, d).Select(cv => cv.Id).ToHashSet() : new HashSet<string>();
                int hidN = t.HiddenIds.Count(id => (d?.Machines ?? new()).Any(r => r.Id == id) || chartKeys.Contains(id) || (isCount && d!.Items.Any(it => it.Id == id)));   // SHOW n HIDDEN (mockup)
                int units = sections + 1 + (parent ? 2 : 0) + (hideBtn ? 1 : 0) + (hidN > 0 ? 1 : 0);   // the settings, then EDIT SETTINGS (+ the widget's LEFT | RIGHT, REMOVE; a value's HIDE)
                float FixedH(float qq) => qq * 0.4f + qq * 1.75f + qq * 0.6f;
                float UnitH(int k, float qq) => k < sections ? qq * 2.45f : k == sections ? qq * 0.3f + qq * 1.75f : qq * 1.75f;
                float SumH(int a, int b, float qq) { float s = 0; for (int k = a; k < b; k++) s += UnitH(k, qq); return s; }
                // too tall: shrink toward the mockup's size (0.72 text heights) before it has to scroll
                { float full = FixedH(q) + SumH(0, units, q); if (full > avail) q = Math.Max(u * 0.72f, q * avail / full); }
                int minU = Math.Min(units, 2);
                if (FixedH(q) + SumH(0, minU, q) > avail) q *= avail / (FixedH(q) + SumH(0, minU, q));   // only if even 2 rows do not fit
                float totalU = SumH(0, units, q), area = Math.Min(totalU, avail - FixedH(q));
                int maxFirst = 0;
                while (maxFirst < units - 1 && SumH(maxFirst, units, q) > area + 0.01f) maxFirst++;
                int firstSec = Math.Max(0, Math.Min(AnyScreen.MenuScrollOf(key), maxFirst));
                AnyScreen.SetMenuScroll(key, firstSec);
                var shownU = new bool[units];
                { float acc = 0; for (int k = firstSec; k < units && acc + UnitH(k, q) <= area + 0.01f; k++) { shownU[k] = true; acc += UnitH(k, q); } }
                int secIdx = 0;
                bool Vis() => shownU[secIdx++];
                float mw = Math.Min(q * 12, W - 2 * m), ih = q * 1.75f, chipH = q * 1.55f, mh = FixedH(q) + area;
                // Max(lo, Min(v, hi)), not Math.Clamp: a menu that exactly fills the screen makes hi a hair under lo (it threw)
                float mx = Math.Max(m, Math.Min((float)mn.U * W, W - mw - m)), my = Math.Max(m, Math.Min((float)mn.V * H, H - mh - m));
                float bd = Math.Max(1.5f, q * 0.1f);
                {
                    // the mockup's cut corners: top right and bottom left
                    float n = q * 0.9f, n2 = Math.Max(0, n - bd * 0.6f);
                    Poly(batch, Accent, new Vector2(mx, my), new Vector2(mx + mw - n, my), new Vector2(mx + mw, my + n), new Vector2(mx + mw, my + mh), new Vector2(mx + n, my + mh), new Vector2(mx, my + mh - n));
                    float mfx = mx + bd, mfy = my + bd, mfw = mw - 2 * bd, mfh = mh - 2 * bd;
                    Poly(batch, Panel, new Vector2(mfx, mfy), new Vector2(mfx + mfw - n2, mfy), new Vector2(mfx + mfw, mfy + n2), new Vector2(mfx + mfw, mfy + mfh), new Vector2(mfx + n2, mfy + mfh), new Vector2(mfx, mfy + mfh - n2));
                }
                float colX = mx, colWo = mw;
                float iy = my + q * 0.4f, ix = colX + q * 0.6f, iw = colWo - q * 1.2f;
                void MBtn(string id, float bx, float by, float bw, float bh, string label, bool on, ColorSRGB? col = null)
                {
                    string mid = "info:m:" + id;
                    bool hov = v.Hover == mid;
                    // the mockup's chip: an outline (accent when picked) with cut corners, the picked one filled
                    float ew = Math.Max(1.5f, q * (hov ? 0.12f : 0.08f));
                    if (sk.Decor == Decor.Belter) CutBox(bx, by, bw, bh, q * 0.4f, on ? Accent : Bg, hov ? Hover : on ? Accent : Line, ew);
                    else { Fill(batch, bx, by, bw, bh, hov ? Hover : on ? Accent : Line); Fill(batch, bx + ew, by + ew, bw - 2 * ew, bh - 2 * ew, on ? Accent : Bg); }
                    var tcol = on ? Bg : hov ? Hover : col ?? Txt;
                    if (label.StartsWith("@")) MIcon(label[1..], bx + bw / 2, by + bh / 2, Math.Min(bh * 0.62f, q * 1.15f), tcol);
                    else
                    {
                        TextFit(batch, font, label, bx + bw / 2, by + (bh - q * 0.85f) / 2, q * 0.85f, tcol, bw * 0.88f, 1);
                        // bold, as the mockup (text drawn twice, a hair apart)
                        TextFit(batch, font, label, bx + bw / 2 + Math.Max(1, q * 0.05f), by + (bh - q * 0.85f) / 2, q * 0.85f, tcol, bw * 0.88f, 1);
                    }
                    btns.Add(new AnyScreen.Btn(mid, bx / W, by / H, bw / W, bh / H));
                }
                // the mockup's LOOK icons, centred on (cx, cy), s across
                void MIcon(string name, float cx, float cy, float s, ColorSRGB c)
                {
                    float x0 = cx - s / 2, y0 = cy - s / 2, lw2 = Math.Max(1.5f, s * 0.1f);
                    switch (name)
                    {
                        case "tiles":
                            float hs = s * 0.44f;
                            Fill(batch, x0, y0, hs, hs, c); Fill(batch, x0 + s - hs, y0, hs, hs, c);
                            Fill(batch, x0, y0 + s - hs, hs, hs, c); Fill(batch, x0 + s - hs, y0 + s - hs, hs, hs, c);
                            break;
                        case "list":
                            Fill(batch, x0, y0 + s * 0.12f, s * 0.38f, lw2, c); Fill(batch, x0 + s * 0.5f, y0 + s * 0.12f, s * 0.5f, lw2, c);
                            Fill(batch, x0, y0 + s * 0.37f, s, lw2, c);
                            Fill(batch, x0, y0 + s * 0.62f, s * 0.38f, lw2, c); Fill(batch, x0 + s * 0.5f, y0 + s * 0.62f, s * 0.5f, lw2, c);
                            Fill(batch, x0, y0 + s * 0.87f, s * 0.6f, lw2, c);
                            break;
                        case "compact":
                            for (int r2 = 0; r2 < 2; r2++)
                            {
                                float yy2 = y0 + s * (0.28f + r2 * 0.3f);
                                Fill(batch, x0, yy2, s * 0.28f, s * 0.14f, c); Fill(batch, x0 + s * 0.36f, yy2, s * 0.28f, s * 0.14f, c);
                                if (r2 == 0) Fill(batch, x0 + s * 0.72f, yy2, s * 0.28f, s * 0.14f, c);
                            }
                            break;
                        case "gauge":
                            Arc(cx, cy + s * 0.15f, s * 0.38f, s * 0.38f + lw2, MathF.PI * 0.8f, MathF.PI * 2.2f, c);
                            Poly(batch, c, new Vector2(cx - lw2 / 2, cy + s * 0.15f), new Vector2(cx + s * 0.18f - lw2 / 2, cy - s * 0.1f), new Vector2(cx + s * 0.18f + lw2 / 2, cy - s * 0.1f + lw2), new Vector2(cx + lw2 / 2, cy + s * 0.15f + lw2));
                            break;
                        case "graph":
                        {
                            Fill(batch, x0, y0 + s * 0.92f, s, lw2, c);
                            var pts = new[] { (0f, 0.7f), (0.25f, 0.4f), (0.45f, 0.55f), (0.7f, 0.2f), (1f, 0.35f) };
                            for (int k2 = 1; k2 < pts.Length; k2++)
                            {
                                float xa = x0 + s * pts[k2 - 1].Item1, ya = y0 + s * pts[k2 - 1].Item2, xb = x0 + s * pts[k2].Item1, yb = y0 + s * pts[k2].Item2;
                                Poly(batch, c, new Vector2(xa, ya - lw2 / 2), new Vector2(xb, yb - lw2 / 2), new Vector2(xb, yb + lw2 / 2), new Vector2(xa, ya + lw2 / 2));
                            }
                            break;
                        }
                        case "reset":   // a circle arrow: back to the widget's LOOK
                        {
                            float rr = s * 0.4f;
                            Arc(cx, cy, rr - lw2, rr, MathF.PI * 0.6f, MathF.PI * 2.25f, c);
                            float rax = cx + rr * MathF.Cos(MathF.PI * 2.25f), ray = cy + rr * MathF.Sin(MathF.PI * 2.25f), rah = s * 0.22f;
                            Poly(batch, c, new Vector2(rax - rah, ray - rah * 0.2f), new Vector2(rax + rah * 0.6f, ray - rah * 0.6f), new Vector2(rax + rah * 0.1f, ray + rah * 0.9f));
                            break;
                        }
                        default:   // number
                            TextFit(batch, font, "#", cx, cy - s * 0.5f, s, c, s * 2, 1);
                            break;
                    }
                }
                void Item(string id, string label, ColorSRGB col, int align = 0)
                {
                    string mid = "info:m:" + id;
                    bool hov = v.Hover == mid;
                    if (hov) Fill(batch, colX + bd, iy, colWo - 2 * bd, ih, Line);
                    TextFit(batch, font, label, align == 1 ? colX + colWo / 2 : ix, iy + (ih - q * 0.85f) / 2, q * 0.85f, hov ? Hover : col, iw, align);
                    TextFit(batch, font, label, (align == 1 ? colX + colWo / 2 : ix) + Math.Max(1, q * 0.05f), iy + (ih - q * 0.85f) / 2, q * 0.85f, hov ? Hover : col, iw, align);   // bold
                    btns.Add(new AnyScreen.Btn(mid, (colX + bd) / W, iy / H, (colWo - 2 * bd) / W, ih / H));
                    iy += ih;
                }
                void Chips(string label, (string Id, string Text, bool On)[] opts)
                {
                    if (!Vis()) return;   // scrolled out of the menu
                    TextFit(batch, font, label, ix, iy + q * 0.1f, q * 0.6f, Muted, iw);
                    iy += q * 0.9f;
                    float cg = q * 0.3f, cw2 = (iw - (opts.Length - 1) * cg) / opts.Length;
                    for (int k = 0; k < opts.Length; k++) MBtn(opts[k].Id, ix + k * (cw2 + cg), iy, cw2, chipH, opts[k].Text, opts[k].On);
                    iy += chipH;
                }
                // the name: click and type - the widget's title, or this value's own name (empty = its own again)
                if (isCount && onVal)
                {
                    // a counter is named after its item: no rename (Rikki)
                    string own = vals.FirstOrDefault(x => x.Key == K).Name ?? K;
                    TextFit(batch, font, own.ToUpperInvariant(), ix, iy + (ih - q * 0.95f) / 2, q * 0.95f, Accent, iw);
                    Fill(batch, colX + bd, iy + ih - Math.Max(1, q * 0.06f), colWo - 2 * bd, Math.Max(1, q * 0.06f), Line);
                    iy += ih;
                }
                else
                {
                    string field = onVal ? $"vname:{i}:{K}" : $"title:{i}", mid = "info:m:info:type:" + field;
                    bool typing = AnyScreen.TypeFieldOf(key) == field, hov = v.Hover == mid;
                    string own = onVal ? t.NameOf(K) ?? vals.FirstOrDefault(x => x.Key == K).Name ?? K : t.Title != "" ? t.Title : t.Has("nohead") ? "" : InfoLabel(t.Kind);
                    string shown = typing ? AnyScreen.TypeShown : own;
                    if (!typing && own == "") { shown = "NO NAME = NO HEADER"; }
                    TextFit(batch, font, shown.ToUpperInvariant(), ix, iy + (ih - q * 0.95f) / 2, q * 0.95f, typing || hov ? Hover : Accent, iw);
                    Fill(batch, colX + bd, iy + ih - Math.Max(1, q * 0.06f), colWo - 2 * bd, Math.Max(1, q * 0.06f), typing ? Accent : Line);
                    btns.Add(new AnyScreen.Btn(mid, (colX + bd) / W, iy / H, (colWo - 2 * bd) / W, ih / H));
                    iy += ih;
                }
                float secTop = my + q * 0.4f + ih;
                if (parent) Chips("WIDTH", Enumerable.Range(1, 4).Select(n => ($"info:do:setw:{i}:{n}", n == 4 ? "FULL" : n.ToString(), t.W == n)).ToArray());
                if (hasColumn)   // Rikki 2026-12-16: the side of the dashboard it stays on
                    Chips("COLUMN", new[] { (t.OnRight ? $"info:do:side:{i}:left" : "info:do:noop", "LEFT", !t.OnRight), (!t.OnRight ? $"info:do:side:{i}:right" : "info:do:noop", "RIGHT", t.OnRight) });
                if (hasFormat) Chips("FORMAT", new[] { (t.Has("h12") ? $"info:do:flag:{i}:h12" : "info:do:noop", "24 H", !t.Has("h12")), (!t.Has("h12") ? $"info:do:flag:{i}:h12" : "info:do:noop", "12 H", t.Has("h12")) });
                if (parent && ctl)
                {
                    bool bl = t.Has("blist"), bc = t.Has("bcomp");
                    Chips("LOOK", new[] { ($"info:do:blook:{i}:tiles", "@tiles", !bl && !bc), ($"info:do:blook:{i}:list", "@list", bl), ($"info:do:blook:{i}:compact", "@compact", bc) });
                }
                if (parent && hasLook && !ctl) Chips("LOOK", new[] { ($"info:do:vis:{i}:list", "@list", !gg && !ga && !gn), ($"info:do:vis:{i}:gauge", "@gauge", ga), ($"info:do:vis:{i}:number", "@number", gn), ($"info:do:vis:{i}:graph", "@graph", gg) });
                if (hasStyle)
                {
                    var wvK = wv[vi];
                    var looks = new List<(string Id, string Text, bool On)> { ($"info:do:val:{i}:{K}:style=r", "@list", lookOf == 'r') };
                    if (wvK.Frac != null) looks.Add(($"info:do:val:{i}:{K}:style=g", "@gauge", lookOf == 'g'));
                    looks.Add(($"info:do:val:{i}:{K}:style=n", "@number", lookOf == 'n'));
                    if (wvK.History) looks.Add(($"info:do:val:{i}:{K}:style=k", "@graph", lookOf == 'k'));
                    looks.Add(($"info:do:val:{i}:{K}:style=", "@reset", t.StyleOf(K) == null));   // the widget's LOOK again
                    Chips("THIS VALUE", looks.ToArray());
                    if (lookOf == 'k')   // this graph's own HEIGHT (the widget's HEIGHT is the default)
                    {
                        int tl = TallOf(t, wvK);
                        Chips("HEIGHT", new[] { ($"info:do:val:{i}:{K}:gh=1", "1", tl == 1), ($"info:do:val:{i}:{K}:gh=2", "2", tl == 2),
                            ($"info:do:val:{i}:{K}:gh=3", "3", tl == 3), ($"info:do:val:{i}:{K}:gh=f", "FULL", tl == 4) });
                    }
                }
                if (hasPickLook) Chips("LAYOUT", new[] { ($"info:do:plook:{i}:buttons", "BUTTONS", !t.Has("pchoose")), ($"info:do:plook:{i}:choose", "CHOOSE", t.Has("pchoose")) });
                if (hasJobLook) Chips("LAYOUT", new[] { ($"info:do:jlook:{i}:line", "LINE", t.Has("jline")), ($"info:do:jlook:{i}:card", "CARD", !t.Has("jline") && !t.Has("jicon")), ($"info:do:jlook:{i}:icon", "ICON", t.Has("jicon")) });
                if (hasFields) Chips("SHOW", fields!.Select(f => ($"info:do:flag:{i}:{f.Flag}", f.Label, f.Default ? !t.Has(f.Flag) : t.Has(f.Flag))).ToArray());
                if (parent && anyGraph && !ctl) Chips("TIME", new[] { ($"info:do:range:{i}:rlive", "LIVE", t.Has("rlive")), ($"info:do:range:{i}:r15", "15 MIN", !t.Has("rlive") && !t.Has("r1h")), ($"info:do:range:{i}:r1h", "1 H", t.Has("r1h")) });   // a graph's time range
                if (parent && anyGraph && !ctl && !(hasStyle && lookOf == 'k')) Chips("HEIGHT  //  ALL GRAPHS", new[] { ($"info:do:gh:{i}:", "1", GraphTall(t) == 1 && !t.Has("ghfull")), ($"info:do:gh:{i}:gh2", "2", t.Has("gh2")),
                    ($"info:do:gh:{i}:gh3", "3", t.Has("gh3")), ($"info:do:gh:{i}:ghfull", "FULL", t.Has("ghfull")) });
                if (hasPer) Chips("PER ROW", Enumerable.Range(1, Math.Min(6, Math.Max(nv, perNow))).Select(n => ($"info:do:per:{i}:{n}", n.ToString(), n == perNow)).ToArray());
                if (hasCol && Vis())
                {
                    // COLOUR: the value's (or the header's) own colour; AUTO = the theme's
                    TextFit(batch, font, onTitle ? "HEADER COLOUR" : ctl ? "BUTTON COLOUR" : "COLOUR", ix, iy + q * 0.1f, q * 0.6f, Muted, iw);
                    iy += q * 0.9f;
                    var cur = t.ColorOf(K);
                    float cg = q * 0.25f, sw2 = (iw - (ValueColours.Length - 1) * cg) / ValueColours.Length;
                    for (int k = 0; k < ValueColours.Length; k++)
                    {
                        var (cn, rgb) = ValueColours[k];
                        string mid = $"info:m:info:do:val:{i}:{K}:col={(rgb is { } c0 ? c0.ToString("x6") : "")}";
                        float sx = ix + k * (sw2 + cg);
                        bool picked = cur == rgb, hov = v.Hover == mid;
                        Fill(batch, sx, iy, sw2, chipH, picked || hov ? Txt : Line);
                        float e = Math.Max(1.5f, q * (picked ? 0.18f : 0.08f));
                        Fill(batch, sx + e, iy + e, sw2 - 2 * e, chipH - 2 * e, rgb is { } c1 ? Hex(c1) : Accent);
                        if (rgb == null)
                        {
                            float ex = sx + e, ey = iy + e, ew = sw2 - 2 * e, eh = chipH - 2 * e, sw3 = ew * 0.12f;
                            Poly(batch, Bg, new Vector2(ex + ew * 0.5f - sw3, ey + eh), new Vector2(ex + ew - sw3, ey), new Vector2(ex + ew + sw3 - sw3, ey), new Vector2(ex + ew * 0.5f + sw3, ey + eh));
                        }
                        btns.Add(new AnyScreen.Btn(mid, sx / W, iy / H, sw2 / W, chipH / H));
                    }
                    iy += chipH;
                }
                if (hasQuota && Vis())
                {
                    // QUOTA: MIN (the grid's wanted amount, red below it) and MAX - click and type, or wheel up / down over MIN
                    TextFit(batch, font, "QUOTA (WHOLE GRID)  //  MIN  ·  MAX", ix, iy + q * 0.1f, q * 0.6f, Muted, iw);
                    iy += q * 0.9f;
                    float cg = q * 0.3f, fw = (iw - cg) / 2;
                    foreach (var (fk, word, k2) in new[] { ($"quota:{i}:{qItem}", "MIN", 0), ($"qmax:{i}:{qItem}", "MAX", 1) })
                    {
                        string mid = "info:m:info:type:" + fk;
                        float fx2 = ix + k2 * (fw + cg);
                        bool typing = AnyScreen.TypeFieldOf(key) == fk, hov = v.Hover == mid;
                        double qv = info.Quotas != null && info.Quotas.TryGetValue(k2 == 0 ? qItem! : "max." + qItem, out var qq) ? qq : 0;
                        string txt = typing ? AnyScreen.TypeShown : qv > 0 ? $"{word} {Amount(qv)}" : $"NO {word}";
                        float ew = Math.Max(1.5f, q * (hov || typing ? 0.12f : 0.08f));
                        if (sk.Decor == Decor.Belter) CutBox(fx2, iy, fw, chipH, q * 0.4f, Bg, typing || hov ? Hover : Line, ew);
                        else { Fill(batch, fx2, iy, fw, chipH, typing || hov ? Hover : Line); Fill(batch, fx2 + ew, iy + ew, fw - 2 * ew, chipH - 2 * ew, Bg); }
                        TextFit(batch, font, txt, fx2 + fw / 2, iy + (chipH - q * 0.85f) / 2, q * 0.85f, typing || hov ? Hover : qv > 0 ? Txt : Muted, fw * 0.88f, 1);
                        btns.Add(new AnyScreen.Btn(mid, fx2 / W, iy / H, fw / W, chipH / H));
                    }
                    iy += chipH;
                }
                if (hasShow)
                {
                    // SHOW: name, number, unit, % and the bar (list) or dial (gauge) - one value, or every value of the widget
                    string ks = string.Join(",", keys);
                    var parts = new List<(char P, string Label)> { ('T', "TXT"), ('N', "#"), ('U', "UNIT"), ('P', "%") };
                    if (lookOf == 'g') parts.Add(('D', "DIAL")); else if (lookOf == 'r') { parts.Add(('B', "BAR")); parts.Add(('L', ". . .")); }
                    Chips(onWidget ? "SHOW  //  ALL VALUES" : "SHOW", parts.Select(pp =>
                    {
                        bool on = keys.All(kk => t.Shows(kk, pp.P));
                        return ($"info:do:val:{i}:{ks}:{(on ? "off" : "on")}={pp.P}", pp.Label, on);
                    }).ToArray());
                    // step 4: SCALE (0 - MAX or - 0 +; it starts from the reading: signed = centred) and WARN ZONES
                    bool cAll = keys.All(kk => t.Centred(kk, ReadingOf(kk))), zAll = keys.All(kk => !t.Centred(kk, ReadingOf(kk)));
                    if (hasScale) Chips("SCALE", new[] { ($"info:do:val:{i}:{ks}:scale=Z", "0 - MAX", zAll), ($"info:do:val:{i}:{ks}:scale=C", "-  0  +", cAll) });
                    Chips("WARN ZONES", new[] { ($"info:do:val:{i}:{ks}:zone=N", "NONE", keys.All(kk => t.ZoneOf(kk) == 'N')),
                        ($"info:do:val:{i}:{ks}:zone=H", cAll ? "OUTER" : "HIGH", keys.All(kk => t.ZoneOf(kk) == 'H')),
                        ($"info:do:val:{i}:{ks}:zone=L", cAll ? "MID" : "LOW", keys.All(kk => t.ZoneOf(kk) == 'L')) });
                }
                void Rule() { iy += q * 0.3f; Fill(batch, colX + bd, iy - q * 0.15f, colWo - 2 * bd, Math.Max(1, q * 0.06f), Line); }
                // C1: a button's menu can hide it (SHOW again from the widget's settings list)
                if (hideBtn && Vis()) { Rule(); Item($"info:do:item:{i}:{qItem ?? (d?.Machines ?? new()).FirstOrDefault(r => InfoTile.Key(r.Id) == K)?.Id ?? K}", ctl ? "HIDE THIS BUTTON" : "HIDE THIS VALUE", Txt); }
                if (hidN > 0 && Vis()) { if (!hideBtn) Rule(); Item($"info:do:unhide:{i}", $"SHOW {hidN} HIDDEN", Txt); }
                if (Vis())
                {
                    if (!hideBtn && hidN == 0) Rule();
                    Item($"info:page:set:{i}", "EDIT SETTINGS", Txt);
                }
                if (parent && Vis())
                {
                    float hw = (colWo - 2 * bd) / 2;
                    // UP / DOWN: trade places with the widget above / below in the same column
                    int up = Neighbour(i, -1), dn = Neighbour(i, 1);
                    foreach (var (dir, label, al, ok2) in new[] { (-1, "UP", 0, up >= 0), (1, "DOWN", 2, dn >= 0) })
                    {
                        float bx = dir < 0 ? colX + bd : colX + bd + hw;
                        string mid = $"info:m:info:do:swap:{i}:{(dir < 0 ? up : dn)}";
                        bool hov = ok2 && v.Hover == mid;
                        if (hov) Fill(batch, bx, iy, hw, ih, Line);
                        TextFit(batch, font, label, al == 0 ? bx + q * 0.6f : bx + hw - q * 0.6f, iy + (ih - q * 0.85f) / 2, q * 0.85f, !ok2 ? Line : hov ? Hover : Txt, hw - q, al);
                        if (ok2) btns.Add(new AnyScreen.Btn(mid, bx / W, iy / H, hw / W, ih / H));
                    }
                    iy += ih;
                }
                bool armed = AnyScreen.AskOf(key) == $"info:do:del:{i}";
                if (parent && Vis()) Item(armed ? $"info:do:del:{i}" : $"ask:info:do:del:{i}", armed ? "CONFIRM REMOVE" : "REMOVE", Bad);
                if (area < totalU - 0.01f)
                {
                    // scroll bar: where the shown rows sit among all of them
                    float thumb = Math.Max(q, area * area / totalU);
                    Fill(batch, mx + mw - bd - q * 0.3f, secTop, q * 0.18f, area, Line);
                    Fill(batch, mx + mw - bd - q * 0.3f, secTop + (area - thumb) * firstSec / Math.Max(1, maxFirst), q * 0.18f, thumb, Accent);
                }
                // the menu's own area: a press on its background does nothing (it does not close it)
                btns.Add(new AnyScreen.Btn("info:m:shield", mx / W, my / H, mw / W, mh / H));
                var mine = btns.GetRange(first, btns.Count - first);
                btns.RemoveRange(first, btns.Count - first);
                btns.InsertRange(0, mine);
            }
        }

        // ---- the product pop-up (Rikki 2026-12-15): PRODUCT PICKER's CHOOSE button or ACTIVE RECIPE's big icon opens the
        // product grid over the screen (ProductGrid.cs, the terminal page's grid). QUEUE mode: a pick adds and it stays
        // open; ASSIGN mode: a pick assigns and it closes. While it is open only its own buttons can be pressed ----
        void ProductPopup(int pi)
        {
            var rows = info.Data[pi].Machines ?? new();
            bool assign = rows.FirstOrDefault(r => r.Id == "cur")?.Product == "ASSIGN";
            var products = rows.Where(r => r.Id.StartsWith("p.")).ToList();
            btns.Clear();
            Fill(batch, 0, y0, W, H - y0, new ColorSRGB(Bg, 0.75f));   // dim the dashboard behind it
            float px0 = m, py0 = y0 + m, pw = W - 2 * m, ph = H - y0 - 2 * m, bd = Math.Max(2, u * 0.1f);
            Fill(batch, px0, py0, pw, ph, Accent);
            Fill(batch, px0 + bd, py0 + bd, pw - 2 * bd, ph - 2 * bd, Bg);
            // header: the mode and what a click does, CLOSE on the right
            float hy = py0 + u * 0.5f, cwd = TextW(font, "CLOSE", u * 0.85f) + u * 1.2f;
            TextFit(batch, font, assign ? "ASSIGN MODE" : "QUEUE MODE", px0 + u * 0.7f, hy, u, Accent, pw * 0.3f);
            string how = assign ? "CLICK A PRODUCT TO ASSIGN IT" : "CLICK ADDS ONE  ·  CTRL x10  ·  SHIFT x100  ·  CTRL + RIGHT CLICK REMOVES";
            TextFit(batch, font, how, px0 + pw * 0.3f, hy + u * 0.15f, u * 0.7f, Muted, pw * 0.7f - cwd - u * 1.5f);
            float cx0 = px0 + pw - cwd - u * 0.6f;
            bool ch0 = v.Hover == "info:pop:close";
            Fill(batch, cx0, hy - u * 0.25f, cwd, u * 1.4f, ch0 ? Bad : Panel);
            TextFit(batch, font, "CLOSE", cx0 + cwd / 2, hy - u * 0.25f + u * 0.28f, u * 0.85f, ch0 ? Bg : Txt, cwd, 1);
            btns.Add(new AnyScreen.Btn("info:pop:close", cx0 / W, (hy - u * 0.25f) / H, cwd / W, u * 1.4f / H));
            // the grid, and under it the product under the pointer: its inputs (or its source)
            float gx = px0 + u * 0.7f, gy = hy + u * 1.6f, gw = pw - u * 1.4f, gh = py0 + ph - gy - u * 1.8f;
            string mode = assign ? "a" : "q";
            var tiles = products.Select(r => new ProductTile($"info:pop:{mode}:{pi}:{r.Id}", r.Name, r.ItemId,
                !assign && r.State.StartsWith('x') ? r.State : "", r.State == "ASSIGNED")).ToList();
            int hi = DrawProductGrid(batch, font, sk, v.Hover, btns, W, H, tiles, gx, gy, gw, gh, Math.Max(3, (int)(gw / (u * 6))), key + "|pop", u * 0.9f, m);
            if (products.Count == 0) TextFit(batch, font, "NO RECIPES", gx + gw / 2, gy + u, u, Muted, gw, 1);
            if (hi >= 0) TextFit(batch, font, products[hi].Name.ToUpperInvariant() + "  ·  " + products[hi].Detail, gx, py0 + ph - u * 1.4f, u * 0.75f, Txt, gw);
            // the pop-up's own area: a press on its background does nothing, a right click there does not close it
            btns.Add(new AnyScreen.Btn("info:pop:shield", px0 / W, py0 / H, pw / W, ph / H));
        }
    }
}
