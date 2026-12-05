using Keen.VRage.Library.Mathematics;
using Keen.VRage.Render.Contracts;
using Keen.VRage.UI.Shared;

namespace SE2Touchscreen.Game;

/// <summary>
/// Proof 8, client side: the production machine screen. Laid out in 1024x512 units (scaled to the surface) on the
/// boxes measured from the skin's background art (ExpandedOverhaul_tools/art/production/TS_Belter_Production_measured.md).
/// Art = panels, wells, bar frames, button frames; code = everything live (icons, counts, bars, text, hover).
/// No art loaded -> the same boxes are drawn plainly.
/// </summary>
internal static partial class Hooks
{
    private const string ProductionArt = "TS_Belter_Production";

    // measured boxes (x, y, w, h) in 1024x512 units
    private static readonly (float X, float Y, float W, float H)[] PInWells = { (38, 113, 94, 94), (141, 113, 94, 94), (38, 217, 94, 94), (141, 217, 94, 94) };
    private static readonly (float X, float Y, float W, float H)[] POutWells = { (790, 113, 94, 94), (892, 113, 94, 94), (790, 217, 94, 94), (892, 217, 94, 94) };
    private static readonly (float X, float Y, float W, float H)[] PStages = { (297, 126, 113, 113), (456, 126, 113, 113), (615, 126, 113, 113) };
    private static readonly (float X, float Y, float W, float H) PInFill = (38, 327, 196, 16), POutFill = (790, 327, 196, 16),
        PRecipe = (284, 79, 457, 27), PBar1 = (297, 267, 430, 25), PBar2 = (297, 302, 430, 25), PBar3 = (297, 337, 430, 25),
        PBtn1 = (790, 405, 196, 34), PBtn2 = (790, 449, 196, 34), PStatus = (759, 9, 118, 32), PPower = (890, 9, 107, 32);
    private const float PQueueX = 39, PQueueY = 405, PQueuePitch = 119.5f, PQueueW = 109, PQueueH = 79;

