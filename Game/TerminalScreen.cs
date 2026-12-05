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
        var tabs = new List<(string, string)> { ("home", "HOME"), ("details", "DETAILS") };
        if (st.Prod != null || t.Machines is { Count: > 0 }) tabs.Add(("prod", "PRODUCTION"));
        if (st.Inventories.Count > 0) tabs.Add(("inv", "INVENTORY"));
        tabs.Add(("cp", "CONTROL PANEL"));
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
        var (word, level) = BlockPanel.StatusWord(st);
        Text(batch, font, st.Name.ToUpperInvariant(), m, hh * 0.12f, hh * 0.42f, Accent, false, W * 0.68f);
        Text(batch, font, $"{t.HostType}  //  {t.Grid}".ToUpperInvariant(), m, hh * 0.6f, hh * 0.24f, Muted, false, W * 0.68f);
        Text(batch, font, word, W - m - W * 0.12f, hh * 0.3f, hh * 0.36f, level == 0 ? Good : level == 1 ? Warn : Bad, true, W * 0.24f);

        // tab bar
        var tabs = TermTabs(st);
        string tab = v.Tab == BlockPanel.TabStatus ? "home" : v.Tab;
        if (!tabs.Any(x => x.Id == tab)) tab = "home";
        float tH = rowH * 0.9f, ty = hh + m * 0.4f, tgap = m * 0.25f;
        float tw = (W - 2 * m - tgap * (tabs.Count - 1)) / tabs.Count;
        for (int i = 0; i < tabs.Count; i++)
        {
            var (id, label) = tabs[i];
            float x = m + i * (tw + tgap);
            bool on = id == tab, hov = v.Hover == "tab:" + id;
            Fill(batch, x, ty, tw, tH, on ? Line : Panel);
            if (on) Fill(batch, x, ty + tH - rule, tw, rule, Accent);
            Text(batch, font, label, x + tw / 2, ty + (tH - px * 0.85f) / 2, px * 0.85f, hov ? Hover : on ? Txt : Muted, true, tw * 0.92f);
            btns.Add(new AnyScreen.Btn("tab:" + id, x / W, ty / H, tw / W, tH / H));
        }

        float top = ty + tH + m * 0.6f, bottom = H - m * 0.6f - (v.Status != "" ? rowH : 0);
        int fit = Math.Max(1, (int)((bottom - top) / (rowH + gap)));

        // a scrolling list of rows (mouse wheel); draw(i, y) draws row i at y
        void List(int count, Action<int, float> draw, float from = -1)
        {
            float t0 = from < 0 ? top : from;
            int f = Math.Max(1, (int)((bottom - t0) / (rowH + gap)));
            int scroll = Math.Clamp(AnyScreen.ScrollOf(key), 0, Math.Max(0, count - f));
            AnyScreen.SetScroll(key, scroll);
            for (int i = 0; i < f && scroll + i < count; i++) draw(scroll + i, t0 + i * (rowH + gap));
            if (count > f)
            {
                float x = W - m * 0.6f, h = bottom - t0, th = Math.Max(h * f / count, rowH);
                Fill(batch, x, t0, m * 0.3f, h, Panel);
                Fill(batch, x, t0 + (h - th) * scroll / Math.Max(1, count - f), m * 0.3f, th, Line);
            }
        }

        // option pages (DETAILS, and a block opened in CONTROL PANEL): a title row per section, a row per option
        void Options(List<TermSection> secs, float from = -1)
        {
            var rows = new List<(TermSection? Sec, TermOpt? Opt)>();
            foreach (var s in secs) { rows.Add((s, null)); foreach (var o in s.Opts) rows.Add((null, o)); }
            if (rows.Count == 0) { Text(batch, font, "NO SETTINGS ON THIS BLOCK", W / 2, (from < 0 ? top : from) + rowH, px, Muted, true, W - 2 * m); return; }
            float lx = m, lw = (W - 2 * m) * 0.48f, cx = m + (W - 2 * m) * 0.5f, cw = (W - 2 * m) * 0.5f - m * 0.6f;
            List(rows.Count, (r, y) =>
            {
                var (sec, o) = rows[r];
                if (sec != null)
                {
                    Text(batch, font, sec.Title, lx, y + rowH * 0.35f, px * 0.85f, Accent, false, W - 2 * m);
                    Fill(batch, lx, y + rowH - 2, W - 2 * m, Math.Max(1, H * 0.002f), Line);
                    return;
                }
                Fill(batch, m, y, W - 2 * m - m * 0.6f, rowH, Panel);
                Text(batch, font, o!.Label, lx + rowH * 0.25f, y + (rowH - px) / 2, px, Txt, false, lw);
                string id = "term:opt:" + o.Id;
                switch (o.Kind)
                {
                    case "toggle":
                        Btn(id + ":toggle", cx, y + rowH * 0.1f, cw * 0.35f, rowH * 0.8f, o.Value, o.Value == "ON" ? Good : Line, Panel, o.Value == "ON" ? Good : Muted);
                        break;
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
            }, from);
        }

        string Time(double s) => s >= 60 ? $"{(int)s / 60}:{(int)s % 60:00}" : $"{s:0}S";

        switch (tab)
        {
            case "home":
            {
                // left: power + state; right: what the block is doing, at a glance
                float lx = m, lw = (W - 2 * m) * 0.34f, rx = m + (W - 2 * m) * 0.38f, rw = W - m - rx;
                float y = top;
                if (st.HasPowerSwitch)
                {
                    float bh = rowH * 2.2f;
                    Btn("power", lx, y, lw, bh, st.Enabled ? "POWER ON" : "POWER OFF", st.Enabled ? Good : Bad, Panel, st.Enabled ? Good : Bad);
                    y += bh + gap * 3;
                }
                void L(string s, ColorSRGB c) { Text(batch, font, s.ToUpperInvariant(), lx, y, px * 0.9f, c, false, lw); y += px * 1.5f; }
                L(!st.Functional ? "STRUCTURAL DAMAGE" : st.Working ? "SYSTEMS NOMINAL" : "STANDBY", st.Working ? Good : Warn);
                if (st.Activity != null) L(st.Activity, Accent);
                if (st.Problem != null) L("BLOCKED: " + st.Problem, Warn);

                float ry = top;
                void Card(string title, string value, double fill, ColorSRGB col, string? tabId)
                {
                    string id = tabId == null ? "" : "tab:" + tabId;
                    bool hov = id != "" && v.Hover == id;
                    float ch = rowH * 1.5f;
                    Fill(batch, rx, ry, rw, ch, hov ? Line : Panel);
                    Fill(batch, rx, ry, Math.Max(3, rowH * 0.08f), ch, col);
                    Text(batch, font, title, rx + rowH * 0.3f, ry + ch * 0.12f, px * 0.75f, Muted, false, rw * 0.5f);
                    Text(batch, font, value.ToUpperInvariant(), rx + rowH * 0.3f, ry + ch * 0.45f, px, hov ? Hover : Txt, false, rw * 0.62f);
                    if (fill >= 0) Bar(rx + rw * 0.66f, ry + ch * 0.55f, rw * 0.3f, ch * 0.18f, fill, col);
                    if (id != "") btns.Add(new AnyScreen.Btn(id, rx / W, ry / H, rw / W, ch / H));
                    ry += ch + gap * 2;
                }
                if (st.Prod is { } job)
                    Card("CURRENT JOB", job.Recipe == null ? "IDLE" : $"{job.Recipe}  {job.Progress * 100:0}%  ({Time(job.SecondsLeft)})",
                         job.Recipe == null ? -1 : job.Progress, job.Recipe == null ? Muted : Good, "prod");
                if (st.Queue != null) Card("QUEUE", $"{st.Queue.Count} JOB(S)", -1, Accent, "prod");
                foreach (var inv in st.Inventories.Take(3))
                    Card(inv.Label.ToUpperInvariant(), $"{inv.Fill * 100:0}% FULL  //  {inv.Items.Count} TYPES", inv.Fill, inv.Fill > 0.9 ? Warn : Accent, "inv");
                if (t.Machines is { Count: > 0 } ms)
                    Card("PRODUCTION ON GRID", $"{ms.Count(x => x.Recipe != null)} OF {ms.Count} MACHINES BUSY", (double)ms.Count(x => x.Recipe != null) / ms.Count, Good, "prod");
                Card("GRID", $"{t.Grid}  //  {t.Blocks.Count} BLOCKS", -1, Line, "cp");
                break;
            }
            case "details":
                Options(t.Host ?? new());
                break;
            case "prod":
            {
                if (st.Prod is { } job)
                {
                    // this block is a machine: its job and queue
                    float y = top;
                    Text(batch, font, job.Recipe == null ? "IDLE" : job.Recipe.ToUpperInvariant(), m, y, px * 1.2f, job.Recipe == null ? Muted : Txt, false, W * 0.6f);
                    if (job.Recipe != null) Text(batch, font, $"{job.Progress * 100:0}%  //  {Time(job.SecondsLeft)} LEFT", W - m - W * 0.16f, y + px * 0.2f, px, Good, true, W * 0.3f);
                    y += px * 1.8f;
                    Bar(m, y, W - 2 * m, rowH * 0.25f, job.Recipe == null ? 0 : job.Progress, Good);
                    y += rowH * 0.25f + gap * 3;
                    var q = st.Queue ?? new();
                    if (q.Count > 0) Btn("clear", W - m - W * 0.2f, y, W * 0.2f, rowH * 0.8f, "CLEAR QUEUE", Bad, Panel, Bad);
                    Text(batch, font, $"QUEUE  //  {q.Count}", m, y + rowH * 0.2f, px * 0.85f, Accent, false, W * 0.5f);
                    y += rowH + gap;
                    if (q.Count == 0) { Text(batch, font, "QUEUE EMPTY", W / 2, y + rowH, px, Muted, true, W - 2 * m); break; }
                    List(q.Count, (i, ry) =>
                    {
                        var e = q[i];
                        string id = e.Running ? "dq:run" : "dq:" + i;
                        bool hov = v.Hover == id;
                        Fill(batch, m, ry, W - 2 * m - m * 0.6f, rowH, hov ? Line : Panel);
                        if (e.Running) Fill(batch, m, ry, Math.Max(3, rowH * 0.12f), rowH, Good);
                        if (Tuning.Current.ShowIcons && e.ItemId != "" && IconOf(e.ItemId) is { } icon) Image(batch, icon, m + rowH * 0.3f, ry + rowH * 0.08f, rowH * 0.84f, rowH * 0.84f, e.Name);
                        Text(batch, font, e.Name.ToUpperInvariant(), m + rowH * 1.3f, ry + (rowH - px) / 2, px, hov ? Hover : Txt, false, W * 0.5f);
                        Text(batch, font, $"x{e.Times}", W * 0.7f, ry + (rowH - px) / 2, px, Warn, true, W * 0.1f);
                        Text(batch, font, hov ? "REMOVE" : e.Running ? "RUNNING" : "QUEUED", W - m - W * 0.1f, ry + (rowH - px * 0.85f) / 2, px * 0.85f, hov ? Bad : e.Running ? Good : Muted, true, W * 0.18f);
                        btns.Add(new AnyScreen.Btn(id, m / W, ry / H, (W - 2 * m) / W, rowH / H));
                    }, y);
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
                if (t.Selected == null)
                {
                    Text(batch, font, $"{t.Grid}  //  {t.Blocks.Count} BLOCKS".ToUpperInvariant(), m, top, px * 0.85f, Muted, false, W - 2 * m);
                    float from = top + px * 1.6f;
                    List(t.Blocks.Count, (i, y) =>
                    {
                        var b = t.Blocks[i];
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
                else
                {
                    float bw = W * 0.16f;
                    Btn("term:back", m, top, bw, rowH * 0.85f, "< GRID", Line, Panel, Txt);
                    Text(batch, font, (t.BlockName ?? "").ToUpperInvariant(), m * 2 + bw, top + rowH * 0.15f, px * 1.1f, Accent, false, W - bw - m * 3);
                    Options(t.Sections, top + rowH + gap * 2);
                }
                break;
        }

        if (v.Status != "")
        {
            Fill(batch, 0, H - rowH, W, rowH, Panel);
            Text(batch, font, v.Status.ToUpperInvariant(), W / 2, H - rowH + (rowH - px) / 2, px, Warn, true, W * 0.9f);
        }
    }

    // ---------------- mouse wheel + toolbar blocker ----------------

    private static readonly object ToolbarBlocker = new();
    private static ToolbarInputHandlerComponent? _blockedToolbar;
    private static float _wheelAcc;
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
        if (rows != 0) { _wheelAcc -= rows; AnyScreen.Scroll(-rows); }
    }
}
