using System.Runtime.CompilerServices;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Lcd;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Render.Contracts;
using Keen.VRage.UI.Shared;
using SE2Core;

namespace SE2Touchscreen.Game;

/// <summary>
/// Step 3: cockpits and seats. A cockpit has several small screens; only its MAIN display (its biggest OS screen)
/// runs the full OS with the header. The other screens show their widgets only, edge to edge. The main display's
/// SCREENS app picks one of them and edits its widgets and their settings there, where they fit.
/// (Plain LCDs and machines are unchanged: every screen keeps its header.)
/// </summary>
internal static partial class Hooks
{
    // the block and screen being drawn right now (set by RenderAny), for apps that look at the block's other screens
    [ThreadStatic] private static Entity? _drawOwner;
    [ThreadStatic] private static int _drawSurface;
    // a dashboard's title instead of "DASHBOARD" (the SCREENS app shows "SCREEN 3"), and a bare screen's name
    [ThreadStatic] private static string? _infoTitle;

    /// <summary>A cockpit or seat block (the game's Cockpit / Seat components).</summary>
    private static bool IsCockpit(Entity e)
    {
        foreach (var c in e.Components)
        {
            string n = c.GetType().Name;
            if (n.StartsWith("Cockpit") || n.StartsWith("Seat")) return true;
        }
        return false;
    }

    /// <summary>The cockpit's main display: its OS screen with the most pixels (ties: the first). -1 when the block is
    /// not a cockpit with several screens, or none of its screens runs the OS. Same answer on server and client.</summary>
    private static int CockpitMain(Entity e, LcdMultiPanelComponent lcd)
    {
        if (lcd.SurfaceCount < 2 || !(IsCockpit(e) || HasKeyboard(lcd))) return -1;   // screen manager: any block with a keyboard too
        // the player's choice ("main=1" in a screen's text, set from SCREENS), looked up at most once a second
        var box = MainCache.GetValue(e, _ => new StrongBox<(long, int)>((-1000000, -1)));
        long now = Environment.TickCount64;
        if (now - box.Value.Item1 < 1000 && box.Value.Item2 < lcd.SurfaceCount && (box.Value.Item2 < 0 || IsOsContent((byte)lcd.GetSurfaceState(box.Value.Item2).Content)))
            return box.Value.Item2 >= 0 ? box.Value.Item2 : DefaultMain(lcd);
        int chosen = -1;
        for (int i = 0; i < lcd.SurfaceCount && chosen < 0; i++)
        {
            var s = lcd.GetSurfaceState(i);
            if (IsOsContent((byte)s.Content) && s.Text != null && s.Text.Contains("main") && OsText.Parse(s.Text).Get("main") == "1") chosen = i;
        }
        if (chosen < 0 && box.Value.Item2 >= 0) LogMainLost(e, lcd, box.Value.Item2);
        box.Value = (now, chosen);
        return chosen >= 0 ? chosen : DefaultMain(lcd);
    }

    private static readonly ConditionalWeakTable<Entity, StrongBox<(long, int)>> MainCache = new();

    /// <summary>Diagnostic (main display lost after a power off / on, Rikki 2026-12-14): the block had a chosen main
    /// screen and now none says main=1. Logs what each screen holds, so the log shows whether the text lost the mark
    /// or the screen's content changed.</summary>
    private static void LogMainLost(Entity e, LcdMultiPanelComponent lcd, int had)
    {
        try
        {
            var parts = new List<string>();
            for (int i = 0; i < lcd.SurfaceCount; i++)
            {
                var s = lcd.GetSurfaceState(i);
                string text = s.Text ?? "";
                parts.Add($"{i + 1}: content {(byte)s.Content}{(IsOsContent((byte)s.Content) ? " (OS)" : "")}, {text.Length} chars, main={OsText.Parse(text).Get("main")}");
            }
            Log.Write($"Main display lost on '{BlockRow(e).Name}' (was screen {had + 1}): {string.Join("; ", parts)}");
        }
        catch (Exception ex) { Log.Write($"Main display lost: log failed: {ex.GetType().Name}: {ex.Message}"); }
    }

