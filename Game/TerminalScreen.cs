using Keen.Game2.Simulation.WorldObjects.Characters;
using Keen.VRage.DCS.Components;
using Keen.Game2.Client.GameSystems.PlayerControl;
using Keen.Game2.Client.WorldObjects.Character;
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
        float Hu = H > W ? W * 0.75f : H;            // proof 25: a tall (rotated) screen sizes text from its width
        float m = Math.Min(W, H) * 0.025f;           // margin
        float uiK = _uiScale > 0 ? _uiScale : 1;      // step 2: bigger on physically small screens
        float hh = Hu * 0.11f * Math.Min(uiK, 1.8f);  // header height
        float rowH = Math.Max(Hu * 0.075f, 18f) * uiK, gap = rowH * 0.12f;
        float px = rowH * 0.46f;
        float rule = Math.Max(2, Hu * 0.004f);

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
        // small flat icons drawn as shapes (no icon font on screens): grid, home, inv, cog. hole = the tile's colour
        void Disc(float cx, float cy, float r, ColorSRGB c)
        {
            var pts = new Vector2[20];
            for (int i = 0; i < pts.Length; i++) { float a = i * MathF.PI * 2 / pts.Length; pts[i] = new Vector2(cx + r * MathF.Cos(a), cy + r * MathF.Sin(a)); }
            Poly(batch, c, pts);
        }
        void Icon(string kind, float x, float y, float sz, ColorSRGB c, ColorSRGB hole)
        {
            Vector2 P(float u, float w) => new(x + u * sz, y + w * sz);
            if (kind == "grid")
            {
                float s = sz * 0.42f, g = sz * 0.16f;   // 2 x 2 tiles
                for (int gx = 0; gx < 2; gx++) for (int gy = 0; gy < 2; gy++) Fill(batch, x + gx * (s + g), y + gy * (s + g), s, s, c);
            }
            else if (kind == "home")
            {
                Poly(batch, c, P(0.5f, 0.02f), P(1f, 0.48f), P(0f, 0.48f));                     // roof
                Fill(batch, x + sz * 0.16f, y + sz * 0.46f, sz * 0.68f, sz * 0.52f, c);           // walls
                Fill(batch, x + sz * 0.41f, y + sz * 0.64f, sz * 0.18f, sz * 0.34f, hole);        // door
            }
            else if (kind == "inv")
            {
                Fill(batch, x, y + sz * 0.1f, sz, sz * 0.24f, c);                                // lid
                Fill(batch, x + sz * 0.07f, y + sz * 0.4f, sz * 0.86f, sz * 0.55f, c);            // box
                Fill(batch, x + sz * 0.34f, y + sz * 0.5f, sz * 0.32f, sz * 0.1f, hole);          // handle
            }
            else // cog: 8 teeth round a disc with a hole
            {
                float cx = x + sz / 2, cy = y + sz / 2;
                for (int k = 0; k < 8; k++)
                {
                    float a = k * MathF.PI / 4, ca = MathF.Cos(a), sa = MathF.Sin(a), r0 = sz * 0.3f, r1 = sz * 0.5f, hw = sz * 0.09f;
                    Poly(batch, c, new Vector2(cx + ca * r0 - sa * hw, cy + sa * r0 + ca * hw), new Vector2(cx + ca * r1 - sa * hw, cy + sa * r1 + ca * hw),
                                   new Vector2(cx + ca * r1 + sa * hw, cy + sa * r1 - ca * hw), new Vector2(cx + ca * r0 + sa * hw, cy + sa * r0 - ca * hw));
                }
                Disc(cx, cy, sz * 0.36f, c);
                Disc(cx, cy, sz * 0.15f, hole);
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
        // proof 24: a new grid opens on SYSTEM (set it up once); a plain LCD opens on its pinned home app
        var os = st.Os;
        string homeTab = os == null ? "home" : !os.SetUp ? "app:sys" : os.Home != "" ? "app:" + os.Home : "home";
        string tab = gridMode ? "cp" : v.Tab == BlockPanel.TabStatus ? homeTab : v.Tab;
        bool appTab = !gridMode && tab.StartsWith("app:") && os != null && os.Apps.Contains(tab[4..]);
        if (!gridMode && !appTab && !tabs.Any(x => x.Id == tab)) tab = "home";
        string? pick = gridMode || st.Prod is not { NoMachine: false } ? null : AnyScreen.PickOf(key);

        // header right, proof 21: [POWER] [REQUESTS] then icons GRID / HOME / INVENTORY / SETTINGS
        float ib = hh * 0.62f, iy = (hh - ib) / 2, igap = ib * 0.18f;
        var icons = new List<(string Id, string Kind, bool On)>
        {
            ("tab:cp", "grid", gridMode || t.Selected != null),
            ("term:home", "home", !gridMode && tab == homeTab && t.Selected == null),
        };
        foreach (var a in os?.Apps ?? new()) if (a != os!.Home) icons.Add(("tab:app:" + a, "app:" + a, !gridMode && tab == "app:" + a));   // proof 24: apps
        if (st.Inventories.Count > 0) icons.Add(("tab:inv", "inv", !gridMode && tab == "inv"));
        icons.Add(("tab:details", "cog", !gridMode && tab is "details" or "prod"));
        float ix = W - m - icons.Count * ib - (icons.Count - 1) * igap;
        float headR = ix - m * 0.3f;
        for (int i = 0; i < icons.Count; i++)
        {
            var (id, kind, on) = icons[i];
            float x = ix + i * (ib + igap);
            bool hov = v.Hover == id;
            var tile = on ? Accent : hov ? Line : Bg;
            Fill(batch, x, iy, ib, ib, tile);
            if (kind.StartsWith("app:")) OsAppById(kind[4..])?.Icon(batch, x + ib * 0.22f, iy + ib * 0.22f, ib * 0.56f, on ? Bg : hov ? Hover : Muted, tile);
            else Icon(kind, x + ib * 0.22f, iy + ib * 0.22f, ib * 0.56f, on ? Bg : hov ? Hover : Muted, tile);
            btns.Add(new AnyScreen.Btn(id, x / W, iy / H, ib / W, ib / H));
        }
        float tgH = ib, tgY = iy;   // (proof 22: REQUESTS moved next to the MODE switch on HOME)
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
        if (!gridMode && !appTab && tab != "home" && pick == null)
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

        // proof 24: an app draws everything below the OS header
        if (appTab && OsAppById(tab[4..]) is { } app)
        {
            IAppData? appData = null;
            st.Apps?.TryGetValue(app.Id, out appData);
            app.Draw(new OsDraw(batch, font, W, H, hh, st, v, sk, key, btns, appData));
            return;
        }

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
                // product picker (proof 22): the machine's MODE decides what a tile does (queue: add / remove amounts,
                // assign: choose the one product). Search + category filter on top, a scrolling grid left, the hovered
                // product's details large on the right.
                float y = top;
                bool am = pj.AssignMode;
                var recsAll = pj.Recipes ?? new();
                var cats = recsAll.Select(r => r.Category).Where(c => c != "").Distinct().ToList();
                var (fi, _) = AnyScreen.FilterOf(key);
                int nc = cats.Count + 1;
                fi = ((fi % nc) + nc) % nc;
                string? cat = fi == 0 ? null : cats[fi - 1];
                string sq = AnyScreen.SearchOf(key);
                bool typing = AnyScreen.TypingKey == key;
                var recs = recsAll.Where(r => (cat == null || r.Category == cat) && (sq == "" || r.Name.Contains(sq, StringComparison.OrdinalIgnoreCase))).ToList();

                float fh = rowH * 0.9f;
                string mt = am ? "ASSIGN MODE" : "QUEUE MODE";
                float mtw = TextW(font, mt, px * 0.8f) + px * 1.4f;
                Fill(batch, m, y, mtw, fh, am ? Accent : Good);
                Text(batch, font, mt, m + mtw / 2, y + (fh - px * 0.8f) / 2, px * 0.8f, Bg, true, mtw * 0.92f);
                // search box: click, then type on the keyboard (movement is blocked while typing)
                float sx = m + mtw + m * 0.5f, sw = W * 0.25f;
                {
                    bool hov = v.Hover == "filt:search";
                    Fill(batch, sx, y, sw, fh, typing ? Accent : hov ? Hover : Line);
                    float bd = Math.Max(1.5f, fh * 0.05f);
                    Fill(batch, sx + bd, y + bd, sw - 2 * bd, fh - 2 * bd, Bg);
                    string label = sq == "" && !typing ? "SEARCH..." : sq.ToUpperInvariant() + (typing ? "_" : "");
                    Text(batch, font, label, sx + fh * 0.3f, y + (fh - px) / 2, px, sq == "" && !typing ? Muted : Txt, false, sw - fh * 0.6f);
                    btns.Add(new AnyScreen.Btn("filt:search", sx / W, y / H, sw / W, fh / H));
                }
                // category: < ALL / category >
                float fx = sx + sw + m * 0.5f, fw = W * 0.3f;
                Btn("pick:cat:prev", fx, y, fh, fh, "<", Line, Panel, Txt);
                Text(batch, font, (cat ?? "ALL PRODUCTS").ToUpperInvariant(), fx + fw / 2, y + (fh - px) / 2, px, cat == null ? Muted : Accent, true, fw - 2.4f * fh);
                Btn("pick:cat:next", fx + fw - fh, y, fh, fh, ">", Line, Panel, Txt);
                Text(batch, font, $"{recs.Count} / {recsAll.Count}", fx + fw + m * 0.5f, y + (fh - px * 0.8f) / 2, px * 0.8f, Muted, false, W * 0.08f);
                {
                    float cx = W - m - fh;
                    bool hov = v.Hover == "pick:close";
                    Fill(batch, cx, y, fh, fh, hov ? Bad : Panel);
                    Text(batch, font, "X", cx + fh / 2, y + (fh - px) / 2, px, hov ? Bg : Muted, true, fh);
                    btns.Add(new AnyScreen.Btn("pick:close", cx / W, y / H, fh / W, fh / H));
                }
                y += fh + gap * 3;

                // grid (left) scrolls by rows with the wheel; details panel (right)
                float gw = (W - 2 * m) * 0.68f, dx = m + gw + m * 0.6f, dw = W - m - dx;
                int cols = 6;
                float tg = m * 0.25f, sbw = m * 0.3f, ts = (gw - sbw - m * 0.3f - tg * (cols - 1)) / cols;
                int rowsFit = Math.Max(1, (int)((bottom - y + tg) / (ts + tg)));
                int totalRows = (recs.Count + cols - 1) / cols;
                int scroll = Math.Clamp(AnyScreen.ScrollOf(key), 0, Math.Max(0, totalRows - rowsFit));
                AnyScreen.SetScroll(key, scroll);
                var queued = new Dictionary<string, int>();
                foreach (var e in st.Queue ?? new()) if (e.Times < 1000 && e.ItemId != "") queued[e.ItemId] = (queued.TryGetValue(e.ItemId, out var qn) ? qn : 0) + e.Times;
                ProdRecipe? hovered = null;
                for (int k = scroll * cols; k < recs.Count && k < (scroll + rowsFit) * cols; k++)
                {
                    var r = recs[k];
                    int slot = k - scroll * cols;
                    float tx = m + slot % cols * (ts + tg), ty2 = y + slot / cols * (ts + tg);
                    bool isA = r.Index == pj.AssignedIndex;
                    string id = am ? $"pick:as:{r.Index}" + (isA ? ":on" : "") : $"pick:tile:{r.Index}";
                    string srcId = "pick:src:" + r.Index;
                    bool hov = v.Hover == id, srcHov = r.Sources > 1 && v.Hover == srcId;
                    if (hov || srcHov) hovered = r;
                    Fill(batch, tx, ty2, ts, ts, hov ? Line : Panel);
                    if (Tuning.Current.ShowIcons && r.ItemId != null && IconOf(r.ItemId) is { } ic) Image(batch, ic, tx + ts * 0.1f, ty2 + ts * 0.02f, ts * 0.8f, ts * 0.8f, r.Name);
                    float nb = ts * 0.24f;
                    Fill(batch, tx, ty2 + ts - nb, ts, nb, Hex(sk.Bg, 0.8f));
                    Text(batch, font, r.Name.ToUpperInvariant(), tx + ts / 2, ty2 + ts - nb + (nb - px * 0.62f) / 2, px * 0.62f, hov ? Hover : Txt, true, ts * 0.92f);
                    if (isA) { float e = Math.Max(2, ts * 0.04f); Fill(batch, tx, ty2, ts, e, Accent); Fill(batch, tx, ty2 + ts - e, ts, e, Accent); Fill(batch, tx, ty2, e, ts, Accent); Fill(batch, tx + ts - e, ty2, e, ts, Accent); }
                    if (!am && r.ItemId != null && queued.TryGetValue(r.ItemId, out var qc))
                    {
                        string bt = "x" + qc;
                        float bwid = TextW(font, bt, px * 0.7f) + px * 0.5f;
                        Fill(batch, tx + ts - bwid - ts * 0.04f, ty2 + ts * 0.04f, bwid, px * 0.95f, Warn);
                        Text(batch, font, bt, tx + ts - bwid / 2 - ts * 0.04f, ty2 + ts * 0.04f + px * 0.12f, px * 0.7f, Bg, true, bwid);
                    }
                    if (r.Sources > 1)
                    {
                        // recipe merger: source chip (top left) - AUTO or the locked source; click = next, right click = AUTO
                        // the source in use; accent when this machine has its own priority order
                        string sl = r.Source.ToUpperInvariant();
                        float sh = ts * 0.24f, sp = sh * 0.55f, sw2 = ts * 0.92f;
                        float sx2 = tx + ts * 0.04f, sy2 = ty2 + ts * 0.04f;
                        Fill(batch, sx2, sy2, sw2, sh, srcHov ? Hover : r.Locked ? Accent : Hex(sk.Bg, 0.85f));
                        Text(batch, font, sl + "  >", sx2 + sw2 / 2, sy2 + (sh - sp) / 2, sp, srcHov || r.Locked ? Bg : Txt, true, sw2 * 0.92f);
                        btns.Add(new AnyScreen.Btn(srcId, sx2 / W, sy2 / H, sw2 / W, sh / H));   // before the tile: first hit wins
                    }
                    btns.Add(new AnyScreen.Btn(id, tx / W, ty2 / H, ts / W, ts / H));
                }
                if (recs.Count == 0) Text(batch, font, recsAll.Count == 0 ? "NO RECIPES" : "NOTHING MATCHES", m + gw / 2, y + rowH, px, Muted, true, gw);
                if (totalRows > rowsFit)
                {
                    // scrollbar
                    float th = bottom - y, sbx = m + gw - sbw;
                    Fill(batch, sbx, y, sbw, th, Panel);
                    float thumb = Math.Max(th * rowsFit / totalRows, sbw * 2);
                    Fill(batch, sbx, y + (th - thumb) * scroll / Math.Max(1, totalRows - rowsFit), sbw, thumb, Accent);
                }

                // details: the hovered product, else the assigned one
                var show = hovered ?? (am ? recsAll.FirstOrDefault(r => r.Index == pj.AssignedIndex) : null);
                float dh = bottom - y;
                Fill(batch, dx, y, dw, dh, Panel);
                if (show is { } hr)
                {
                    float pad = px * 0.6f, isz = Math.Min(dw * 0.38f, dh * 0.34f);
                    if (Tuning.Current.ShowIcons && hr.ItemId != null && IconOf(hr.ItemId) is { } dic) Image(batch, dic, dx + pad, y + pad, isz, isz, hr.Name);
                    float nx = dx + pad * 2 + isz, nw = dx + dw - pad - nx;
                    Text(batch, font, hr.Name.ToUpperInvariant(), nx, y + pad + isz * 0.12f, px * 1.15f, Txt, false, nw);
                    bool isA = hr.Index == pj.AssignedIndex;
                    int qd = hr.ItemId != null && queued.TryGetValue(hr.ItemId, out var qv) ? qv : 0;
                    string sub = am ? (isA ? "ASSIGNED  //  RIGHT CLICK STOPS IT" : "CLICK TO ASSIGN")
                                    : qd > 0 ? $"QUEUED  x{qd}" : "CLICK TO ADD";
                    Text(batch, font, sub, nx, y + pad + isz * 0.12f + px * 1.6f, px * 0.75f, isA || qd > 0 ? Accent : Muted, false, nw);
                    if (hr.Category != "") Text(batch, font, hr.Category.ToUpperInvariant(), nx, y + pad + isz * 0.12f + px * 2.7f, px * 0.7f, Muted, false, nw);
                    if (hr.Sources > 1)
                    {
                        // recipe merger: which of the product's sources is in use
                        string sline = "USING " + hr.Source.ToUpperInvariant() + $"  //  {hr.Sources} SOURCES" + (hr.Locked ? "  //  OWN ORDER" : "  //  DEFAULT ORDER");
                        Text(batch, font, sline, nx, y + pad + isz * 0.12f + px * 3.7f, px * 0.65f, hr.Locked ? Accent : Good, false, nw);
                        Text(batch, font, "CLICK THE CHIP = NEXT SOURCE FIRST  //  RIGHT CLICK = DEFAULT", nx, y + pad + isz * 0.12f + px * 4.6f, px * 0.55f, Muted, false, nw);
                    }
                    if (hr.Extra != "") Text(batch, font, "ALSO MAKES " + hr.Extra.ToUpperInvariant(), nx, y + pad + isz * 0.12f + px * 5.5f, px * 0.6f, Muted, false, nw);
                    float infoEnd = y + pad + isz * 0.12f + px * (hr.Extra != "" ? 6.2f : hr.Sources > 1 ? 5.3f : 3.5f);
                    float yy = Math.Max(y + pad * 2 + isz, infoEnd + px * 0.4f);
                    Text(batch, font, "REQUIRES  //  PER CRAFT", dx + pad, yy, px * 0.8f, Accent, false, dw - 2 * pad);
                    yy += px * 1.4f;
                    float rr = Math.Min(rowH * 1.1f, (bottom - yy - pad) / Math.Max(1, hr.In?.Count ?? 1));
                    foreach (var a in hr.In ?? new())
                    {
                        if (yy + rr > bottom) break;
                        double have = Have(a.ItemId);
                        if (Tuning.Current.ShowIcons && IconOf(a.ItemId) is { } aic) Image(batch, aic, dx + pad, yy + rr * 0.05f, rr * 0.9f, rr * 0.9f, a.Name);
                        float ax = dx + pad + rr, aw = dx + dw - pad - ax;
                        Text(batch, font, a.Name.ToUpperInvariant(), ax, yy + rr * 0.08f, px * 0.85f, Txt, false, aw * 0.68f);
                        Text(batch, font, "x" + Amount(a.Amount), dx + dw - pad - aw * 0.15f, yy + rr * 0.08f, px * 0.9f, Txt, true, aw * 0.3f);
                        Text(batch, font, $"HAVE {Amount(have)}", ax, yy + rr * 0.08f + px * 1.05f, px * 0.7f, have >= a.Amount ? Good : Bad, false, aw);
                        yy += rr;
                    }
                }
                else Text(batch, font, "HOVER A PRODUCT", dx + dw / 2, y + dh * 0.45f, px * 0.85f, Muted, true, dw * 0.9f);
                break;
            }
            case "home" when st.Prod is { NoMachine: false } job:
            {
                // simple mode (proof 21): left = the job as a big card (icon fills it, name + bar on a band);
                // right = what it needs, the queue (+ opens the picker), inventories
                float lw = (W - 2 * m) * 0.46f, rx = m + lw + m, rw = W - m - rx;
                float cs = Math.Min(lw, bottom - top), cx0 = m + (lw - cs) / 2;
                string cardId = job.Assigned != null ? "pick:open:a" : "pick:open";
                bool hov = v.Hover == cardId;
                Fill(batch, cx0, top, cs, cs, hov ? Line : Panel);
                string? jobItem = job.RecipeOut ?? job.AssignedItem ?? job.NextItem;
                string? jobName = job.Assigned ?? job.Recipe ?? job.Next;
                bool idle = jobName == null;
                float band = cs * 0.3f;
                if (!idle && jobItem != null && Tuning.Current.ShowIcons && IconOf(jobItem) is { } icon)
                {
                    Image(batch, icon, cx0 + cs * 0.06f, top + cs * 0.02f, cs * 0.88f, cs * 0.88f, jobName ?? "");
                    Fill(batch, cx0, top, cs, cs - band, Hex(sk.Bg, 0.25f));   // dim slightly so the tag reads
                }
                else
                {
                    // nothing to do: a big plus
                    float pl = cs * 0.3f, th = cs * 0.05f, pcx = cx0 + cs / 2, pcy = top + (cs - band) / 2;
                    Fill(batch, pcx - pl / 2, pcy - th / 2, pl, th, hov ? Hover : Muted);
                    Fill(batch, pcx - th / 2, pcy - pl / 2, th, pl, hov ? Hover : Muted);
                }
                string tag = job.Assigned != null ? "ASSIGNED" : job.Recipe != null ? "CURRENT JOB" : job.Next != null ? "NEXT IN QUEUE"
                           : job.AssignMode ? "NOTHING ASSIGNED" : "NO JOB";
                float tagW = TextW(font, tag, px * 0.7f) + px;
                Fill(batch, cx0 + cs * 0.04f, top + cs * 0.04f, tagW, px * 1.2f, job.Assigned != null ? Accent : Panel);
                Text(batch, font, tag, cx0 + cs * 0.04f + px * 0.5f, top + cs * 0.04f + px * 0.25f, px * 0.7f, job.Assigned != null ? Bg : Muted, false, tagW);
                float by = top + cs - band;
                Fill(batch, cx0, by, cs, band, Hex(sk.Bg, 0.88f));
                float bx2 = cx0 + cs * 0.05f, bw2 = cs * 0.9f;
                Text(batch, font, idle ? (job.AssignMode ? "NO PRODUCT" : "NO JOB") : jobName!.ToUpperInvariant(), bx2, by + band * 0.1f, px * 1.15f, idle ? Muted : Txt, false, bw2);
                if (job.Recipe != null)
                {
                    Bar(bx2, by + band * 0.46f, bw2, band * 0.1f, job.Progress, Good);
                    Text(batch, font, $"PRODUCING  {job.Progress * 100:0}%  //  {Time(job.SecondsLeft)} LEFT", bx2, by + band * 0.66f, px * 0.75f, Good, false, bw2);
                }
                else if (!idle)
                    Text(batch, font, (st.Problem != null ? "WAITING: " + st.Problem : "WAITING").ToUpperInvariant(), bx2, by + band * 0.6f, px * 0.75f, Warn, false, bw2);
                else Text(batch, font, job.AssignMode ? "CLICK TO ASSIGN A PRODUCT" : "CLICK TO CHOOSE A PRODUCT", bx2, by + band * 0.55f, px * 0.75f, hov ? Hover : Muted, false, bw2);
                btns.Add(new AnyScreen.Btn(cardId, cx0 / W, top / H, cs / W, cs / H));

                // right column: MODE switch (+ REQUESTS in queue mode) first
                float y = top;
                {
                    float mh = rowH * 0.95f, segW = rw * 0.28f;
                    Text(batch, font, "MODE", rx, y + (mh - px * 0.8f) / 2, px * 0.8f, Accent, false, rw * 0.12f);
                    float sx0 = rx + rw * 0.13f;
                    void Seg(string mode, string label, float x, bool on, ColorSRGB onCol)
                    {
                        string id = "term:mode:" + mode;
                        bool h = v.Hover == id && !on;
                        Fill(batch, x, y, segW, mh, on ? onCol : h ? Line : Bg);
                        Text(batch, font, label, x + segW / 2, y + (mh - px * 0.85f) / 2, px * 0.85f, on ? Bg : h ? Hover : Muted, true, segW * 0.9f);
                        if (!on) btns.Add(new AnyScreen.Btn(id, x / W, y / H, segW / W, mh / H));
                    }
                    Seg("queue", "QUEUE", sx0, !job.AssignMode, Good);
                    Seg("assign", "ASSIGN", sx0 + segW, job.AssignMode, Accent);
                    float rqX = sx0 + segW * 2 + m * 0.5f, rqW = rx + rw - rqX;
                    if (!job.AssignMode)
                    {
                        const string rid = "term:requests";
                        bool h = v.Hover == rid;
                        Fill(batch, rqX, y, rqW, mh, h ? Line : Bg);
                        Fill(batch, rqX, y, Math.Max(3, mh * 0.1f), mh, job.RequestsOn ? Good : Muted);
                        Text(batch, font, job.RequestsOn ? "REQUESTS ON" : "REQUESTS OFF", rqX + rqW / 2, y + (mh - px * 0.8f) / 2, px * 0.8f, h ? Hover : job.RequestsOn ? Good : Muted, true, rqW * 0.85f);
                        btns.Add(new AnyScreen.Btn(rid, rqX / W, y / H, rqW / W, mh / H));
                    }
                    else Text(batch, font, "ONE PRODUCT, NONSTOP", rqX + rqW / 2, y + (mh - px * 0.7f) / 2, px * 0.7f, Muted, true, rqW * 0.9f);
                    y += mh + gap * 4;
                }
                if (job.Needs is { Count: > 0 } needs)
                {
                    Text(batch, font, "REQUIRES  //  PER CRAFT", rx, y, px * 0.8f, Accent, false, rw);
                    y += px * 1.4f;
                    y += Needs(needs, rx, y, rw, rowH * 1.3f, true) + gap * 3;
                }
                var q = job.AssignMode ? new List<PanelQueueEntry>() : (st.Queue ?? new()).Where(e => !e.Running).ToList();
                if (!job.AssignMode) { Text(batch, font, $"QUEUE  //  {q.Count}", rx, y, px * 0.8f, Accent, false, rw); y += px * 1.4f; }
                float qs = Math.Min(rowH * 1.4f, rw / 5.6f);
                int perRow = Math.Max(1, (int)(rw / (qs * 1.12f)));
                int shown = job.AssignMode ? -1 : Math.Min(q.Count, perRow * 2 - 1);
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
                    // a queue tile acts like its picker tile: click adds, right click removes (Ctrl / Shift amounts)
                    var qr = job.Recipes?.FirstOrDefault(r => r.ItemId == q[i].ItemId);
                    string? qid = qr != null ? "pick:tile:" + qr.Index : null;
                    bool qh = qid != null && v.Hover == qid;
                    Fill(batch, qx, qy, qs, qs, qh ? Line : Panel);
                    if (qid != null) btns.Add(new AnyScreen.Btn(qid, qx / W, qy / H, qs / W, qs / H));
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
                "home" when pick != null && AnyScreen.TypingKey == key => "TYPE TO SEARCH     BACKSPACE  DELETE     ENTER  DONE     ESC  CLEAR",
                "home" when pick != null && st.Prod is { AssignMode: true } => "CLICK  ASSIGN THIS PRODUCT     RIGHT CLICK ASSIGNED  STOP IT     RIGHT CLICK  CLOSE     WHEEL  SCROLL",
                "home" when pick != null => "CLICK  +1     CTRL  x10     SHIFT  x100     BOTH  x1000     RIGHT CLICK  REMOVE     WHEEL  SCROLL",
                "home" when st.Prod is { NoMachine: false, AssignMode: true } => "CLICK PRODUCT  CHANGE IT     RIGHT CLICK PRODUCT  STOP IT     MODE  SWITCH TO QUEUE",
                "home" when st.Prod is { NoMachine: false } => "CLICK JOB OR +  ADD JOBS     CLICK / RIGHT CLICK QUEUE ICON  +1 / -1     MODE  SWITCH TO ASSIGN",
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
    private const long LockDelayMs = 300;
    private static bool _aimWas;
    private static long _aimChanged;
    private static float _wheelAcc;
    private static readonly DigitalInput AdjustKey = PluginKeys.Get("adjust", "Keyboard::Control");
    private static bool _loggedWheel;

    // proof 27: why the grinder / welder went dead after the lock. Blocking the toolbar makes the game call
    // ToolToolbarHandlerComponent.StopHandling(isToolbarActive: false): that releases the player's control of the tool
    // (ReleaseControl -> RequestUnpossession) but leaves the tool equipped in the hands. When the lock lifts the toolbar
    // asks to equip the SAME tool again, CurrentTool does not change, so ToolsControlComponent (which only possesses a
    // tool when CurrentTool changes) never gives control back. Fix: after unlocking, possess the tool in hand again,
    // exactly as ToolsControlComponent.PossessTool does. Checked for a moment because the toolbar re-equips async.
    private const long RepossessWindowMs = 1000;
    private static long _repossessUntil;

    private static void RepossessTool()
    {
        var client = Sessions.Client;
        if (client == null) return;
        foreach (var e in client.GetEntitiesOfType<ToolsControlComponent>())
        {
            if (Find<ToolsControlComponent>(e) is not { } tc) continue;
            var controller = Bind.ReadAs<IControllable>(tc, "_controllable")?.Controller;
            if (controller == null) continue;                       // not the character the local player controls
            var tool = Bind.ReadAs<Entity>(tc, "_currentTool");
            var toolCtrl = tool?.AsInterface<IControllable>();
            if (toolCtrl == null) { _repossessUntil = 0; return; }  // empty hands: nothing to give back
            if (toolCtrl.Controller != null) return;                // still in control (or not released yet) - keep watching
            controller.RequestPossession(toolCtrl);
            Log.Write("Proof 27: toolbar unlocked - gave the player control of the tool in hand again");
            _repossessUntil = 0;
            return;
        }
    }

    // proof 27b: the lock only took control away from the tool, it stayed in the hands. Put it away for real while a
    // screen is in use; when the lock lifts the toolbar equips it again (a new tool entity, which the game possesses itself),
    // and RepossessTool stays as the fallback.
    private static void PutToolAway()
    {
        var client = Sessions.Client;
        if (client == null) return;
        foreach (var e in client.GetEntitiesOfType<ToolsControlComponent>())
        {
            if (Find<ToolsControlComponent>(e) is not { } tc) continue;
            if (Bind.ReadAs<IControllable>(tc, "_controllable")?.Controller == null) continue;
            var tools = Bind.ReadAs<ToolsComponent>(tc, "_tools");
            if (tools?.CurrentTool == null) return;
            _ = tools.RequestDequipTool();
            if (LoggedTerm.Add("putaway")) Log.Write("Proof 27b: toolbar locked on a screen - put the tool in hand away");
            return;
        }
    }

    /// <summary>Called with every aim update: while a themed screen is aimed, the wheel scrolls it and the toolbar is blocked.</summary>
    private static void PollWheel((string? Key, bool On) any)
    {
        bool aimNow = any.Key != null && any.On;
        // proof 26i: the toolbar lock only changes after the crosshair has stayed on / off a screen for a moment -
        // flicking over a screen edge toggled it fast, and each toggle left a frozen build ghost behind
        long now = Environment.TickCount64;
        if (aimNow != _aimWas) { _aimWas = aimNow; _aimChanged = now; }
        bool settled = now - _aimChanged >= LockDelayMs;
        bool aiming = settled ? aimNow : _blockedToolbar != null;
        try
        {
            if (aiming && _blockedToolbar == null)
            {
                var client = Sessions.Client;
                var e = client?.GetEntitiesOfType<ToolbarInputHandlerComponent>().FirstOrDefault();
                if (e != null && Find<ToolbarInputHandlerComponent>(e) is { } tb) { tb.AddBlocker(ToolbarBlocker); _blockedToolbar = tb; _repossessUntil = 0; PutToolAway(); }
            }
            else if (!aiming && _blockedToolbar != null)
            {
                _blockedToolbar.RemoveBlocker(ToolbarBlocker); _blockedToolbar = null;
                _repossessUntil = now + RepossessWindowMs;
            }
            if (!aiming && _repossessUntil != 0)
            {
                if (now > _repossessUntil) _repossessUntil = 0;
                else RepossessTool();
            }
        }
        catch (Exception ex) { if (LoggedTerm.Add("toolbar")) Log.Write($"Proof 10: toolbar blocker failed: {ex.GetType().Name}: {ex.Message}"); }

        if (!aiming || !aimNow) { _wheelAcc = 0; return; }   // the wheel scrolls once the toolbar is locked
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
