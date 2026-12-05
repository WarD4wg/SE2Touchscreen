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
/// Proof 10, client side: the terminal screen (block list -> block page) in a plain style using the skin palette.
/// Laid out relative to the surface, so it works on any LCD shape. Mouse wheel scrolls; the toolbar is blocked
/// while aiming at a themed screen so the wheel does not also change the selected slot.
/// </summary>
internal static partial class Hooks
{
    private static void RenderTerminal(IDrawBatch batch, Font font, float W, float H, PanelState st, AnyScreen.View v, Skin sk, string key, List<AnyScreen.Btn> btns)
    {
        var t = st.Term!;
        ColorSRGB Bg = Hex(sk.Bg), Panel = Hex(sk.Panel), Line = Hex(sk.Line), Txt = Hex(sk.Text), Muted = Hex(sk.Muted),
            Accent = Hex(sk.Accent), Good = Hex(sk.Good), Warn = Hex(sk.Warn), Bad = Hex(sk.Bad), Hover = Hex(sk.Good);
        float m = Math.Min(W, H) * 0.035f;           // margin
        float hh = H * 0.11f;                         // header height
        float rowH = Math.Max(H * 0.075f, 18f), gap = rowH * 0.12f;
        float px = rowH * 0.46f;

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

        // header strip: grid (list) or block (page) name, thin accent rule under it
        Fill(batch, 0, 0, W, hh, Panel);
        Fill(batch, 0, hh - Math.Max(2, H * 0.004f), W, Math.Max(2, H * 0.004f), Accent);

        if (t.Locked)
        {
            Text(batch, font, t.Grid.ToUpperInvariant(), m, hh * 0.25f, hh * 0.45f, Muted, false, W - 2 * m);
            Text(batch, font, "ACCESS DENIED", W / 2, H * 0.36f, H * 0.09f, Bad, true, W - 2 * m);
            Text(batch, font, "SORRY, YOUR BIOMETRICS ARE NOT RECOGNISED", W / 2, H * 0.5f, H * 0.045f, Txt, true, W - 2 * m);
            Text(batch, font, "CONTACT THE OWNER OF THIS GRID", W / 2, H * 0.58f, H * 0.035f, Muted, true, W - 2 * m);
            return;
        }

        float top = hh + m * 0.6f, bottom = H - m * 0.6f - (v.Status != "" ? rowH : 0);
        int fit = Math.Max(1, (int)((bottom - top) / (rowH + gap)));

        if (t.Selected == null)
        {
            // ---- block list ----
            Text(batch, font, t.Grid.ToUpperInvariant(), m, hh * 0.22f, hh * 0.5f, Accent, false, W * 0.6f);
            Text(batch, font, $"{t.Blocks.Count} BLOCKS", W - m - W * 0.15f, hh * 0.3f, hh * 0.35f, Muted, true, W * 0.3f);
            int scroll = Math.Clamp(AnyScreen.ScrollOf(key), 0, Math.Max(0, t.Blocks.Count - fit));
            AnyScreen.SetScroll(key, scroll);
            for (int i = 0; i < fit && scroll + i < t.Blocks.Count; i++)
            {
                var b = t.Blocks[scroll + i];
                float y = top + i * (rowH + gap);
                string id = "term:sel:" + b.Key;
                bool hov = v.Hover == id;
                Fill(batch, m, y, W - 2 * m, rowH, hov ? Line : Panel);
                var dot = !b.Functional ? Bad : b.Enabled == false ? Muted : b.Working ? Good : Warn;
                Fill(batch, m, y, Math.Max(3, rowH * 0.12f), rowH, dot);
                Text(batch, font, b.Name.ToUpperInvariant(), m + rowH * 0.4f, y + (rowH - px) / 2, px, hov ? Hover : Txt, false, W * 0.55f);
                if (b.Type != b.Name) Text(batch, font, b.Type.ToUpperInvariant(), W - m - W * 0.17f, y + (rowH - px * 0.8f) / 2, px * 0.8f, Muted, true, W * 0.32f);
                btns.Add(new AnyScreen.Btn(id, m / W, y / H, (W - 2 * m) / W, rowH / H));
            }
            if (t.Blocks.Count > fit) ScrollBar(scroll, t.Blocks.Count);
        }
        else
        {
            // ---- block page ----
            float bw = W * 0.16f;
            Btn("term:back", m, hh * 0.15f, bw, hh * 0.7f, "< BACK", Line, Panel, Txt);
            Text(batch, font, (t.BlockName ?? "").ToUpperInvariant(), m * 2 + bw, hh * 0.22f, hh * 0.5f, Accent, false, W - bw - m * 3);

            // flatten sections into rows: a title row, then one row per option
            var rows = new List<(TermSection? Sec, TermOpt? Opt)>();
            foreach (var s in t.Sections) { rows.Add((s, null)); foreach (var o in s.Opts) rows.Add((null, o)); }
            if (rows.Count == 0) Text(batch, font, "NO SETTINGS ON THIS BLOCK", W / 2, top + rowH, px, Muted, true, W - 2 * m);
            int scroll = Math.Clamp(AnyScreen.ScrollOf(key), 0, Math.Max(0, rows.Count - fit));
            AnyScreen.SetScroll(key, scroll);
            float lx = m, lw = (W - 2 * m) * 0.48f, cx = m + (W - 2 * m) * 0.5f, cw = (W - 2 * m) * 0.5f;
            for (int i = 0; i < fit && scroll + i < rows.Count; i++)
            {
                var (sec, o) = rows[scroll + i];
                float y = top + i * (rowH + gap);
                if (sec != null)
                {
                    Text(batch, font, sec.Title, lx, y + rowH * 0.35f, px * 0.85f, Accent, false, W - 2 * m);
                    Fill(batch, lx, y + rowH - 2, W - 2 * m, Math.Max(1, H * 0.002f), Line);
                    continue;
                }
                Fill(batch, m, y, W - 2 * m, rowH, Panel);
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
                        Text(batch, font, o.Value, cx + cw * 0.45f, y + (rowH - px) / 2, px, Txt, true, cw * 0.6f);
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
            }
            if (rows.Count > fit) ScrollBar(scroll, rows.Count);
        }

        if (v.Status != "")
        {
            Fill(batch, 0, H - rowH, W, rowH, Panel);
            Text(batch, font, v.Status.ToUpperInvariant(), W / 2, H - rowH + (rowH - px) / 2, px, Warn, true, W * 0.9f);
        }

        void ScrollBar(int scroll, int total)
        {
            float x = W - m * 0.6f, h = bottom - top, th = Math.Max(h * fit / total, rowH);
            Fill(batch, x, top, m * 0.3f, h, Panel);
            Fill(batch, x, top + (h - th) * scroll / Math.Max(1, total - fit), m * 0.3f, th, Line);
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
