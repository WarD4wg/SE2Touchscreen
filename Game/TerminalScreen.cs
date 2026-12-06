using Keen.Game2.Client.GameSystems.PlayerControl.PlayerInput.InputHandlers;
using Keen.VRage.Core;
using Keen.VRage.Core.Input;
using Keen.VRage.Input;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Library.Utils;
using Keen.VRage.Render.Contracts;
using Keen.VRage.UI.Shared;
using SE2Core;

namespace SE2Touchscreen.Game;

/// <summary>
/// Proofs 10-11, client side: the terminal screen in a plain style using the skin palette. Opens on HOME (the screen's
/// own block); tabs DETAILS, PRODUCTION, INVENTORY, CONTROL PANEL (grid list -> block page) as they apply.
/// Laid out relative to the surface, so it works on any LCD shape. Mouse wheel scrolls; the toolbar is blocked
/// while aiming at a themed screen so the wheel does not also change the selected slot.
/// </summary>
internal static partial class Hooks
{
    /// <summary>The terminal screen's tabs: HOME is the screen's own block; the rest appear only when they apply.</summary>
    private static List<(string Id, string Label)> TermTabs(PanelState st)
    {
        var t = st.Term!;
        var tabs = new List<(string, string)> { ("home", "HOME"), ("details", "CONTROL PANEL") };
        if (st.Prod != null) tabs.Add(("prod", "PRODUCTION"));   // only blocks that produce something
        if (st.Inventories.Count > 0) tabs.Add(("inv", "INVENTORY"));
        return tabs;
    }

