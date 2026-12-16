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

internal static partial class Hooks
{
    // TerminalView, part: PRODUCTION, INVENTORY and the grid's block list
    private sealed partial class TerminalView
    {
        /// <summary>The PRODUCTION page.</summary>
        private void Production()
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
                    Text(batch, font, (e.Assigned ? $"{e.Name}  (ASSIGNED)" : $"{e.Name}  x{e.Times}").ToUpperInvariant(), rx + sh * 0.3f, qy + (sh - pp * 0.8f) / 2, pp * 0.8f, hov ? Hover : Txt, false, rw * 0.7f);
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
        }

        /// <summary>The INVENTORY page.</summary>
        private void Inventory()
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
        }

        /// <summary>"cp": the grid's blocks, then a block's page.</summary>
        private void Blocks()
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
                string label = q == "" && !typing ? "SEARCH..." : caret ? AnyScreen.WithCaret(q.ToUpperInvariant()) : q.ToUpperInvariant();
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
    }
}