    /// <summary>A block with a big screen and a small one (a machine's or generator's keyboard): its screens differ in
    /// size by 2x or more. Read from the block's definition, so the server and every client agree (the client has no
    /// production components to look at). Multi-screen LCD panels have equal screens and are left as they are.</summary>
    private static bool HasKeyboard(LcdMultiPanelComponent lcd)
    {
        try
        {
            var defs = lcd.Definition.Surfaces;
            if (defs.Length < 2) return false;
            long mn = long.MaxValue, mx = 0;
            for (int i = 0; i < defs.Length; i++) { long a = (long)defs[i].Resolution.X * defs[i].Resolution.Y; mn = Math.Min(mn, a); mx = Math.Max(mx, a); }
            return mn > 0 && mx >= 2 * mn;
        }
        catch { return false; }
    }

    private static int DefaultMain(LcdMultiPanelComponent lcd)
    {
        var defs = lcd.Definition.Surfaces;
        int best = -1; long area = -1;
        for (int i = 0; i < lcd.SurfaceCount; i++)
        {
            if (!IsOsContent((byte)lcd.GetSurfaceState(i).Content)) continue;
            long a = i < defs.Length ? (long)defs[i].Resolution.X * defs[i].Resolution.Y : 0;
            if (a > area) { area = a; best = i; }
        }
        return best;
    }

    private static InfoInfo? DashOf(PanelState? st) =>
        st?.Info ?? (st?.Apps != null && st.Apps.TryGetValue("dash", out var a) ? a as InfoInfo : null);

    /// <summary>A cockpit's other screen: its widgets only. While the main display edits screens, each shows its number
    /// and the one being edited is outlined.</summary>
    private static void RenderCockpitScreen(IDrawBatch batch, Font font, float W, float H, PanelState st, AnyScreen.View v, Skin sk,
                                            string key, List<AnyScreen.Btn> btns, string mainKey, int surface)
    {
        ColorSRGB Bg = Hex(sk.Bg), Accent = Hex(sk.Accent), Muted = Hex(sk.Muted);
        float S = Math.Min(W, H);
        var info = DashOf(st);
        _infoTitle = $"SCREEN {surface + 1}";
        try
        {
            if (info == null)
            {
                Fill(batch, 0, 0, W, H, Bg);
                TextFit(batch, font, _infoTitle, W / 2, H * 0.4f, S * 0.12f, Muted, W * 0.9f, 1);
            }
            else RenderInfo(batch, font, W, H, st with { Info = info }, v, sk, key, btns, 0, bare: true);
        }
        finally { _infoTitle = null; }

        if (AnyScreen.ManagedTarget(mainKey) is not int editing) return;
        float e = Math.Max(3, S * 0.02f), bs = S * 0.3f;
        bool me = editing == surface;
        var col = me ? Accent : Muted;
        // number badge, top left
        Fill(batch, 0, 0, bs, bs, col);
        TextFit(batch, font, (surface + 1).ToString(), bs / 2, bs * 0.18f, bs * 0.64f, Bg, bs, 1);
        if (me)
        {
            Fill(batch, 0, 0, W, e, Accent); Fill(batch, 0, H - e, W, e, Accent);
            Fill(batch, 0, 0, e, H, Accent); Fill(batch, W - e, 0, e, H, Accent);
        }
    }

    // ---------------- app: SCREENS (cockpit main display only) ----------------

    private sealed class ScreensApp : OsApp
    {
        public override string Id => "screens";
        public override string Label => "SCREENS";
        public override int Order => 12;
        public override bool CanBeHome => false;
        public override bool AppliesTo(Entity lcd, int surface) => Find<LcdMultiPanelComponent>(lcd) is { } l && CockpitMain(lcd, l) == surface;