    private static void RenderTerminal(IDrawBatch batch, Font font, float W, float H, PanelState st, AnyScreen.View v, Skin sk, string key, List<AnyScreen.Btn> btns)
    {
        var t = st.Term!;
        ColorSRGB Bg = Hex(sk.Bg), Panel = Hex(sk.Panel), Line = Hex(sk.Line), Txt = Hex(sk.Text), Muted = Hex(sk.Muted),
            Accent = Hex(sk.Accent), Good = Hex(sk.Good), Warn = Hex(sk.Warn), Bad = Hex(sk.Bad), Hover = Hex(sk.Good);
        float m = Math.Min(W, H) * 0.035f;           // margin
        float hh = H * 0.11f;                         // header height
        float rowH = Math.Max(H * 0.075f, 18f), gap = rowH * 0.12f;
        float px = rowH * 0.46f;
        float rule = Math.Max(2, H * 0.004f);

        Fill(batch, 0, 0, W, H, Bg);
        void Btn(string id, float x, float y, float w, float h, string label, ColorSRGB edge, ColorSRGB fill, ColorSRGB text)
        {
            bool hov = v.Hover == id;
            Fill(batch, x, y, w, h, hov ? Hover : edge);
            float b = Math.Max(1.5f, h * (hov ? 0.08f : 0.04f));
            Fill(batch, x + b, y + b, w - 2 * b, h - 2 * b, fill);
            Text(batch, font, label, x + w / 2, y + (h - px) / 2, px, hov ? Hover : text, true, w * 0.9f);
            btns.Add(new AnyScreen.Btn(id, x / W, y / H, w / W, h / H));
        }
        void Bar(float x, float y, float w, float h, double f, ColorSRGB col)
        {
            Fill(batch, x, y, w, h, Line);
            if (f > 0) Fill(batch, x, y, w * (float)Math.Clamp(f, 0, 1), h, col);
        }
        // small flat icons built from rectangles (no icon font on screens): grid, home, inv, cog
        void Icon(string kind, float x, float y, float sz, ColorSRGB c)
        {
            float u = sz / 10f;
            if (kind == "grid")
                for (int gx = 0; gx < 3; gx++) for (int gy = 0; gy < 3; gy++) Fill(batch, x + gx * u * 3.6f, y + gy * u * 3.6f, u * 2.8f, u * 2.8f, c);
            else if (kind == "home")
            {
                for (int r = 0; r < 4; r++) Fill(batch, x + u * (4 - r), y + r * u, u * (2 + 2 * r), u, c);   // stepped roof
                Fill(batch, x + u * 1.5f, y + u * 4, u * 7, u * 6, c);
                Fill(batch, x + u * 4.2f, y + u * 6.5f, u * 1.6f, u * 3.5f, Bg);                             // door
            }
            else if (kind == "inv")
            {
                Fill(batch, x, y + u * 1.5f, sz, u * 2.2f, c);                                                  // lid
                Fill(batch, x + u * 0.8f, y + u * 4.2f, u * 8.4f, u * 5.8f, c);
                Fill(batch, x + u * 3.8f, y + u * 5.2f, u * 2.4f, u * 1.2f, Bg);                             // handle
            }
            else // cog
            {
                Fill(batch, x + u * 4, y, u * 2, sz, c);
                Fill(batch, x, y + u * 4, sz, u * 2, c);
                Fill(batch, x + u * 1.5f, y + u * 1.5f, u * 7, u * 7, c);
                Fill(batch, x + u * 3.6f, y + u * 3.6f, u * 2.8f, u * 2.8f, Bg);
            }
        }

        // header: the screen's own block, its type and grid, its state
        Fill(batch, 0, 0, W, hh, Panel);
        Fill(batch, 0, hh - rule, W, rule, Accent);
        if (t.Locked)
        {
            Text(batch, font, t.Grid.ToUpperInvariant(), m, hh * 0.25f, hh * 0.45f, Muted, false, W - 2 * m);
            Text(batch, font, "ACCESS DENIED", W / 2, H * 0.36f, H * 0.09f, Bad, true, W - 2 * m);
            Text(batch, font, "SORRY, YOUR BIOMETRICS ARE NOT RECOGNISED", W / 2, H * 0.5f, H * 0.045f, Txt, true, W - 2 * m);
            Text(batch, font, "CONTACT THE OWNER OF THIS GRID", W / 2, H * 0.58f, H * 0.035f, Muted, true, W - 2 * m);
            return;
        }
        if (t.ScreenOff)
        {
            // the screen's block is switched off: a standby page (the plugin keeps the surface drawing) with POWER UP
            Fill(batch, 0, 0, W, H, Bg);
            Text(batch, font, "STANDBY", W / 2, H * 0.24f, H * 0.08f, Muted, true, W - 2 * m);
            Text(batch, font, st.Name.ToUpperInvariant(), W / 2, H * 0.35f, H * 0.04f, Line, true, W - 2 * m);
            float bw = W * 0.34f, bh = H * 0.16f, bx = (W - bw) / 2, by = H * 0.48f;
            bool hov = v.Hover == "term:power-up";
            Fill(batch, bx, by, bw, bh, hov ? Hover : Good);
            float b = Math.Max(2, bh * 0.05f);
            Fill(batch, bx + b, by + b, bw - 2 * b, bh - 2 * b, Bg);
            Text(batch, font, "POWER UP", W / 2, by + (bh - bh * 0.32f) / 2, bh * 0.32f, hov ? Hover : Good, true, bw * 0.9f);
            btns.Add(new AnyScreen.Btn("term:power-up", bx / W, by / H, bw / W, bh / H));
            Text(batch, font, "CLICK / F  POWER UP THE SCREEN", W / 2, H * 0.8f, H * 0.03f, Muted, true, W - 2 * m);
            return;
        }
        var (word, level) = BlockPanel.StatusWord(st);
        bool gridMode = v.Tab == "cp";
        var tabs = TermTabs(st);
        string tab = gridMode ? "cp" : v.Tab == BlockPanel.TabStatus ? "home" : v.Tab;
        if (!gridMode && !tabs.Any(x => x.Id == tab)) tab = "home";
        string? pick = gridMode || st.Prod is not { NoMachine: false } ? null : AnyScreen.PickOf(key);

        // header right, proof 21: [POWER] [REQUESTS] then icons GRID / HOME / INVENTORY / SETTINGS
        float ib = hh * 0.62f, iy = (hh - ib) / 2, igap = ib * 0.18f;
        var icons = new List<(string Id, string Kind, bool On)>
        {
            ("tab:cp", "grid", gridMode || t.Selected != null),
            ("term:home", "home", !gridMode && tab == "home" && t.Selected == null),
        };
        if (st.Inventories.Count > 0) icons.Add(("tab:inv", "inv", !gridMode && tab == "inv"));
        icons.Add(("tab:details", "cog", !gridMode && tab is "details" or "prod"));
        float ix = W - m - icons.Count * ib - (icons.Count - 1) * igap;
        float headR = ix - m * 0.3f;
        for (int i = 0; i < icons.Count; i++)
        {
            var (id, kind, on) = icons[i];
            float x = ix + i * (ib + igap);
            bool hov = v.Hover == id;
            Fill(batch, x, iy, ib, ib, on ? Accent : hov ? Line : Bg);
            Icon(kind, x + ib * 0.2f, iy + ib * 0.2f, ib * 0.6f, on ? Bg : hov ? Hover : Muted);
            btns.Add(new AnyScreen.Btn(id, x / W, iy / H, ib / W, ib / H));
        }
        float tgH = ib, tgY = iy;
        if (!gridMode && st.Prod is { NoMachine: false } rj)
        {
            // REQUESTS ON/OFF: does this machine answer other machines' item requests (assigned = always off)
            const string rid = "term:requests";
            float rqW = W * 0.15f, rqX = headR - rqW;
            bool hov = v.Hover == rid, locked = rj.Assigned != null;
            string label = locked ? "REQUESTS: ASSIGNED" : rj.RequestsOn ? "REQUESTS ON" : "REQUESTS OFF";
            Fill(batch, rqX, tgY, rqW, tgH, hov ? Line : Bg);
            Fill(batch, rqX, tgY, Math.Max(3, tgH * 0.1f), tgH, rj.RequestsOn ? Good : locked ? Accent : Muted);
            Text(batch, font, label, rqX + rqW / 2, tgY + (tgH - px * 0.7f) / 2, px * 0.7f, hov ? Hover : rj.RequestsOn ? Good : Muted, true, rqW * 0.85f);
            btns.Add(new AnyScreen.Btn(rid, rqX / W, tgY / H, rqW / W, tgH / H));
            headR = rqX - m * 0.3f;
        }
        if (!gridMode && st.HasPowerSwitch)
        {
            // power: a sliding switch with its label
            float pw = W * 0.11f, pxX = headR - pw;
            bool hov = v.Hover == "power", on = st.Enabled;
            Fill(batch, pxX, tgY, pw, tgH, hov ? Line : Bg);
            float sw = pw * 0.42f, sh = tgH * 0.46f, sx = pxX + pw - sw - tgH * 0.15f, sy = tgY + (tgH - sh) / 2;
            Fill(batch, sx, sy, sw, sh, on ? Good : Line);
            float kn = sh * 0.8f;
            Fill(batch, on ? sx + sw - kn - sh * 0.1f : sx + sh * 0.1f, sy + sh * 0.1f, kn, kn, on ? Bg : Muted);
            Text(batch, font, "POWER", pxX + tgH * 0.15f, tgY + (tgH - px * 0.65f) / 2, px * 0.65f, hov ? Hover : on ? Txt : Muted, false, pw - sw - tgH * 0.4f);
            btns.Add(new AnyScreen.Btn("power", pxX / W, tgY / H, pw / W, tgH / H));
            headR = pxX - m * 0.3f;
        }

        if (gridMode)
        {
            Text(batch, font, t.Grid.ToUpperInvariant(), m, hh * 0.12f, hh * 0.42f, Accent, false, headR - 2 * m);
            Text(batch, font, $"GRID  //  {t.Blocks.Count} BLOCKS", m, hh * 0.6f, hh * 0.24f, Muted, false, headR - 2 * m);
        }
        else
        {
            Text(batch, font, st.Name.ToUpperInvariant(), m, hh * 0.12f, hh * 0.42f, Accent, false, headR - 2 * m);
            // breadcrumbs: STATE  GRID > TYPE > BLOCK; grid opens the grid list, type opens it searched for that type
            float cpx = hh * 0.24f, cx = m, cy = hh * 0.6f;
            void Crumb(string label, string? id, ColorSRGB col)
            {
                label = label.ToUpperInvariant();
                float w = TextW(font, label, cpx);
                bool hov = id != null && v.Hover == id;
                Text(batch, font, label, cx, cy, cpx, hov ? Hover : col, false, headR - m - cx);
                if (id != null)
                {
                    Fill(batch, cx, cy + cpx * 1.05f, w, Math.Max(1, cpx * 0.06f), hov ? Hover : Line);
                    btns.Add(new AnyScreen.Btn(id, cx / W, (cy - cpx * 0.2f) / H, w / W, cpx * 1.5f / H));
                }
                cx += w + cpx * 0.6f;
            }
            Crumb(word, null, level == 0 ? Good : level == 1 ? Warn : Bad);
            Crumb("//", null, Line);
            Crumb(t.Grid, "crumb:grid", Muted);
            Crumb(">", null, Line);
            if (t.HostType != "") { Crumb(t.HostType, "crumb:type:" + t.HostType, Muted); Crumb(">", null, Line); }
            Crumb(st.Name, null, Txt);
        }

        // tab bar: only the advanced pages (settings / production / inventory); HOME and the grid list have none
        float tH = rowH * 0.9f, ty = hh + m * 0.4f, tgap = m * 0.25f;
        var barTabs = tabs.Where(x => x.Id != "home").ToList();
        if (!gridMode && tab != "home" && pick == null)
        {
            float tw = (W - 2 * m - tgap * (barTabs.Count - 1)) / barTabs.Count;
            for (int i = 0; i < barTabs.Count; i++)
            {
                var (id, label) = barTabs[i];
                float x = m + i * (tw + tgap);
                bool on = id == tab, hov = v.Hover == "tab:" + id;
                Fill(batch, x, ty, tw, tH, on ? Line : Panel);
                if (on) Fill(batch, x, ty + tH - rule, tw, rule, Accent);
                Text(batch, font, label, x + tw / 2, ty + (tH - px * 0.85f) / 2, px * 0.85f, hov ? Hover : on ? Txt : Muted, true, tw * 0.92f);
                btns.Add(new AnyScreen.Btn("tab:" + id, x / W, ty / H, tw / W, tH / H));
            }
        }
        else tH = 0;

        float footH = rowH * 0.7f;                    // control tips (or the last status message) along the bottom
        float top = ty + tH + m * 0.6f, bottom = H - footH - m * 0.4f;
        int fit = Math.Max(1, (int)((bottom - top) / (rowH + gap)));

        // a scrolling list of rows (mouse wheel); draw(i, y) draws row i at y
        void List(int count, Action<int, float> draw, float from = -1, float barX = -1)
        {
            float t0 = from < 0 ? top : from;
            int f = Math.Max(1, (int)((bottom - t0) / (rowH + gap)));
            int scroll = Math.Clamp(AnyScreen.ScrollOf(key), 0, Math.Max(0, count - f));
            AnyScreen.SetScroll(key, scroll);
            for (int i = 0; i < f && scroll + i < count; i++) draw(scroll + i, t0 + i * (rowH + gap));
            if (count > f)
            {
                float x = barX < 0 ? W - m * 0.6f : barX, h = bottom - t0, th = Math.Max(h * f / count, rowH);
                Fill(batch, x, t0, m * 0.3f, h, Panel);
                Fill(batch, x, t0 + (h - th) * scroll / Math.Max(1, count - f), m * 0.3f, th, Line);
            }
        }

        // one option row at x0 (width w0): label on the left, its control on the right
        void OptRow(TermOpt o, float x0, float w0, float y)
        {
            float lx = x0, lw = w0 * 0.46f, cx = x0 + w0 * 0.48f, cw = w0 * 0.52f;
            string id = "term:opt:" + o.Id;
            bool rowHov = v.Hover == "term:row:" + o.Id + ":" + o.Kind;
            Fill(batch, x0, y, w0, rowH, rowHov ? Line : Panel);
            Text(batch, font, o.Label, lx + rowH * 0.25f, y + (rowH - px) / 2, px, Txt, false, lw);
            switch (o.Kind)
            {
                case "toggle":
                {
                    // a sliding switch: track, knob on the right when ON
                    bool on = o.Value == "ON", hov = v.Hover == id + ":toggle";
                    float sw = Math.Min(cw * 0.3f, rowH * 2.2f), sh = rowH * 0.6f, sx = cx, sy = y + (rowH - sh) / 2;
                    Fill(batch, sx, sy, sw, sh, hov ? Hover : on ? Good : Line);
                    float bd = Math.Max(1.5f, sh * 0.08f);
                    Fill(batch, sx + bd, sy + bd, sw - 2 * bd, sh - 2 * bd, on ? Good : Bg);
                    float kw = sw * 0.46f;
                    Fill(batch, on ? sx + sw - kw - bd * 2 : sx + bd * 2, sy + bd * 2, kw, sh - bd * 4, on ? Bg : Muted);
                    Text(batch, font, on ? "ON" : "OFF", sx + sw + rowH * 0.3f, y + (rowH - px) / 2, px, on ? Good : Muted, false, cw * 0.3f);
                    btns.Add(new AnyScreen.Btn(id + ":toggle", sx / W, y / H, (sw + rowH * 1.2f) / W, rowH / H));
                    break;
                }
                case "button":
                    Btn(id + ":press", cx, y + rowH * 0.1f, cw * 0.6f, rowH * 0.8f, o.Label, Accent, Panel, Txt);
                    break;
                case "enum":
                    Btn(id + ":prev", cx, y + rowH * 0.1f, rowH * 0.8f, rowH * 0.8f, "<", Line, Panel, Txt);
                    Text(batch, font, o.Value, cx + cw / 2, y + (rowH - px) / 2, px, Txt, true, cw - 2 * rowH);
                    Btn(id + ":next", cx + cw - rowH * 0.8f, y + rowH * 0.1f, rowH * 0.8f, rowH * 0.8f, ">", Line, Panel, Txt);
                    break;
                case "number":
                {
                    float bs = rowH * 0.8f, barX = cx + bs + cw * 0.03f, barW = cw - 2 * bs - cw * 0.06f;
                    Btn(id + ":dec", cx, y + rowH * 0.1f, bs, bs, "-", Line, Panel, Txt);
                    Fill(batch, barX, y + rowH * 0.3f, barW, rowH * 0.4f, Line);
                    if (o.Fill >= 0) Fill(batch, barX, y + rowH * 0.3f, barW * (float)o.Fill, rowH * 0.4f, Accent);
                    Text(batch, font, o.Value, barX + barW / 2, y + (rowH - px * 0.85f) / 2, px * 0.85f, Txt, true, barW);
                    Btn(id + ":inc", cx + cw - bs, y + rowH * 0.1f, bs, bs, "+", Line, Panel, Txt);
                    break;
                }
                default:
                    Text(batch, font, o.Value, cx + cw * 0.02f, y + (rowH - px) / 2, px, Muted, false, cw);
                    break;
            }
            // the whole row: Ctrl + mouse wheel adjusts it (buttons above win the hit test)
            if (o.Kind is "number" or "enum" or "toggle") btns.Add(new AnyScreen.Btn("term:row:" + o.Id + ":" + o.Kind, x0 / W, y / H, w0 / W, rowH / H));
        }

        // option pages (DETAILS, and a block opened from GRID): options on the left (scrolling), the block's INFO
        // (description, working state, resources) in a column on the right
        void Options(List<TermSection> secs, float from = -1)
        {
            float t0 = from < 0 ? top : from;
            var info = secs.FirstOrDefault(s => s.Title == "INFO");
            float ow = (W - 2 * m) * 0.6f, ix = m + ow + m, iw = W - m - ix;

            // right: INFO
            if (info != null)
            {
                Fill(batch, ix - m * 0.5f, t0, Math.Max(1, H * 0.002f), bottom - t0, Line);
                float y = t0;
                Text(batch, font, "INFO", ix, y, px * 0.85f, Accent, false, iw);
                y += px * 1.6f;
                int perLine = Math.Max(12, (int)(iw / (px * 0.5f)));
                foreach (var o in info.Opts)
                {
                    if (y > bottom - px) break;
                    if (o.Kind == "text")
                    {
                        foreach (var line in Wrap(o.Value, perLine)) { if (y > bottom - px) break; Text(batch, font, line, ix, y, px * 0.8f, Txt, false, iw); y += px * 1.15f; }
                        y += px * 0.6f;
                    }
                    else if (o.Kind == "state")
                    {
                        var sc = o.Fill > 0 ? Good : Bad;
                        Fill(batch, ix, y, Math.Max(3, rowH * 0.1f), px * 1.3f, sc);
                        Text(batch, font, o.Value, ix + rowH * 0.3f, y + px * 0.15f, px, sc, false, iw);
                        y += px * 2.1f;
                    }
                    else
                    {
                        Text(batch, font, o.Label, ix, y, px * 0.8f, Muted, false, iw * 0.6f);
                        Text(batch, font, o.Value, ix + iw - iw * 0.2f, y, px * 0.8f, Txt, true, iw * 0.4f);
                        y += px * 1.2f;
                        if (o.Fill >= 0) { Bar(ix, y, iw, px * 0.45f, o.Fill, o.Fill > 0.95 ? Warn : Accent); y += px * 0.45f; }
                        y += px * 0.9f;
                    }
                }
                // then the read-only readings of the other sections (breakable, powerable...)
                foreach (var s in secs.Where(s => s != info))
                {
                    var ro = s.Opts.Where(o => o.Kind == "info").ToList();
                    if (ro.Count == 0 || y > bottom - px * 2) continue;
                    y += px * 0.4f;
                    Text(batch, font, s.Title, ix, y, px * 0.75f, Accent, false, iw);
                    y += px * 1.3f;
                    foreach (var o in ro)
                    {
                        if (y > bottom - px) break;
                        Text(batch, font, o.Label, ix, y, px * 0.8f, Muted, false, iw * 0.6f);
                        Text(batch, font, o.Value, ix + iw - iw * 0.2f, y, px * 0.8f, Txt, true, iw * 0.4f);
                        y += px * 1.25f;
                    }
                }
            }
            else ow = W - 2 * m - m * 0.6f;

            // left: the settings (read-only readings went to the right column)
            var rows = new List<(TermSection? Sec, TermOpt? Opt)>();
            foreach (var s in secs.Where(s => s != info).OrderBy(s => s.Title == "POWERABLE" ? 0 : 1))   // power switch first
            {
                var ctl = info == null ? s.Opts : s.Opts.Where(o => o.Kind != "info").ToList();
                if (ctl.Count == 0) continue;
                rows.Add((s, null));
                foreach (var o in ctl) rows.Add((null, o));
            }
            if (rows.Count == 0) { Text(batch, font, "NO SETTINGS ON THIS BLOCK", m + ow / 2, t0 + rowH, px, Muted, true, ow); return; }
            float lx = m, lw = ow * 0.46f, cx = m + ow * 0.48f, cw = ow * 0.52f;
            List(rows.Count, (r, y) =>
            {
                var (sec, o) = rows[r];
                if (sec != null)
                {
                    Text(batch, font, sec.Title, lx, y + rowH * 0.35f, px * 0.85f, Accent, false, ow);
                    Fill(batch, lx, y + rowH - 2, ow, Math.Max(1, H * 0.002f), Line);
                    return;
                }
                OptRow(o!, m, ow, y);
            }, t0, m + ow + m * 0.1f);
        }

        string Time(double s) => s >= 60 ? $"{(int)s / 60}:{(int)s % 60:00}" : $"{s:0}S";

        // what the machine holds of an item (all its inventories)
        double Have(string id) => st.Inventories.Sum(inv => inv.Items.Where(it => it.Id == id).Sum(it => it.Amount));
        // a recipe's inputs as icon tiles: icon, "need" and (withHave) "have", red when short. Returns the height used.
        float Needs(List<ProdInput> ins, float x, float y, float w, float s, bool withHave)
        {
            float cx = x, tw = s * (withHave ? 2.6f : 1.9f);
            foreach (var n in ins)
            {
                if (cx + tw > x + w + 0.5f) break;
                double have = withHave ? Have(n.ItemId) : 0;
                bool shortOf = withHave && have < n.Amount;
                if (withHave) Fill(batch, cx, y, tw - s * 0.15f, s, shortOf ? Bg : Panel);
                if (Tuning.Current.ShowIcons && IconOf(n.ItemId) is { } ic) Image(batch, ic, cx + s * 0.05f, y + s * 0.05f, s * 0.9f, s * 0.9f, n.Name);
                else Text(batch, font, n.Name.Length > 3 ? n.Name[..3].ToUpperInvariant() : n.Name.ToUpperInvariant(), cx + s * 0.5f, y + s * 0.3f, s * 0.35f, Muted, true, s);
                float lx = cx + s * 1.05f;
                if (withHave)
                {
                    Text(batch, font, "x" + Amount(n.Amount), lx, y + s * 0.08f, s * 0.36f, Txt, false, tw - s * 1.2f);
                    Text(batch, font, "HAVE " + Amount(have), lx, y + s * 0.52f, s * 0.3f, shortOf ? Bad : Good, false, tw - s * 1.2f);
                }
                else Text(batch, font, "x" + Amount(n.Amount), lx, y + s * 0.25f, s * 0.5f, Muted, false, tw - s * 1.1f);
                cx += tw;
            }
            return s;
        }

        switch (tab)
        {
            case "home" when pick != null && st.Prod is { } pj:
            {
                // product picker (proof 21): PRODUCE / ASSIGN, then every recipe as a big icon tile
                float y = top;
                Text(batch, font, "CHOOSE PRODUCT", m, y + rowH * 0.15f, px * 1.1f, Accent, false, W * 0.4f);
                float bw = W * 0.14f, bx = W - m - bw * 2 - rowH * 1.2f;
                void ModeBtn(string mode, string label, float x)
                {
                    string id = "pick:mode:" + mode;
                    bool on = pick == mode, hov = v.Hover == id;
                    Fill(batch, x, y, bw, rowH * 0.9f, on ? Accent : hov ? Line : Panel);
                    Text(batch, font, label, x + bw / 2, y + (rowH * 0.9f - px) / 2, px, on ? Bg : hov ? Hover : Muted, true, bw * 0.9f);
                    btns.Add(new AnyScreen.Btn(id, x / W, y / H, bw / W, rowH * 0.9f / H));
                }
                ModeBtn("produce", "PRODUCE", bx);
                ModeBtn("assign", "ASSIGN", bx + bw + m * 0.2f);
                {
                    float cx = W - m - rowH * 0.9f;
                    bool hov = v.Hover == "pick:close";
                    Fill(batch, cx, y, rowH * 0.9f, rowH * 0.9f, hov ? Bad : Panel);
                    Text(batch, font, "X", cx + rowH * 0.45f, y + (rowH * 0.9f - px) / 2, px, hov ? Bg : Muted, true, rowH);
                    btns.Add(new AnyScreen.Btn("pick:close", cx / W, y / H, rowH * 0.9f / W, rowH * 0.9f / H));
                }
                y += rowH * 0.9f + gap * 3;

                var recs = pj.Recipes ?? new();
                float infoH = rowH * 0.9f;
                int cols = 6;
                float tg = m * 0.25f, ts = (W - 2 * m - tg * (cols - 1)) / cols;
                int rows = Math.Max(1, (int)((bottom - infoH - gap * 2 - y + tg) / (ts + tg)));
                int per = rows * cols, pages = Math.Max(1, (recs.Count + per - 1) / per);
                int page = Math.Clamp(AnyScreen.ScrollOf(key), 0, pages - 1);
                AnyScreen.SetScroll(key, page);
                // queued one-offs per product (badge)
                var queued = new Dictionary<string, int>();
                foreach (var e in st.Queue ?? new()) if (e.Times < 1000 && e.ItemId != "") queued[e.ItemId] = (queued.TryGetValue(e.ItemId, out var qn) ? qn : 0) + e.Times;
                ProdRecipe? hovered = null;
                for (int k = 0; k < per && page * per + k < recs.Count; k++)
                {
                    var r = recs[page * per + k];
                    float tx = m + k % cols * (ts + tg), ty2 = y + k / cols * (ts + tg);
                    bool isA = r.Index == pj.AssignedIndex;
                    string id = pick == "assign" && isA ? "pick:una" : "pick:tile:" + r.Index;
                    bool hov = v.Hover == id;
                    if (hov) hovered = r;
                    Fill(batch, tx, ty2, ts, ts, hov ? Line : Panel);
                    if (Tuning.Current.ShowIcons && r.ItemId != null && IconOf(r.ItemId) is { } ic) Image(batch, ic, tx + ts * 0.08f, ty2 + ts * 0.02f, ts * 0.84f, ts * 0.84f, r.Name);
                    float nb = ts * 0.24f;
                    Fill(batch, tx, ty2 + ts - nb, ts, nb, Hex(sk.Bg, 0.8f));
                    Text(batch, font, r.Name.ToUpperInvariant(), tx + ts / 2, ty2 + ts - nb + (nb - px * 0.62f) / 2, px * 0.62f, hov ? Hover : Txt, true, ts * 0.92f);
                    if (isA) { float e = Math.Max(2, ts * 0.03f); Fill(batch, tx, ty2, ts, e, Accent); Fill(batch, tx, ty2 + ts - e, ts, e, Accent); Fill(batch, tx, ty2, e, ts, Accent); Fill(batch, tx + ts - e, ty2, e, ts, Accent); }
                    if (r.ItemId != null && queued.TryGetValue(r.ItemId, out var qc))
                    {
                        string bt = "x" + qc;
                        float bwid = TextW(font, bt, px * 0.7f) + px * 0.5f;
                        Fill(batch, tx + ts - bwid - ts * 0.04f, ty2 + ts * 0.04f, bwid, px * 0.95f, Warn);
                        Text(batch, font, bt, tx + ts - bwid / 2 - ts * 0.04f, ty2 + ts * 0.04f + px * 0.12f, px * 0.7f, Bg, true, bwid);
                    }
                    btns.Add(new AnyScreen.Btn(id, tx / W, ty2 / H, ts / W, ts / H));
                }
                if (recs.Count == 0) Text(batch, font, "NO RECIPES", W / 2, y + rowH, px, Muted, true, W);
                // info strip: hovered product's inputs, or the page count
                float iy2 = bottom - infoH;
                Fill(batch, m, iy2, W - 2 * m, infoH, Panel);
                if (hovered is { } hr)
                {
                    Text(batch, font, hr.Name.ToUpperInvariant(), m + px * 0.5f, iy2 + (infoH - px * 0.85f) / 2, px * 0.85f, Txt, false, W * 0.25f);
                    if (hr.In is { Count: > 0 } hin) Needs(hin, m + W * 0.27f, iy2 + infoH * 0.08f, W - 2 * m - W * 0.28f, infoH * 0.84f, true);
                }
                else Text(batch, font, pages > 1 ? $"PAGE {page + 1} / {pages}  //  WHEEL TO TURN" : $"{recs.Count} PRODUCTS",
                          W / 2, iy2 + (infoH - px * 0.75f) / 2, px * 0.75f, Muted, true, W * 0.9f);
                break;
            }
            case "home" when st.Prod is { NoMachine: false } job:
            {
                // simple mode (proof 21): left = the job as a big card (icon fills it, name + bar on a band);
                // right = what it needs, the queue (+ opens the picker), inventories
                float lw = (W - 2 * m) * 0.46f, rx = m + lw + m, rw = W - m - rx;
                float cs = Math.Min(lw, bottom - top), cx0 = m + (lw - cs) / 2;
                bool hov = v.Hover == "pick:open";
                Fill(batch, cx0, top, cs, cs, hov ? Line : Panel);
                string? jobItem = job.RecipeOut ?? job.AssignedItem;
                bool idle = job.Recipe == null && job.Assigned == null;
                float band = cs * 0.3f;
                if (!idle && jobItem != null && Tuning.Current.ShowIcons && IconOf(jobItem) is { } icon)
                {
                    Image(batch, icon, cx0 + cs * 0.06f, top + cs * 0.02f, cs * 0.88f, cs * 0.88f, job.Recipe ?? "");
                    Fill(batch, cx0, top, cs, cs - band, Hex(sk.Bg, 0.25f));   // dim slightly so the tag reads
                }
                else
                {
                    // nothing to do: a big plus
                    float pl = cs * 0.3f, th = cs * 0.05f, pcx = cx0 + cs / 2, pcy = top + (cs - band) / 2;
                    Fill(batch, pcx - pl / 2, pcy - th / 2, pl, th, hov ? Hover : Muted);
                    Fill(batch, pcx - th / 2, pcy - pl / 2, th, pl, hov ? Hover : Muted);
                }
                string tag = job.Assigned != null ? "ASSIGNED" : job.Recipe != null ? "CURRENT JOB" : "NO JOB";
                float tagW = TextW(font, tag, px * 0.7f) + px;
                Fill(batch, cx0 + cs * 0.04f, top + cs * 0.04f, tagW, px * 1.2f, job.Assigned != null ? Accent : Panel);
                Text(batch, font, tag, cx0 + cs * 0.04f + px * 0.5f, top + cs * 0.04f + px * 0.25f, px * 0.7f, job.Assigned != null ? Bg : Muted, false, tagW);
                float by = top + cs - band;
                Fill(batch, cx0, by, cs, band, Hex(sk.Bg, 0.88f));
                float bx2 = cx0 + cs * 0.05f, bw2 = cs * 0.9f;
                Text(batch, font, idle ? "NO JOB" : (job.Assigned ?? job.Recipe ?? "").ToUpperInvariant(), bx2, by + band * 0.1f, px * 1.15f, idle ? Muted : Txt, false, bw2);
                if (job.Recipe != null)
                {
                    Bar(bx2, by + band * 0.46f, bw2, band * 0.1f, job.Progress, Good);
                    Text(batch, font, $"PRODUCING  {job.Progress * 100:0}%  //  {Time(job.SecondsLeft)} LEFT", bx2, by + band * 0.66f, px * 0.75f, Good, false, bw2);
                }
                else if (job.Assigned != null)
                    Text(batch, font, (st.Problem != null ? "WAITING: " + st.Problem : "WAITING").ToUpperInvariant(), bx2, by + band * 0.6f, px * 0.75f, Warn, false, bw2);
                else Text(batch, font, "CLICK TO CHOOSE A PRODUCT", bx2, by + band * 0.55f, px * 0.75f, hov ? Hover : Muted, false, bw2);
                btns.Add(new AnyScreen.Btn("pick:open", cx0 / W, top / H, cs / W, cs / H));

                // right column
                float y = top;
                if (job.Needs is { Count: > 0 } needs)
                {
                    Text(batch, font, "REQUIRES  //  PER CRAFT", rx, y, px * 0.8f, Accent, false, rw);
                    y += px * 1.4f;
                    y += Needs(needs, rx, y, rw, rowH * 1.3f, true) + gap * 3;
                }
                var q = job.Assigned != null ? new List<PanelQueueEntry>() : (st.Queue ?? new()).Where(e => !e.Running).ToList();
                Text(batch, font, job.Assigned != null ? "QUEUE  //  ASSIGNED" : $"QUEUE  //  {q.Count}", rx, y, px * 0.8f, Accent, false, rw);
                y += px * 1.4f;
                float qs = Math.Min(rowH * 1.4f, rw / 5.6f);
                int perRow = Math.Max(1, (int)(rw / (qs * 1.12f)));
                int shown = Math.Min(q.Count, perRow * 2 - 1);
                for (int i = 0; i <= shown; i++)
                {
                    float qx = rx + i % perRow * qs * 1.12f, qy = y + i / perRow * qs * 1.15f;
                    if (i == shown)
                    {
                        // the + tile opens the picker
                        bool ph = v.Hover == "pick:open";
                        Fill(batch, qx, qy, qs, qs, ph ? Line : Panel);
                        float pl = qs * 0.4f, th = qs * 0.08f;
                        Fill(batch, qx + (qs - pl) / 2, qy + (qs - th) / 2, pl, th, ph ? Hover : Muted);
                        Fill(batch, qx + (qs - th) / 2, qy + (qs - pl) / 2, th, pl, ph ? Hover : Muted);
                        btns.Add(new AnyScreen.Btn("pick:open", qx / W, qy / H, qs / W, qs / H));
                        y = qy + qs + gap * 3;
                        break;
                    }
                    Fill(batch, qx, qy, qs, qs, Panel);
                    if (Tuning.Current.ShowIcons && q[i].ItemId != "" && IconOf(q[i].ItemId) is { } qi) Image(batch, qi, qx + qs * 0.08f, qy + qs * 0.04f, qs * 0.84f, qs * 0.84f, q[i].Name);
                    string qt = "x" + q[i].Times;
                    float qw = TextW(font, qt, px * 0.65f) + px * 0.4f;
                    Fill(batch, qx + qs - qw, qy + qs - px * 0.9f, qw, px * 0.9f, Hex(sk.Bg, 0.85f));
                    Text(batch, font, qt, qx + qs - qw / 2, qy + qs - px * 0.8f, px * 0.65f, Warn, true, qw);
                }
                foreach (var inv in st.Inventories)
                {
                    if (y + px * 1.4f > bottom) break;
                    bool ih = v.Hover == "tab:inv";
                    Text(batch, font, $"{inv.Label}  {inv.Fill * 100:0}%".ToUpperInvariant(), rx, y, px * 0.8f, ih ? Hover : Muted, false, rw * 0.45f);
                    Bar(rx + rw * 0.48f, y + px * 0.2f, rw * 0.52f, px * 0.5f, inv.Fill, inv.Fill > 0.9 ? Warn : Accent);
                    btns.Add(new AnyScreen.Btn("tab:inv", rx / W, y / H, rw / W, px * 1.2f / H));
                    y += px * 1.5f;
                }
                break;
            }
            case "home":
            {
                // left: power switch, state, the current job as a big icon, the queue as small icons
                // right: quick options (the block's own settings, minus screen/visual ones), then inventories
                float lx = m, lw = (W - 2 * m) * 0.42f, rx = m + lw + m, rw = W - m - rx;
                float y = top;
                Text(batch, font, (!st.Functional ? "STRUCTURAL DAMAGE" : st.Working ? "SYSTEMS NOMINAL" : "STANDBY").ToUpperInvariant(), lx, y, px * 0.9f, st.Working ? Good : Warn, false, lw);
                y += px * 1.6f;
                if (st.Problem != null) { Text(batch, font, ("BLOCKED: " + st.Problem).ToUpperInvariant(), lx, y, px * 0.8f, Warn, false, lw); y += px * 1.5f; }

                if (st.Prod is { } job)
                {
                    // current job: big product icon, name, progress (click -> PRODUCTION)
                    float bh = Math.Min(rowH * 2.6f, (bottom - y) * 0.45f);
                    bool hov = v.Hover == "tab:prod";
                    Fill(batch, lx, y, lw, bh, hov ? Line : Panel);
                    float ic = bh * 0.84f;
                    string? jobItem = job.RecipeOut ?? job.AssignedItem;
                    if (jobItem != null && Tuning.Current.ShowIcons && IconOf(jobItem) is { } icon) Image(batch, icon, lx + bh * 0.08f, y + bh * 0.08f, ic, ic, job.Recipe ?? "");
                    else Fill(batch, lx + bh * 0.08f, y + bh * 0.08f, ic, ic, Bg);
                    float tx = lx + bh, tw = lw - bh - m * 0.3f;
                    Text(batch, font, job.Assigned != null ? "ASSIGNED PRODUCT" : "CURRENT JOB", tx, y + bh * 0.1f, px * 0.7f, job.Assigned != null ? Accent : Muted, false, tw);
                    Text(batch, font, (job.Assigned ?? job.Recipe ?? "NOT ASSIGNED").ToUpperInvariant(), tx, y + bh * 0.32f, px, job.Recipe == null && job.Assigned == null ? Muted : Txt, false, tw);
                    if (job.Recipe != null)
                    {
                        Bar(tx, y + bh * 0.62f, tw, bh * 0.1f, job.Progress, Good);
                        Text(batch, font, $"PRODUCING  {job.Progress * 100:0}%  //  {Time(job.SecondsLeft)} LEFT", tx, y + bh * 0.76f, px * 0.7f, Good, false, tw);
                    }
                    else if (job.Assigned != null)
                        Text(batch, font, (st.Problem != null ? "WAITING: " + st.Problem : "WAITING").ToUpperInvariant(), tx, y + bh * 0.7f, px * 0.7f, Warn, false, tw);
                    btns.Add(new AnyScreen.Btn("tab:prod", lx / W, y / H, lw / W, bh / H));
                    y += bh + gap * 2;

                    // what the job needs, per craft, against what the machine holds
                    if (job.Needs is { Count: > 0 } needs && y + rowH * 1.9f < bottom)
                    {
                        Text(batch, font, "REQUIRES  //  PER CRAFT", lx, y, px * 0.75f, Accent, false, lw);
                        y += px * 1.3f;
                        y += Needs(needs, lx, y, lw, rowH * 1.25f, true) + gap * 2;
                    }

                    // queue: small icons with counts
                    var q = job.Assigned != null ? new List<PanelQueueEntry>() : (st.Queue ?? new()).Where(e => !e.Running).ToList();
                    if (job.Assigned == null) Text(batch, font, $"QUEUE  //  {q.Count}", lx, y, px * 0.75f, Accent, false, lw);
                    y += px * 1.3f;
                    float qs = Math.Min(rowH * 1.1f, lw / 6.5f);
                    if (q.Count == 0 && job.Assigned == null) Text(batch, font, "EMPTY  //  ASSIGN A PRODUCT IN PRODUCTION", lx, y + qs * 0.3f, px * 0.7f, Muted, false, lw);
                    int perRow = Math.Max(1, (int)(lw / (qs * 1.12f)));
                    for (int i = 0; i < q.Count; i++)
                    {
                        float qx = lx + i % perRow * qs * 1.12f, qy = y + i / perRow * qs * 1.15f;
                        if (qy + qs > bottom) break;
                        Fill(batch, qx, qy, qs, qs, Panel);
                        if (Tuning.Current.ShowIcons && q[i].ItemId != "" && IconOf(q[i].ItemId) is { } qi) Image(batch, qi, qx + qs * 0.1f, qy + qs * 0.05f, qs * 0.8f, qs * 0.8f, q[i].Name);
                        Text(batch, font, $"x{q[i].Times}", qx + qs * 0.95f, qy + qs * 0.66f, px * 0.6f, Warn, false, qs);
                        btns.Add(new AnyScreen.Btn("tab:prod", qx / W, qy / H, qs / W, qs / H));
                    }
                }

                // right: quick options
                float ry = top;
                var skip = new[] { "INFO", "LCD PANEL", "BLOCK VISUALS", "POWERABLE" };
                var quick = (t.Host ?? new()).Where(sec => !skip.Contains(sec.Title))
                                             .SelectMany(sec => sec.Opts).Where(o => o.Kind is "toggle" or "enum" or "number" or "button").ToList();
                Text(batch, font, "QUICK OPTIONS", rx, ry, px * 0.75f, Accent, false, rw * 0.6f);
                Text(batch, font, "ALL >", rx + rw - W * 0.04f, ry, px * 0.75f, v.Hover == "tab:details" ? Hover : Muted, true, W * 0.08f);
                btns.Add(new AnyScreen.Btn("tab:details", (rx + rw - W * 0.08f) / W, ry / H, W * 0.08f / W, px * 1.2f / H));
                ry += px * 1.4f;
                if (quick.Count == 0) { Text(batch, font, "NO SETTINGS", rx, ry, px * 0.8f, Muted, false, rw); ry += px * 1.5f; }
                foreach (var o in quick)
                {
                    if (ry + rowH > bottom - (st.Inventories.Count > 0 ? rowH * 1.2f : 0)) break;
                    OptRow(o, rx, rw, ry);
                    ry += rowH + gap;
                }
                // then inventories: one line each with a fill bar (click -> INVENTORY)
                foreach (var inv in st.Inventories)
                {
                    if (ry + px * 1.4f > bottom) break;
                    ry += gap;
                    bool hov = v.Hover == "tab:inv";
                    Text(batch, font, $"{inv.Label}  {inv.Fill * 100:0}%".ToUpperInvariant(), rx, ry, px * 0.75f, hov ? Hover : Muted, false, rw * 0.45f);
                    Bar(rx + rw * 0.48f, ry + px * 0.2f, rw * 0.52f, px * 0.45f, inv.Fill, inv.Fill > 0.9 ? Warn : Accent);
                    btns.Add(new AnyScreen.Btn("tab:inv", rx / W, ry / H, rw / W, px * 1.2f / H));
                    ry += px * 1.3f;
                }
                break;
            }
            case "details":
                Options(t.Host ?? new());
                break;
            case "prod":
            {
                if (st.Prod is { } job)
                {
                    // bigger rows and text than the other pages: icons must read from a step back
                    float rh = rowH * 1.3f, pp = px * 1.25f;
                    // this block is a machine: current job on top; recipes (tap = queue one) on the left;
                    // queue and inventories on the right
                    float y = top;
                    string headline = job.Assigned != null ? "ASSIGNED: " + job.Assigned : job.Recipe ?? "NOT ASSIGNED";
                    Text(batch, font, headline.ToUpperInvariant(), m, y, pp * 1.1f, job.Assigned != null ? Accent : job.Recipe == null ? Muted : Txt, false, W * 0.5f);
                    Text(batch, font, job.Recipe != null ? $"{job.Progress * 100:0}%  //  {Time(job.SecondsLeft)} LEFT" : st.Problem != null ? ("WAITING: " + st.Problem).ToUpperInvariant() : "NOTHING IN PRODUCTION", W - m - W * 0.2f, y + pp * 0.15f, pp * 0.9f, job.Recipe != null ? Good : st.Problem != null ? Warn : Muted, true, W * 0.4f);
                    y += pp * 1.7f;
                    Bar(m, y, W - 2 * m, rh * 0.22f, job.Recipe == null ? 0 : job.Progress, Good);
                    y += rh * 0.22f + gap * 3;
                    if (job.Needs is { Count: > 0 } needs)
                    {
                        Text(batch, font, "REQUIRES", m, y + rh * 0.3f, pp * 0.75f, Accent, false, W * 0.12f);
                        y += Needs(needs, m + W * 0.13f, y, W - 2 * m - W * 0.13f, rh * 1.0f, true) + gap * 3;
                    }

                    float lw = (W - 2 * m) * 0.44f, rx = m + lw + m * 0.8f, rw = W - m - rx;
                    var recs = job.Recipes ?? new();
                    Text(batch, font, $"RECIPES  //  {recs.Count}", m, y, pp * 0.85f, Accent, false, lw);
                    Text(batch, font, "CLICK = ASSIGN   +1 = ONE-OFF", m + lw - W * 0.12f, y + pp * 0.1f, pp * 0.7f, Muted, true, W * 0.24f);
                    float listTop = y + pp * 1.4f;
                    {
                        int f = Math.Max(1, (int)((bottom - listTop) / (rh + gap)));
                        int scroll = Math.Clamp(AnyScreen.ScrollOf(key), 0, Math.Max(0, recs.Count - f));
                        AnyScreen.SetScroll(key, scroll);
                        string lastCat = "";
                        for (int i = 0; i < f && scroll + i < recs.Count; i++)
                        {
                            var r = recs[scroll + i];
                            float ry = listTop + i * (rh + gap);
                            // the row assigns the product; the small +1 at its end queues one (one-off)
                            string id = "term:assign:" + r.Index, one = "term:rec:" + r.Index;
                            bool hov = v.Hover == id, hovOne = v.Hover == one, isAssigned = r.Index == job.AssignedIndex;
                            Fill(batch, m, ry, lw, rh, hov ? Line : Panel);
                            if (isAssigned) Fill(batch, m, ry, Math.Max(3, rh * 0.12f), rh, Accent);
                            if (Tuning.Current.ShowIcons && r.ItemId != null && IconOf(r.ItemId) is { } icon) Image(batch, icon, m + rh * 0.08f, ry + rh * 0.08f, rh * 0.84f, rh * 0.84f, r.Name);
                            Text(batch, font, r.Name.ToUpperInvariant(), m + rh * 1.1f, ry + rh * 0.1f, pp * 0.85f, hov ? Hover : Txt, false, lw - rh * 1.2f);
                            if (r.In is { Count: > 0 } rin && Tuning.Current.ShowIcons)
                                Needs(rin, m + rh * 1.1f, ry + rh * 0.5f, lw - rh * 3.3f, rh * 0.46f, false);
                            else
                            {
                                string sub = r.Inputs != "" ? r.Inputs : r.Category;
                                Text(batch, font, sub.ToUpperInvariant(), m + rh * 1.1f, ry + rh * 0.55f, pp * 0.6f, Muted, false, lw - rh * 1.2f);
                            }
                            if (isAssigned) Text(batch, font, "ASSIGNED", m + lw - rh * 2.1f, ry + (rh - pp * 0.7f) / 2, pp * 0.7f, Accent, true, rh * 2);
                            else if (hov) Text(batch, font, "ASSIGN", m + lw - rh * 2.1f, ry + (rh - pp * 0.7f) / 2, pp * 0.7f, Hover, true, rh * 2);
                            Btn(one, m + lw - rh * 0.9f, ry + rh * 0.15f, rh * 0.8f, rh * 0.7f, "+1", hovOne ? Hover : Line, Panel, hovOne ? Hover : Muted);
                            btns.Add(new AnyScreen.Btn(id, m / W, ry / H, lw / W, rh / H));
                            lastCat = r.Category;
                        }
                        if (recs.Count > f)
                        {
                            float sx = m + lw + m * 0.15f, h = bottom - listTop, th = Math.Max(h * f / recs.Count, rh);
                            Fill(batch, sx, listTop, m * 0.3f, h, Panel);
                            Fill(batch, sx, listTop + (h - th) * scroll / Math.Max(1, recs.Count - f), m * 0.3f, th, Line);
                        }
                        if (recs.Count == 0) Text(batch, font, "NO RECIPES", m + lw / 2, listTop + rh, pp, Muted, true, lw);
                    }

                    // right column: queue, then each inventory with its fill bar and contents
                    float qy = y;
                    var q = st.Queue ?? new();
                    Text(batch, font, $"QUEUE  //  {q.Count}", rx, qy, pp * 0.85f, Accent, false, rw * 0.6f);
                    if (job.Assigned != null) Btn("term:unassign", rx + rw * 0.62f, qy - rh * 0.1f, rw * 0.38f, rh * 0.7f, "UNASSIGN", Bad, Panel, Bad);
                    else if (q.Count > 0) Btn("clear", rx + rw * 0.62f, qy - rh * 0.1f, rw * 0.38f, rh * 0.7f, "CLEAR", Bad, Panel, Bad);
                    qy += pp * 1.4f;
                    float sh = rh * 0.8f;
                    if (q.Count == 0) { Text(batch, font, "EMPTY", rx, qy + sh * 0.2f, pp * 0.8f, Muted, false, rw); qy += sh; }
                    for (int i = 0; i < q.Count && i < 4; i++)
                    {
                        var e = q[i];
                        string id = e.Running ? "dq:run" : "dq:" + i;
                        bool hov = v.Hover == id;
                        Fill(batch, rx, qy, rw, sh, hov ? Line : Panel);
                        if (e.Running) Fill(batch, rx, qy, Math.Max(3, sh * 0.12f), sh, Good);
                        Text(batch, font, (e.Times >= 1000 ? $"{e.Name}  (ASSIGNED)" : $"{e.Name}  x{e.Times}").ToUpperInvariant(), rx + sh * 0.3f, qy + (sh - pp * 0.8f) / 2, pp * 0.8f, hov ? Hover : Txt, false, rw * 0.7f);
                        Text(batch, font, hov ? "REMOVE" : e.Running ? "RUNNING" : "", rx + rw * 0.86f, qy + (sh - pp * 0.7f) / 2, pp * 0.7f, hov ? Bad : Good, true, rw * 0.26f);
                        btns.Add(new AnyScreen.Btn(id, rx / W, qy / H, rw / W, sh / H));
                        qy += sh + gap;
                    }
                    if (q.Count > 4) { Text(batch, font, $"+{q.Count - 4} MORE", rx, qy, pp * 0.7f, Muted, false, rw); qy += pp; }
                    qy += gap * 3;
                    foreach (var inv in st.Inventories)
                    {
                        if (qy > bottom - sh) break;
                        Text(batch, font, $"{inv.Label}  {inv.Fill * 100:0}%".ToUpperInvariant(), rx, qy, pp * 0.8f, Txt, false, rw * 0.5f);
                        Bar(rx + rw * 0.5f, qy + pp * 0.2f, rw * 0.5f, pp * 0.5f, inv.Fill, inv.Fill > 0.9 ? Warn : Accent);
                        qy += pp * 1.3f;
                        if (inv.Items.Count == 0) { Text(batch, font, "EMPTY", rx, qy, pp * 0.7f, Muted, false, rw); qy += pp * 1.2f; }
                        foreach (var it in inv.Items)
                        {
                            if (qy > bottom - pp) break;
                            if (Tuning.Current.ShowIcons && IconOf(it.Id) is { } icon) Image(batch, icon, rx, qy - pp * 0.2f, pp * 1.3f, pp * 1.3f, it.Name);
                            Text(batch, font, it.Name.ToUpperInvariant(), rx + pp * 1.6f, qy, pp * 0.8f, Txt, false, rw * 0.65f);
                            Text(batch, font, Amount(it.Amount), rx + rw - rw * 0.1f, qy, pp * 0.75f, Good, true, rw * 0.2f);
                            qy += pp * 1.45f;
                        }
                        qy += gap * 2;
                    }
                }
                else
                {
                    // a plain screen: every production machine on the grid; tap one to open it
                    var ms = t.Machines!;
                    List(ms.Count, (i, y) =>
                    {
                        var mc = ms[i];
                        string id = "term:sel:" + mc.Key;
                        bool hov = v.Hover == id;
                        Fill(batch, m, y, W - 2 * m - m * 0.6f, rowH, hov ? Line : Panel);
                        Fill(batch, m, y, Math.Max(3, rowH * 0.12f), rowH, !mc.Working ? Bad : mc.Recipe != null ? Good : Muted);
                        Text(batch, font, mc.Name.ToUpperInvariant(), m + rowH * 0.4f, y + (rowH - px) / 2, px, hov ? Hover : Txt, false, W * 0.32f);
                        Text(batch, font, (mc.Recipe ?? "IDLE").ToUpperInvariant(), W * 0.38f, y + (rowH - px * 0.85f) / 2, px * 0.85f, mc.Recipe != null ? Txt : Muted, false, W * 0.22f);
                        if (mc.Recipe != null) Bar(W * 0.62f, y + rowH * 0.4f, W * 0.18f, rowH * 0.2f, mc.Progress, Good);
                        Text(batch, font, mc.Queue > 0 ? $"+{mc.Queue} QUEUED" : "", W - m - W * 0.08f, y + (rowH - px * 0.8f) / 2, px * 0.8f, Muted, true, W * 0.14f);
                        btns.Add(new AnyScreen.Btn(id, m / W, y / H, (W - 2 * m) / W, rowH / H));
                    });
                }
                break;
            }
            case "inv":
            {
                var rows = new List<(PanelInventory Inv, PanelItem? Item)>();
                foreach (var inv in st.Inventories) { rows.Add((inv, null)); foreach (var it in inv.Items) rows.Add((inv, it)); }
                List(rows.Count, (i, y) =>
                {
                    var (inv, it) = rows[i];
                    if (it == null)
                    {
                        Text(batch, font, inv.Label.ToUpperInvariant(), m, y + rowH * 0.3f, px * 0.85f, Accent, false, W * 0.4f);
                        Text(batch, font, inv.Items.Count == 0 ? "EMPTY" : $"{inv.Fill * 100:0}%", W * 0.5f, y + rowH * 0.3f, px * 0.85f, Muted, false, W * 0.1f);
                        Bar(W * 0.6f, y + rowH * 0.42f, W * 0.4f - m * 1.6f, rowH * 0.18f, inv.Fill, inv.Fill > 0.9 ? Warn : Accent);
                        return;
                    }
                    Fill(batch, m, y, W - 2 * m - m * 0.6f, rowH, Panel);
                    if (Tuning.Current.ShowIcons && IconOf(it.Id) is { } icon) Image(batch, icon, m + rowH * 0.1f, y + rowH * 0.08f, rowH * 0.84f, rowH * 0.84f, it.Name);
                    Text(batch, font, it.Name.ToUpperInvariant(), m + rowH * 1.1f, y + (rowH - px) / 2, px, Txt, false, W * 0.6f);
                    Text(batch, font, Amount(it.Amount), W - m - W * 0.1f, y + (rowH - px) / 2, px, Good, true, W * 0.16f);
                });
                break;
            }
            default:   // "cp": the grid's blocks, then a block's page
                {
                    // filters: block type (cycled with < >) and "problems only"
                    var types = t.Blocks.Select(b => b.Type).Where(x => x != "").Distinct().OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
                    var (fi, bad) = AnyScreen.FilterOf(key);
                    int n = types.Count + 1;
                    fi = ((fi % n) + n) % n;
                    string? type = fi == 0 ? null : types[fi - 1];
                    string q = AnyScreen.SearchOf(key);
                    bool typing = AnyScreen.TypingKey == key;
                    var shown = t.Blocks.Where(b => (type == null || b.Type == type) && (!bad || !b.Functional || !b.Working)
                                                    && (q == "" || b.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || b.Type.Contains(q, StringComparison.OrdinalIgnoreCase))).ToList();

                    float fh = rowH * 0.85f, fy = top;
                    // search box: click, then type on the keyboard (movement is blocked while typing)
                    float sx = m, sw = W * 0.3f;
                    {
                        bool hov = v.Hover == "filt:search";
                        Fill(batch, sx, fy, sw, fh, typing ? Accent : hov ? Hover : Line);
                        float bd = Math.Max(1.5f, fh * 0.05f);
                        Fill(batch, sx + bd, fy + bd, sw - 2 * bd, fh - 2 * bd, Bg);
                        bool caret = typing;
                        string label = q == "" && !typing ? "SEARCH..." : q.ToUpperInvariant() + (caret ? "_" : "");
                        Text(batch, font, label, sx + fh * 0.3f, fy + (fh - px) / 2, px, q == "" && !typing ? Muted : Txt, false, sw - fh * 0.6f);
                        btns.Add(new AnyScreen.Btn("filt:search", sx / W, fy / H, sw / W, fh / H));
                    }
                    float fx = sx + sw + m, fw = W * 0.3f;
                    Btn("filt:prev", fx, fy, fh, fh, "<", Line, Panel, Txt);
                    Text(batch, font, (type ?? "ALL TYPES").ToUpperInvariant(), fx + fw / 2, fy + (fh - px) / 2, px, type == null ? Muted : Accent, true, fw - 2.4f * fh);
                    Btn("filt:next", fx + fw - fh, fy, fh, fh, ">", Line, Panel, Txt);
                    Btn("filt:bad", fx + fw + m, fy, W * 0.17f, fh, bad ? "PROBLEMS" : "ALL STATES", bad ? Warn : Line, Panel, bad ? Warn : Muted);
                    Text(batch, font, $"{shown.Count} / {t.Blocks.Count}", W - m - W * 0.05f, fy + (fh - px * 0.8f) / 2, px * 0.8f, Muted, true, W * 0.1f);
                    float from = fy + fh + gap * 3;
                    if (shown.Count == 0) Text(batch, font, "NO BLOCKS MATCH", W / 2, from + rowH, px, Muted, true, W - 2 * m);
                    List(shown.Count, (i, y) =>
                    {
                        var b = shown[i];
                        string id = "term:sel:" + b.Key;
                        bool hov = v.Hover == id;
                        Fill(batch, m, y, W - 2 * m - m * 0.6f, rowH, hov ? Line : Panel);
                        var dot = !b.Functional ? Bad : b.Enabled == false ? Muted : b.Working ? Good : Warn;
                        Fill(batch, m, y, Math.Max(3, rowH * 0.12f), rowH, dot);
                        Text(batch, font, b.Name.ToUpperInvariant(), m + rowH * 0.4f, y + (rowH - px) / 2, px, hov ? Hover : Txt, false, W * 0.55f);
                        if (b.Type != b.Name) Text(batch, font, b.Type.ToUpperInvariant(), W - m - W * 0.17f, y + (rowH - px * 0.8f) / 2, px * 0.8f, Muted, true, W * 0.32f);
                        btns.Add(new AnyScreen.Btn(id, m / W, y / H, (W - 2 * m) / W, rowH / H));
                    }, from);
                }
                break;
        }

        // footer: what the controls do on this page; a status message replaces it for a few seconds
        Fill(batch, 0, H - footH, W, footH, Panel);
        Fill(batch, 0, H - footH, W, Math.Max(1, H * 0.002f), Line);
        float fpx = footH * 0.45f;
        if (v.Status != "") Text(batch, font, v.Status.ToUpperInvariant(), W / 2, H - footH + (footH - fpx) / 2, fpx, Warn, true, W * 0.9f);
        else
        {
            string tips = tab switch
            {
                "home" when pick == "produce" => "CLICK  +1     CTRL  x10     SHIFT  x100     BOTH  x1000     RIGHT CLICK  REMOVE     WHEEL  PAGE",
                "home" when pick != null => "CLICK  ASSIGN PRODUCT     CLICK ASSIGNED  UNASSIGN     RIGHT CLICK  CLOSE",
                "home" when st.Prod is { NoMachine: false } => "CLICK JOB OR +  CHOOSE PRODUCT     RIGHT CLICK  BACK",
                "details" => "CLICK / F  PRESS     WHEEL  SCROLL     CTRL + WHEEL  ADJUST OPTION     RIGHT CLICK  HOME",
                "prod" when st.Prod != null => "CLICK RECIPE  ASSIGN PRODUCT     +1  ONE-OFF     CLICK JOB  REMOVE     WHEEL  SCROLL RECIPES",
                "prod" => "CLICK / F  OPEN MACHINE     WHEEL  SCROLL",
                "cp" when AnyScreen.TypingKey == key => "TYPE TO SEARCH     BACKSPACE  DELETE     ENTER  DONE     ESC  CLEAR",
                "cp" => "CLICK / F  OPEN BLOCK     CLICK SEARCH  TYPE A NAME     < >  FILTER BY TYPE     WHEEL  SCROLL",
                "inv" => "WHEEL  SCROLL",
                _ => "CLICK / F  PRESS     RIGHT CLICK  BACK",
            };
            Text(batch, font, tips, W / 2, H - footH + (footH - fpx) / 2, fpx, Muted, true, W * 0.94f);
        }
    }

