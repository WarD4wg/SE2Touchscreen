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
        => new TerminalView(batch, font, W, H, st, v, sk, key, btns).Draw();

    /// <summary>One draw of a terminal screen (the F menu): header, tab bar, the open page and the footer. Built for
    /// every draw; its fields are what the parts share. <see cref="Draw"/> reads as the outline; the pages live in
    /// TerminalView.*.cs.</summary>
    private sealed partial class TerminalView
    {
        // the draw call
        private readonly IDrawBatch batch;
        private readonly Font font;
        private readonly float W, H;
        private readonly PanelState st;
        private readonly AnyScreen.View v;
        private readonly Skin sk;
        private readonly string key;
        private readonly List<AnyScreen.Btn> btns;

        // set up by Setup / Header / TabBar / PageArea
        private TermInfo t = null!;
        private ColorSRGB Bg, Panel, Line, Txt, Muted, Accent, Good, Warn, Bad, Hover;
        private float Hu, m, uiK, hh, rowH, gap, px, rule;
        private string word = "";
        private int level;
        private bool gridMode, appTab;
        private List<(string Id, string Label)> tabs = null!, barTabs = null!;
        private OsInfo? os;
        private string homeTab = "", tab = "";
        private string? pick;
        private float ib, iy, igap, ix, headR, tgH, tgY, tH, ty, tgap, footH, top, bottom, fpx;
        private List<(string Id, string Kind, bool On)> icons = null!;
        private int fit;

        public TerminalView(IDrawBatch batch, Font font, float W, float H, PanelState st, AnyScreen.View v, Skin sk, string key, List<AnyScreen.Btn> btns)
        {
            this.batch = batch; this.font = font; this.W = W; this.H = H; this.st = st; this.v = v; this.sk = sk; this.key = key; this.btns = btns;
        }

        public void Draw()
        {
            Setup();
            if (t.Locked) { Locked(); return; }
            if (t.ScreenOff) { Standby(); return; }
            Header();
            TabBar();
            // proof 24: an app draws everything below the OS header
            if (appTab && OsAppById(tab[4..]) is { } app) { DrawApp(app); return; }
            PageArea();
            switch (tab)
            {
                case "home" when pick != null && st.Prod is { } pj: ProductPicker(pj); break;
                case "home" when st.Prod is { NoMachine: false } job: MachineHome(job); break;
                case "home": Home(); break;
                case "details": Options(t.Host ?? new()); break;
                case "prod": Production(); break;
                case "inv": Inventory(); break;
                default: Blocks(); break;   // "cp": the grid's blocks, then a block's page
            }
            Footer();
        }

        private void Setup()
        {
            t = st.Term!;
            Bg = Hex(sk.Bg); Panel = Hex(sk.Panel); Line = Hex(sk.Line); Txt = Hex(sk.Text); Muted = Hex(sk.Muted);
            Accent = Hex(sk.Accent); Good = Hex(sk.Good); Warn = Hex(sk.Warn); Bad = Hex(sk.Bad); Hover = Hex(sk.Good);
            Hu = H > W ? W * 0.75f : H;            // proof 25: a tall (rotated) screen sizes text from its width
            m = Math.Min(W, H) * 0.025f;           // margin
            uiK = _uiScale > 0 ? _uiScale : 1;      // step 2: bigger on physically small screens
            hh = Hu * 0.11f * Math.Min(uiK, 1.8f);  // header height
            rowH = Math.Max(Hu * 0.075f, 18f) * uiK; gap = rowH * 0.12f;
            px = rowH * 0.46f;
            rule = Math.Max(2, Hu * 0.004f);

            Fill(batch, 0, 0, W, H, Bg);

            // header: the screen's own block, its type and grid, its state
            Fill(batch, 0, 0, W, hh, Panel);
            Fill(batch, 0, hh - rule, W, rule, Accent);
        }

        /// <summary>The biometric lock: this player may not use the grid.</summary>
        private void Locked()
        {
            Text(batch, font, t.Grid.ToUpperInvariant(), m, hh * 0.25f, hh * 0.45f, Muted, false, W - 2 * m);
            Text(batch, font, "ACCESS DENIED", W / 2, H * 0.36f, H * 0.09f, Bad, true, W - 2 * m);
            Text(batch, font, "SORRY, YOUR BIOMETRICS ARE NOT RECOGNISED", W / 2, H * 0.5f, H * 0.045f, Txt, true, W - 2 * m);
            Text(batch, font, "CONTACT THE OWNER OF THIS GRID", W / 2, H * 0.58f, H * 0.035f, Muted, true, W - 2 * m);
        }

        /// <summary>The screen's block is switched off: a standby page with POWER UP.</summary>
        private void Standby()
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
        }

        private void Header()
        {
            (word, level) = BlockPanel.StatusWord(st);
            gridMode = v.Tab == "cp";
            tabs = TermTabs(st);
            // proof 24: a new grid opens on SYSTEM (set it up once); a plain LCD opens on its pinned home app
            os = st.Os;
            homeTab = os == null ? "home" : !os.SetUp ? "app:sys" : os.Home != "" ? "app:" + os.Home : "home";
            tab = gridMode ? "cp" : v.Tab == BlockPanel.TabStatus ? homeTab : v.Tab;
            appTab = !gridMode && tab.StartsWith("app:") && os != null && os.Apps.Contains(tab[4..]);
            if (!gridMode && !appTab && !tabs.Any(x => x.Id == tab)) tab = "home";
            pick = gridMode || st.Prod is not { NoMachine: false } ? null : AnyScreen.PickOf(key);

            // header right, proof 21: [POWER] [REQUESTS] then icons GRID / HOME / INVENTORY / SETTINGS
            ib = hh * 0.62f; iy = (hh - ib) / 2; igap = ib * 0.18f;
            icons = new List<(string Id, string Kind, bool On)>
            {
                ("tab:cp", "grid", gridMode || t.Selected != null),
                ("term:home", "home", !gridMode && tab == homeTab && t.Selected == null),
            };
            foreach (var a in os?.Apps ?? new()) if (a != os!.Home) icons.Add(("tab:app:" + a, "app:" + a, !gridMode && tab == "app:" + a));   // proof 24: apps
            if (st.Inventories.Count > 0) icons.Add(("tab:inv", "inv", !gridMode && tab == "inv"));
            icons.Add(("tab:details", "cog", !gridMode && tab is "details" or "prod"));
            ix = W - m - icons.Count * ib - (icons.Count - 1) * igap;
            headR = ix - m * 0.3f;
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
            tgH = ib; tgY = iy;   // (proof 22: REQUESTS moved next to the MODE switch on HOME)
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
        }

        private void TabBar()
        {

            // tab bar: only the advanced pages (settings / production / inventory); HOME and the grid list have none
            tH = rowH * 0.9f; ty = hh + m * 0.4f; tgap = m * 0.25f;
            barTabs = tabs.Where(x => x.Id != "home").ToList();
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
        }

        private void DrawApp(OsApp app)
        {
            IAppData? appData = null;
            st.Apps?.TryGetValue(app.Id, out appData);
            app.Draw(new OsDraw(batch, font, W, H, hh, st, v, sk, key, btns, appData));
        }

        /// <summary>The page body between the tab bar and the footer, and how many rows fit in it.</summary>
        private void PageArea()
        {
            footH = rowH * 0.7f;                    // control tips (or the last status message) along the bottom
            top = ty + tH + m * 0.6f; bottom = H - footH - m * 0.4f;
            fit = Math.Max(1, (int)((bottom - top) / (rowH + gap)));
        }

        private void Footer()
        {
            // footer: what the controls do on this page; a status message replaces it for a few seconds
            Fill(batch, 0, H - footH, W, footH, Panel);
            Fill(batch, 0, H - footH, W, Math.Max(1, H * 0.002f), Line);
            fpx = footH * 0.45f;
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

        // ---------------------------------------------------------------- shared helpers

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