        public override bool Handle(Session server, Entity lcd, OsText text, string action)
        {
            // "os:N": screen N shows game content - give it to the OS (an empty dashboard to fill from here)
            var p = action.Split(':');
            // "default": a machine's widget screens + source priority lists become its block type's default
            if (p[0] == "default") { AnyScreen.SetStatus(SaveMachineDefault(lcd)); return false; }
            if (p[0] == "os" && p.Length > 1 && int.TryParse(p[1], out int si) && Find<LcdMultiPanelComponent>(lcd) is { } l && si >= 0 && si < l.SurfaceCount)
            {
                var state = l.GetSurfaceState(si);
                if (IsOsContent((byte)state.Content)) return false;
                var t = OsText.Parse(state.Text);
                string style = GridStyle(lcd, text);
                if (style != "") t.Set("style", style);
                state.Content = (LcdPanelContent)Skins.Info;
                state.Text = t.Serialize();
                l.SetSurfaceState(si, in state);
                AnyScreen.SetStatus($"Screen {si + 1} now shows widgets");
            }
            // "main:N": screen N becomes the cockpit's main display (header + SCREENS); the others show widgets only
            if (p[0] == "main" && p.Length > 1 && int.TryParse(p[1], out int mi) && Find<LcdMultiPanelComponent>(lcd) is { } ml && mi >= 0 && mi < ml.SurfaceCount
                && IsOsContent((byte)ml.GetSurfaceState(mi).Content))
            {
                for (int i = 0; i < ml.SurfaceCount; i++)
                {
                    var st = ml.GetSurfaceState(i);
                    if (!IsOsContent((byte)st.Content)) continue;
                    var t = OsText.Parse(st.Text);
                    string want = i == mi ? "1" : "";
                    if (t.Get("main") == want) continue;
                    t.Set("main", want);
                    SaveOs(ml, i, t);
                }
                MainCache.Remove(lcd);
                AnyScreen.SetStatus($"Screen {mi + 1} is now the main display");
                Log.Write($"Step 3: '{BlockRow(lcd).Name}' main display -> screen {mi + 1}");
            }
            return false;
        }