    // ---------------- mouse wheel + toolbar blocker ----------------

    private static readonly object ToolbarBlocker = new();
    private static ToolbarInputHandlerComponent? _blockedToolbar;
    private static float _wheelAcc;
    private static readonly DigitalInput AdjustKey = PluginKeys.Get("adjust", "Keyboard::Control");
    private static bool _loggedWheel;

    /// <summary>Called with every aim update: while a themed screen is aimed, the wheel scrolls it and the toolbar is blocked.</summary>
    private static void PollWheel((string? Key, bool On) any)
    {
        bool aiming = any.Key != null && any.On;
        try
        {
            if (aiming && _blockedToolbar == null)
            {
                var client = Sessions.Client;
                var e = client?.GetEntitiesOfType<ToolbarInputHandlerComponent>().FirstOrDefault();
                if (e != null && Find<ToolbarInputHandlerComponent>(e) is { } tb) { tb.AddBlocker(ToolbarBlocker); _blockedToolbar = tb; }
            }
            else if (!aiming && _blockedToolbar != null) { _blockedToolbar.RemoveBlocker(ToolbarBlocker); _blockedToolbar = null; }
        }
        catch (Exception ex) { if (LoggedTerm.Add("toolbar")) Log.Write($"Proof 10: toolbar blocker failed: {ex.GetType().Name}: {ex.Message}"); }

        if (!aiming) { _wheelAcc = 0; return; }
        float w;
        try { w = Singleton<InputDeviceManager>.Instance.Mouse?.GetAnalogState(MouseInputs.VerticalWheel) ?? 0; }
        catch { return; }
        if (w != 0 && !_loggedWheel) { _loggedWheel = true; Log.Write($"Proof 10: mouse wheel value {w} (first seen)"); }
        // wheel values are per notch (often +-1 or +-120): one row per notch, wheel down = scroll down
        float notch = Math.Abs(w) >= 60 ? w / 120f : w;
        _wheelAcc += notch;
        int rows = (int)_wheelAcc;
        if (rows == 0) return;
        _wheelAcc -= rows;
        bool ctrl;
        try { ctrl = Singleton<InputDeviceManager>.Instance.Keyboard?.GetDigitalState(AdjustKey) ?? false; } catch { ctrl = false; }
        if (ctrl) AnyScreen.Adjust(rows);   // Ctrl + wheel: change the option under the crosshair (wheel up = more)
        else AnyScreen.Scroll(-rows);
    }
}