    private static void RenderProduction(IDrawBatch batch, Font font, float W, float H, PanelState st, AnyScreen.View v, Skin sk, List<AnyScreen.Btn> btns)
    {
        float sx = W / 1024f, sy = H / 512f;
        ColorSRGB Txt = Hex(sk.Text), Muted = Hex(sk.Muted), Line = Hex(sk.Line), Teal = Hex(sk.Good), Orange = Hex(sk.Accent),
            Gold = Hex(sk.Warn), Red = Hex(sk.Bad), Well = C(0x05, 0x08, 0x0a), Hover = C(0x7f, 0xf0, 0xff);
        var pr = st.Prod!;

        void F(float x, float y, float w, float h, ColorSRGB c) => Fill(batch, x * sx, y * sy, w * sx, h * sy, c);
        void T(string s, float x, float y, float px, ColorSRGB c, bool center = false, float maxW = 0) =>
            Text(batch, font, s, x * sx, y * sy, px * sy, c, center, maxW * sx);
        void Rim((float X, float Y, float W, float H) r, ColorSRGB c, float t = 2)
        {
            F(r.X, r.Y, r.W, t, c); F(r.X, r.Y + r.H - t, r.W, t, c); F(r.X, r.Y, t, r.H, c); F(r.X + r.W - t, r.Y, t, r.H, c);
        }
        void Icon(string id, (float X, float Y, float W, float H) r, float inset, string what)
        {
            if (id != "" && Tuning.Current.ShowIcons && IconOf(id) is { } ic)
                Image(batch, ic, (r.X + inset) * sx, (r.Y + inset) * sy, (r.W - 2 * inset) * sx, (r.H - 2 * inset) * sy, what);
        }
        void Btn(string id, (float X, float Y, float W, float H) r, string label, bool art)
        {
            bool hov = v.Hover == id;
            if (!art) { F(r.X, r.Y, r.W, r.H, Well); Rim(r, Line); }
            if (hov) { F(r.X + 3, r.Y + 3, r.W - 6, r.H - 6, C(0x7f, 0xf0, 0xff, 0.18f)); Rim(r, Hover, 2); }
            T(label, r.X + r.W / 2, r.Y + (r.H - 16) / 2, 16, hov ? Hover : Txt, true, r.W - 16);
            btns.Add(new AnyScreen.Btn(id, r.X * sx / W, r.Y * sy / H, r.W * sx / W, r.H * sy / H));
        }

        // background: the skin's picture, or plain boxes
        var art = SkinArt(ProductionArt);
        if (art is { } bg) Image(batch, bg, 0, 0, W, H, ProductionArt);
        else
        {
            F(0, 0, 1024, 512, Hex(sk.Bg));
            F(0, 0, 1024, 53, Hex(sk.Panel));
            foreach (var p in new[] { (27f, 70f, 219f, 308f), (266f, 70f, 493f, 308f), (778f, 70f, 219f, 308f), (26f, 395f, 733f, 98f), (777f, 395f, 221f, 98f) })
            { F(p.Item1, p.Item2, p.Item3, p.Item4, Hex(sk.Panel)); Rim(p, Line); }
            foreach (var w in PInWells.Concat(POutWells).Concat(PStages)) { F(w.X, w.Y, w.W, w.H, Well); Rim(w, Line); }
            for (int i = 0; i < 6; i++) { var qq = (PQueueX + i * PQueuePitch, PQueueY, PQueueW, PQueueH); F(qq.Item1, qq.Item2, qq.Item3, qq.Item4, Well); Rim(qq, Line); }
            foreach (var b in new[] { PRecipe, PBar1, PBar2, PBar3, PInFill, POutFill }) Rim(b, Line, 1);
        }

        // header: machine name, state, power
        T(pr.NoMachine ? "NO PRODUCTION MACHINE" : st.Name.ToUpperInvariant(), 30, 14, 24, Orange, false, 470);
        var (word, wordCol) = pr.NoMachine ? ("--", Muted)
            : !st.Functional ? ("DAMAGED", Red)
            : st.HasPowerSwitch && !st.Enabled ? ("OFF", Gold)
            : !st.Working ? ("NO POWER", Red)
            : st.Problem != null ? ("BLOCKED", Gold)
            : pr.Crafting ? ("RUNNING", Teal) : ("IDLE", Muted);
        T(word, PStatus.X + PStatus.W / 2, PStatus.Y + 8, 16, wordCol, true, PStatus.W - 10);
        T(pr.NoMachine ? "" : st.Working ? "POWER OK" : "NO POWER", PPower.X + PPower.W / 2, PPower.Y + 9, 14, st.Working ? Txt : Red, true, PPower.W - 10);
        if (v.Status != "") T(v.Status.ToUpperInvariant(), 620, 17, 16, Gold, true, 240);

        if (pr.NoMachine)
        {
            T("PLACE THIS SCREEN ON THE SAME GRID AS A REFINERY, SMELTER OR FABRICATOR", 512, 190, 16, Muted, true, 450);
            return;
        }

        // inventories: first four stacks in the wells, count bottom-right; fill bars under them
        void Inv(PanelInventory? inv, (float X, float Y, float W, float H)[] wells, (float X, float Y, float W, float H) bar)
        {
            if (inv == null) return;
            for (int i = 0; i < wells.Length && i < inv.Items.Count; i++)
            {
                var w = wells[i]; var it = inv.Items[i];
                bool more = i == wells.Length - 1 && inv.Items.Count > wells.Length;
                if (more) { T($"+{inv.Items.Count - i}", w.X + w.W / 2, w.Y + w.H / 2 - 12, 24, Muted, true); continue; }
                Icon(it.Id, w, 14, it.Name);
                T(Amount(it.Amount), w.X + w.W - 22, w.Y + w.H - 20, 15, Txt, true, 40);
            }
            float f = (float)Math.Clamp(inv.Fill, 0, 1);
            F(bar.X + 3, bar.Y + 3, (bar.W - 6) * f, bar.H - 6, f > 0.9f ? Gold : Teal);
        }
        Inv(st.Inventories.FirstOrDefault(i => i.Label == "INPUT"), PInWells, PInFill);
        Inv(st.Inventories.FirstOrDefault(i => i.Label == "OUTPUT"), POutWells, POutFill);

        // current job: recipe name, input -> machine -> output
        T(pr.Recipe != null ? pr.Recipe.ToUpperInvariant() : "NO ACTIVE JOB", PRecipe.X + PRecipe.W / 2, PRecipe.Y + 5, 17, pr.Recipe != null ? Txt : Muted, true, PRecipe.W - 20);
        if (pr.RecipeIn.Count > 0) Icon(pr.RecipeIn[0], PStages[0], 16, "recipe in");
        if (pr.RecipeIn.Count > 1) T($"+{pr.RecipeIn.Count - 1}", PStages[0].X + PStages[0].W - 16, PStages[0].Y + 6, 15, Muted, true);
        if (pr.RecipeOut != null) Icon(pr.RecipeOut, PStages[2], 16, "recipe out");
        var mid = PStages[1];
        if (pr.Recipe != null)
        {
            // machine well: the progress as a rising fill and a big percentage
            float ph = (mid.H - 12) * (float)pr.Progress;
            F(mid.X + 6, mid.Y + mid.H - 6 - ph, mid.W - 12, ph, C(0xff, 0x8a, 0x1e, 0.22f));
            T($"{pr.Progress * 100:F0}%", mid.X + mid.W / 2, mid.Y + mid.H / 2 - 16, 30, pr.Crafting ? Orange : Muted, true, mid.W - 8);
        }

        // bars: progress, time / rate, queue + problem
        F(PBar1.X + 4, PBar1.Y + 5, (PBar1.W - 8) * (float)pr.Progress, PBar1.H - 10, pr.Crafting ? Orange : Line);
        string Clock(double s) => s >= 3600 ? $"{(int)s / 3600}:{(int)s / 60 % 60:00}:{(int)s % 60:00}" : $"{(int)s / 60}:{(int)s % 60:00}";
        if (pr.Recipe != null)
        {
            string rate = pr.RecipeSeconds > 0 ? $"{60 / pr.RecipeSeconds:0.#} / MIN" : "";
            T($"{Clock(pr.SecondsLeft)} LEFT   //   {Clock(pr.RecipeSeconds)} PER BATCH   //   {rate}", PBar2.X + 10, PBar2.Y + 5, 14, Txt, false, PBar2.W - 20);
        }
        else T("WAITING FOR A JOB", PBar2.X + 10, PBar2.Y + 5, 14, Muted, false, PBar2.W - 20);
        var q = st.Queue ?? new();
        int run = q.FirstOrDefault(x => x.Running)?.Times ?? 0;
        string line3 = st.Problem != null ? "BLOCKED: " + st.Problem : q.Count == 0 ? "QUEUE EMPTY - ADD JOBS IN THE TERMINAL" : $"BATCHES LEFT {run}   //   {q.Count} JOB(S) QUEUED";
        T(line3, PBar3.X + 10, PBar3.Y + 5, 14, st.Problem != null ? Gold : Muted, false, PBar3.W - 20);

        // queue: one card per job (running first); tap removes it
        for (int i = 0; i < 6 && i < q.Count; i++)
        {
            var e = q[i];
            var c = (PQueueX + i * PQueuePitch, PQueueY, PQueueW, PQueueH);
            string id = e.Running ? "dq:run" : "dq:" + i;
            bool hov = v.Hover == id;
            Icon(e.ItemId, (c.Item1, c.Item2, PQueueH, PQueueH), 14, e.Name);
            T($"x{e.Times}", c.Item1 + c.Item3 - 15, c.Item2 + 10, 16, Gold, true, 30);
            T(e.Running ? "RUN" : $"#{i + 1}", c.Item1 + c.Item3 - 15, c.Item2 + c.Item4 - 22, 12, e.Running ? Teal : Muted, true, 30);
            if (e.Running) Rim(c, Teal, 2);
            if (hov) { Rim(c, Hover, 3); T("REMOVE", c.Item1 + c.Item3 / 2, c.Item2 + c.Item4 / 2 - 8, 14, Hover, true); }
            btns.Add(new AnyScreen.Btn(id, c.Item1 * sx / W, c.Item2 * sy / H, c.Item3 * sx / W, c.Item4 * sy / H));
        }
        if (q.Count > 6) T($"+{q.Count - 6} MORE", 512, 497, 11, Muted, true);

        // actions
        if (st.HasPowerSwitch) Btn("power", PBtn1, st.Enabled ? "PAUSE" : "START", art != null);
        if (q.Count > 0) Btn("clear", PBtn2, "CLEAR QUEUE", art != null);
    }
}