        public override void Draw(OsDraw d)
        {
            var b = d.Batch; var sk = d.Sk; float W = d.W, H = d.H;
            ColorSRGB Bg = Hex(sk.Bg), Panel = Hex(sk.Panel), Line = Hex(sk.Line), Txt = Hex(sk.Text), Muted = Hex(sk.Muted),
                Accent = Hex(sk.Accent), Hover = Hex(sk.Good);
            float S = Math.Min(W, H), uiK = _uiScale > 0 ? _uiScale : 1;
            float u = Math.Max(11f, S * 0.036f) * uiK, m = S * 0.02f, g = u * 0.35f, rowH = u * 1.9f;
            Fill(b, 0, d.Top, W, H - d.Top, Bg);
            if (_drawOwner is not { } owner || Find<LcdMultiPanelComponent>(owner) is not { } lcd) return;
            var others = new List<int>();
            for (int i = 0; i < lcd.SurfaceCount; i++) if (i != _drawSurface) others.Add(i);
            if (others.Count == 0) { TextFit(b, d.Font, "NO OTHER SCREENS ON THIS BLOCK", W / 2, H * 0.5f, u, Muted, W - 2 * m, 1); return; }
            bool IsOs(int i) => IsOsContent((byte)lcd.GetSurfaceState(i).Content);
            int tgt = AnyScreen.TargetOf(d.Key) is int t0 && others.Contains(t0) ? t0 : others.FirstOrDefault(IsOs, others[0]);
            AnyScreen.SetTarget(d.Key, tgt);

            // the mockup's row: SCREEN, a cut-corner chip per other screen, then + ADD APP and MAKE MAIN on the right
            bool belt = sk.Decor == Decor.Belter;
            float sy = d.Top + m * 0.6f, sh = rowH * 0.8f, px = u * 0.85f;
            void Chip(string id, float cx0, float cw0, string label, bool sel)
            {
                bool hov = d.V.Hover == id;
                float bw = Math.Max(1.5f, sh * (hov ? 0.08f : 0.045f)), n = belt ? u * 0.35f : 0;
                var edge = hov ? Hover : sel ? Accent : Line;
                Poly(b, edge, new Vector2(cx0, sy), new Vector2(cx0 + cw0 - n, sy), new Vector2(cx0 + cw0, sy + n), new Vector2(cx0 + cw0, sy + sh), new Vector2(cx0 + n, sy + sh), new Vector2(cx0, sy + sh - n));
                float ix0 = cx0 + bw, iy0 = sy + bw, iw0 = cw0 - 2 * bw, ih0 = sh - 2 * bw, n2 = Math.Max(0, n - bw * 0.6f);
                Poly(b, sel ? Accent : Bg, new Vector2(ix0, iy0), new Vector2(ix0 + iw0 - n2, iy0), new Vector2(ix0 + iw0, iy0 + n2), new Vector2(ix0 + iw0, iy0 + ih0), new Vector2(ix0 + n2, iy0 + ih0), new Vector2(ix0, iy0 + ih0 - n2));
                var tc = sel ? Bg : hov ? Hover : Txt;
                TextFit(b, d.Font, label, cx0 + cw0 / 2, sy + (sh - px) / 2, px, tc, cw0 * 0.9f, 1);
                if (sel) TextFit(b, d.Font, label, cx0 + cw0 / 2 + Math.Max(1, px * 0.05f), sy + (sh - px) / 2, px, tc, cw0 * 0.9f, 1);   // bold
                d.Btns.Add(new AnyScreen.Btn(id, cx0 / W, sy / H, cw0 / W, sh / H));
            }
            float rx = W - m;
            if (IsOs(tgt))
            {
                float mw = TextW(d.Font, "MAKE MAIN", px) + u * 1.4f; rx -= mw;
                Chip("term:app:screens:main:" + tgt, rx, mw, "MAKE MAIN", false);
                if (!IsCockpit(owner))
                {
                    float dw = TextW(d.Font, "SAVE AS DEFAULT", px) + u * 1.4f; rx -= dw + g;
                    Chip("term:app:screens:default", rx, dw, "SAVE AS DEFAULT", false);
                }
                float aw2 = TextW(d.Font, "+ ADD APP", px) + u * 1.4f; rx -= aw2 + g;
                Chip("info:page:add", rx, aw2, "+ ADD APP", false);
                rx -= g;
            }
            float lw0 = TextW(d.Font, "SCREEN", u * 0.75f) + g * 1.5f;
            bool lab = m + lw0 + others.Count * (rowH * 0.95f + g) < rx;
            float x = m;
            if (lab) { TextFit(b, d.Font, "SCREEN", x, sy + (sh - u * 0.75f) / 2, u * 0.75f, Muted, lw0); TextFit(b, d.Font, "SCREEN", x + Math.Max(1, u * 0.04f), sy + (sh - u * 0.75f) / 2, u * 0.75f, Muted, lw0); x += lw0; }
            float cw = Math.Min(rowH * 0.95f, (rx - x - g * (others.Count - 1)) / others.Count);
            foreach (int i in others)
            {
                Chip("scr:" + i, x, cw, (i + 1).ToString(), i == tgt);
                x += cw + g;
            }
            float y1 = sy + sh + m * 0.3f;   // the widgets start right under the chips

            if (!IsOs(tgt))
            {
                TextFit(b, d.Font, $"SCREEN {tgt + 1} SHOWS GAME CONTENT", W / 2, y1 + (H - y1) * 0.22f, u * 1.2f, Muted, W - 2 * m, 1);
                string label = "SHOW WIDGETS ON IT", bid = "term:app:screens:os:" + tgt;
                float bw = TextW(d.Font, label, u) + u * 2, bh = rowH * 1.2f, bx = (W - bw) / 2, by = y1 + (H - y1) * 0.45f;
                bool hov = d.V.Hover == bid;
                Fill(b, bx, by, bw, bh, hov ? Hover : Accent);
                float e = Math.Max(2, bh * 0.05f);
                Fill(b, bx + e, by + e, bw - 2 * e, bh - 2 * e, Panel);
                TextFit(b, d.Font, label, W / 2, by + (bh - u) / 2, u, hov ? Hover : Accent, bw * 0.9f, 1);
                d.Btns.Add(new AnyScreen.Btn(bid, bx / W, by / H, bw / W, bh / H));
                return;
            }
            var tst = BlockPanel.StateNear(WorldPos(owner), tgt, BlockKey(owner));
            if (DashOf(tst) is not { } info) { TextFit(b, d.Font, "LOADING...", W / 2, H * 0.55f, u, Muted, W - 2 * m, 1); return; }
            _infoTitle = $"SCREEN {tgt + 1}";
            try { RenderInfo(b, d.Font, W, H, d.St with { Info = info }, d.V, sk, d.Key, d.Btns, y1); }
            finally { _infoTitle = null; }
        }

        public override void Icon(IDrawBatch b, float x, float y, float s, ColorSRGB c, ColorSRGB hole)
        {
            // a console: a big screen between two small ones, on a stand
            Fill(b, x, y + s * 0.28f, s * 0.24f, s * 0.36f, c);
            Fill(b, x + s * 0.3f, y + s * 0.1f, s * 0.4f, s * 0.56f, c);
            Fill(b, x + s * 0.76f, y + s * 0.28f, s * 0.24f, s * 0.36f, c);
            Fill(b, x + s * 0.18f, y + s * 0.8f, s * 0.64f, s * 0.12f, c);
        }
    }
}
