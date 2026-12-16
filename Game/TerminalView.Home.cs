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
    // TerminalView, part: the HOME pages
    private sealed partial class TerminalView
    {
        /// <summary>HOME with the product picker open (proof 22).</summary>
        private void ProductPicker(ProdInfo pj)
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
                string label = sq == "" && !typing ? "SEARCH..." : typing ? AnyScreen.WithCaret(sq.ToUpperInvariant()) : sq.ToUpperInvariant();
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

            // grid (left) scrolls by rows with the wheel (ProductGrid.cs, shared with the widget pop-up); details panel (right)
            float gw = (W - 2 * m) * 0.68f, dx = m + gw + m * 0.6f, dw = W - m - dx;
            var queued = new Dictionary<string, int>();
            foreach (var e in st.Queue ?? new()) if (!e.Assigned && e.ItemId != "") queued[e.ItemId] = (queued.TryGetValue(e.ItemId, out var qn) ? qn : 0) + e.Times;
            var tiles = recs.Select(r => new ProductTile(am ? $"pick:as:{r.Index}" + (r.Index == pj.AssignedIndex ? ":on" : "") : $"pick:tile:{r.Index}",
                r.Name, r.ItemId, !am && r.ItemId != null && queued.TryGetValue(r.ItemId, out var qc) ? "x" + qc : "", r.Index == pj.AssignedIndex,
                r.Sources > 1 ? "pick:src:" + r.Index : null, r.Source.ToUpperInvariant(), r.Locked)).ToList();
            int hi = DrawProductGrid(batch, font, sk, v.Hover, btns, W, H, tiles, m, y, gw, bottom - y, 6, key, px, m);
            ProdRecipe? hovered = hi >= 0 ? recs[hi] : null;
            if (recs.Count == 0) Text(batch, font, recsAll.Count == 0 ? "NO RECIPES" : "NOTHING MATCHES", m + gw / 2, y + rowH, px, Muted, true, gw);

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
        }

        /// <summary>HOME on a machine with a job (proof 21).</summary>
        private void MachineHome(ProdInfo job)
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
        }

        /// <summary>HOME: power switch, state, the current job, the queue.</summary>
        private void Home()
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
        }
    }
}
