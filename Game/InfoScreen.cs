using Keen.VRage.Library.Mathematics;
using Keen.VRage.Render.Contracts;
using Keen.VRage.UI.Shared;

namespace SE2Touchscreen.Game;

/// <summary>
/// Proofs 23 + 25, client side: the dashboard of tiles ("Themed: Info", and the OS DASHBOARD app).
///
/// Responsive, like a web page: text size comes from the screen's SMALLER side (so a rotated or tall screen
/// gets the same text as a wide one), the number of columns from its width (4 / 3 / 2 / 1), tile heights from fixed
/// cell rows, and when the tiles do not fit the body scrolls with the wheel. Long names are cut, never squashed.
///
/// Pages (AnyScreen.InfoPageOf): "" the dashboard, "add" (ADD APP), "layout" / "layout:i" (arranging; i = the selected
/// tile, its controls in the footer), "set:i" / "new:i" (a widget's settings, full screen, from its right-click menu).
/// </summary>
internal static partial class Hooks
{
    /// <summary>A value's key ("PUMP #2" when two rows share a name) -> the name the screen shows ("PUMP").</summary>
    private static readonly Dictionary<string, string> PlainNames = new();
    // C1: buttons per row - PER ROW, else one per quarter of the widget's width
    /// <summary>NOTICE BOARD text: kept in the widget's Search with %-escapes (the layout text can't hold : , ; =).</summary>
    internal static string NoteText(InfoTile t) => t.Search.Replace("%3A", ":").Replace("%2C", ",").Replace("%3B", ";").Replace("%3D", "=").Replace("%25", "%");
    internal static string NoteEscape(string s) => s.Replace("%", "%25").Replace(":", "%3A").Replace(",", "%2C").Replace(";", "%3B").Replace("=", "%3D");
    internal static int BtnPer(InfoTile t) => PerRowSet(t) is > 0 and var s ? s : Math.Max(1, t.W);


    // step 1 (layout, from the mockup): values per row. It starts from the widget's WIDTH in quarters
    // (gauges 1/4 = 1, 2/4 = 3, 3/4 = 4, FULL = 6; lists 1, 1, 2, 2); a "perN" flag (PER ROW) overrides it
    internal static int PerRowSet(InfoTile t)
    {
        foreach (var f in t.Flags.Split(','))
            if (f.StartsWith("per") && int.TryParse(f[3..], out int n) && n is >= 1 and <= 6) return n;
        return 0;
    }
    internal static int PerRow(InfoTile t, int items, bool chart)
    {
        int set = PerRowSet(t);
        int def = chart ? t.W switch { 1 => 1, 2 => 3, 3 => 4, _ => 6 } : t.W switch { 1 or 2 => 1, _ => 2 };
        return Math.Clamp(set > 0 ? set : def, 1, Math.Max(1, items));
    }
    /// <summary>A reading split for SHOW - the number and the unit after it ("3.4 KW" -> 3.4, KW; "42%" -> 42, %;
    /// "339 / 500 KW" -> 339 / 500, KW). A word with no digit ("WAITING") is all number, no unit.</summary>
    internal static (string Num, string Unit) SplitReading(string s)
    {
        s = s.Trim();
        if (!s.Any(char.IsDigit)) return (s, "");
        if (s.EndsWith("%")) return (s[..^1].TrimEnd(), "%");
        int sp = s.LastIndexOf(' ');
        if (sp > 0 && !s[(sp + 1)..].Any(char.IsDigit)) return (s[..sp].TrimEnd(), s[(sp + 1)..]);
        return (s, "");
    }
    /// <summary>How every LOOK shows a value - its number with a short unit ("3.4 KW", "45%"), and its % when
    /// SHOW asks for it. A value with no reading of its own (cargo TOTAL, WORKING) shows its % as its number. dial: a
    /// gauge shows "339 / 500" as 339.</summary>
    internal static (string Main, string Pct) Present(InfoTile t, string key, string reading, double? frac, bool dial = false)
    {
        string pct = frac is { } f ? $"{Math.Clamp(f, 0, 1) * 100:0}%" : "";
        if (reading.Trim() == "") return (t.Shows(key, 'N') ? pct : "", "");
        var (num, unit) = SplitReading(reading);
        if (dial && num.Contains('/')) num = num[..num.IndexOf('/')].TrimEnd();
        (num, unit) = StepUp(num, ShortUnit(unit));
        string main = t.Shows(key, 'N') ? num + (t.Shows(key, 'U') && unit != "" ? (unit == "%" ? "%" : " " + unit) : "") : "";
        string pc = t.Shows(key, 'P') && !(unit == "%" && main != "") ? pct : "";
        return (main, pc);
    }
    /// <summary>A power reading of 1000 or more steps up a unit (2450 KW -> 2.45 MW), every number of it
    /// together ("1200 / 2500 KW" -> "1.2 / 2.5 MW"), so the text stays short and can be drawn larger.</summary>
    private static readonly string[][] UnitSteps = { new[] { "W", "KW", "MW", "GW" }, new[] { "WH", "KWH", "MWH", "GWH" } };
    internal static (string Num, string Unit) StepUp(string num, string unit)
    {
        var steps = UnitSteps.FirstOrDefault(s => s.Contains(unit.ToUpperInvariant()));
        if (steps == null) return (num, unit);
        var parts = num.Split('/').Select(p => p.Trim()).ToList();
        var vals = new List<double>();
        foreach (var p in parts)
        {
            if (!double.TryParse(p, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var x)) return (num, unit);
            vals.Add(x);
        }
        int at = Array.IndexOf(steps, unit.ToUpperInvariant());
        double top = vals.Max(x => Math.Abs(x));
        if (top < 1000 || at == steps.Length - 1) return (num, unit.ToUpperInvariant());
        while (top >= 1000 && at < steps.Length - 1) { top /= 1000; at++; vals = vals.Select(x => x / 1000).ToList(); }
        string Fmt(double x, string raw) => (raw.StartsWith('+') ? "+" : "") +
            (Math.Abs(x) >= 100 ? x.ToString("0", System.Globalization.CultureInfo.InvariantCulture) : Math.Abs(x) >= 10 ? x.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) : x.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
        return (string.Join(" / ", vals.Select((x, k) => Fmt(x, parts[k]))), steps[at]);
    }
    /// <summary>The same on one line (lists, numbers): "3.4 KW  45%".</summary>
    internal static string PresentLine(InfoTile t, string key, string reading, double? frac)
    {
        var (main, pc) = Present(t, key, reading, frac);
        return main != "" && pc != "" ? main + "  " + pc : main + pc;
    }
    // step 3 colours to pick for one value (right click > COLOUR); AUTO = the theme's own
    internal static readonly (string Name, uint? Rgb)[] ValueColours =
        { ("AUTO", null), ("GREEN", 0x3fd46a), ("RED", 0xff4a32), ("ORANGE", 0xff8a1e), ("YELLOW", 0xffd23a), ("BLUE", 0x3d8fd1), ("TEAL", 0x2fd6c8), ("WHITE", 0xe8eef0) };

    // the mockup's widget head: title + code, a rule with an accent start, the sub line - in text heights
    private const float HeadK = 2.45f;
    private const float BtnHK = 2.6f;
    private static float BtnHOf(InfoTile t) => t.Has("blist") ? 1.6f : t.Has("bcomp") ? 1.45f : BtnHK;   // LOOK: TILES / LIST / COMPACT   // C1: a control button's height in text heights

    internal static string WidthLabel(int w) => w switch { 1 => "1/4", 2 => "2/4", 3 => "3/4", _ => "FULL" };
    // one gauge cell: the dial (radius r, from the cell width) and its name under it
    private static float GaugeR(float cellW, float gu) => Math.Max(gu, Math.Min(cellW, gu * 7.5f) * 0.4f);
    // a graph cell: its name + reading, the sparkline (HEIGHT 1 / 2 / 3 times the first), the gap
    private static float SparkCellH(float gu, int tall = 1) => gu * 1.6f + gu * 2.2f * tall;
    private static int GraphTall(InfoTile t) => t.Has("gh3") ? 3 : t.Has("gh2") ? 2 : 1;
    /// <summary>Long unit words as the mockup writes them (3440 Kilowatts -> 3440 KW).</summary>
    internal static string ShortUnit(string unit) => unit.ToUpperInvariant() switch
    {
        "WATTS" or "WATT" => "W", "KILOWATTS" or "KILOWATT" => "KW", "MEGAWATTS" or "MEGAWATT" => "MW", "GIGAWATTS" or "GIGAWATT" => "GW",
        "KILOWATT-HOURS" or "KILOWATT HOURS" => "KWH", "MEGAWATT-HOURS" or "MEGAWATT HOURS" => "MWH", "LITRES" or "LITERS" => "L", _ => unit,
    };
    // the mockup's NUMBER look: a big reading (larger when it is the only one) with its name under it
    private static float NumPx(int n, float gu) => gu * (n < 2 ? 2.6f : 1.7f);
    private static float NumCellH(int n, float gu) => NumPx(n, gu) * 1.1f + gu * 0.75f * 1.4f + gu * 0.5f;   // a graph cell: name + reading, the sparkline, the gap
    private static float GaugeCellH(float r, float gu) => r * 1.5f + gu * 1.3f;

    private static string InfoLabel(string kind) => WidgetKinds.Of(kind).Label;
    /// <summary>Whether a widget draws its LOOK as GAUGE / NUMBER / GRAPH: only kinds whose sheet offers it (a flag left
    /// from before is ignored).</summary>
    private static bool Charts(InfoTile t) => WidgetKinds.Of(t.Kind).Has(WidgetOption.ChartLook);
    // a chart-able widget's sub-line count and its empty text, as each kind's list wrote them
    private static string CountOf(InfoTile t, InfoTileData d, int rows) => t.Kind switch
    {
        "cargo" => $"{d.Fill * 100:0}% FULL  //  {(d.Summary != "" ? d.Summary : $"{rows} BLOCKS")}",   // the blocks in the total, not the rows on show
        "prod" => $"{(d.Machines ?? new()).Count(m => m.Level == 0)} WORKING",
        "power" or "gas" or "damage" or "docked" => d.Summary,
        "twr" or "gasprod" or "flight" or "reserves" or "short" or "cmass" when d.Summary != "" => d.Summary,
        _ => $"{rows} ITEMS",
    };
    private static string NothingText(InfoTile t, InfoTileData d) => t.Kind switch
    {
        "damage" => "ALL SYSTEMS NOMINAL", "gas" => "NO TANKS ON THIS GRID", "power" => "NO POWER BLOCKS MATCH",
        "cargo" => "NO CONTAINERS MATCH", "prod" => "NO MACHINES MATCH", "docked" => "NOTHING DOCKED",
        "twr" or "flight" or "reserves" or "cmass" => "NOTHING TO SHOW",
        "short" => d.Summary == "NO QUOTAS SET" ? "SET QUOTAS ON AN ITEM COUNT" : "ALL STOCKED",
        "battery" or "flow" => "NO BATTERIES MATCH",
        _ => t.Has("pick") ? "TICK BLOCKS IN ITS SETTINGS" : "NO BLOCKS MATCH",
    };
    /// <summary>One value of a chart-able widget, whatever LOOK draws it. Id = its row id (or its name when it has
    /// no row: cargo TOTAL, WORKING, INTEGRITY); Key = where its own settings are kept; Label = the name a gauge, number
    /// or graph writes (unique in the widget: its history's name); Frac = how full (null: it can't be a gauge).</summary>
    private readonly record struct WVal(string Id, string Key, string Name, string Label, string Reading, double? Frac, ColorSRGB Col,
                                        string? Icon, bool Total, bool History);

    /// <summary>Text that never overflows: shrinks a little (to 80 %), then cuts with "..". align 0 left, 1 centre, 2 right.</summary>
    private static void TextFit(IDrawBatch batch, Font font, string text, float x, float y, float px, ColorSRGB col, float maxW, int align = 0)
    {
        if (maxW <= 0 || text == "") return;
        float w = TextW(font, text, px);
        if (w > maxW && w * 0.8f <= maxW) { float k = maxW / w; y += px * (1 - k) / 2; px *= k; w = maxW; }
        else if (w > maxW)
        {
            px *= 0.8f; y += px * 0.1f;
            int n = text.Length;
            while (n > 1 && TextW(font, text[..n] + "..", px) > maxW) n--;
            text = text[..n] + "..";
            w = TextW(font, text, px);
        }
        float tx = align == 1 ? x - w / 2 : align == 2 ? x - w : x;
        Text(batch, font, text, tx, y, px, col, false);
    }

    /// <param name="y0">0 = the whole screen (Themed: Info); else the OS DASHBOARD app, drawn below the OS header at y0.</param>
    private static void RenderInfo(IDrawBatch batch, Font font, float W, float H, PanelState st, AnyScreen.View v, Skin sk, string key, List<AnyScreen.Btn> btns, float y0 = 0, bool bare = false)
        => new InfoView(batch, font, W, H, st, v, sk, key, btns, y0, bare).Draw();

    /// <summary>One draw of an Info screen: the dashboard, its pages (ADD APP, a widget's settings, first set-up) and the
    /// right-click menu. Built for every draw. Its fields are what every part shares (sizes, colours, the page, the
    /// header and footer bands); <see cref="Draw"/> reads as the outline. Parts live in InfoView.*.cs.</summary>
    private sealed partial class InfoView
    {
        // the draw call
        private readonly IDrawBatch batch;
        private readonly Font font;
        private readonly float W, H, y0;
        private readonly PanelState st;
        private readonly AnyScreen.View v;
        private readonly Skin sk;
        private readonly string key;
        private readonly List<AnyScreen.Btn> btns;
        private readonly bool bare;

        // set up by Setup / Header / Footer / WidgetArea
        private InfoInfo info = null!;
        private ColorSRGB Bg, Panel, Line, Txt, Muted, Accent, Good, Warn, Bad, Hover;
        private float S, uiK, u, m, g, rowH, rule, fpx;
        private string page = "";
        private int selected, setting;
        private bool isNew, layoutMode, embedded;
        private float barY, barH;
        private List<(string Id, string Label, ColorSRGB Col, bool On)> fb = null!;   // Col: edge and text colour
        private float fu, fbh;
        private List<(float X, int Row, float W, int I)> placed = null!;
        private int frows;
        private float footH, fy, top, bottom, ax, aw, ay, ah;

        // set up by Dashboard
        private const int cols = 4;   // a screen is always 4 columns; WIDTH = quarters
        private float cw, chh;
        private float[] colY = null!;
        private List<(int I, float X, float Y, float Wd, float Ht)> spots = null!;
        private (float X, float Y)? addSpot;
        private float addW, totalH, step, sy, headH;
        private int maxScroll, scroll, tileBtns;

        public InfoView(IDrawBatch batch, Font font, float W, float H, PanelState st, AnyScreen.View v, Skin sk, string key,
                        List<AnyScreen.Btn> btns, float y0, bool bare)
        {
            this.batch = batch; this.font = font; this.W = W; this.H = H; this.st = st; this.v = v; this.sk = sk;
            this.key = key; this.btns = btns; this.y0 = y0; this.bare = bare;
        }

        public void Draw()
        {
            Setup();
            Header();
            if (info.Locked) { LockedPage(); return; }
            if (info.Tiles.Count == 0) AnyScreen.ForgetPins(key);   // CLEAR ALL: a new set of widgets is saved again
            HeaderButtons();
            Footer();
            WidgetArea();
            // ---- pages ----
            if (bare && info.Tiles.Count == 0) { BareEmpty(); return; }
            if (info.Empty && info.Tiles.Count == 0 && page == "") { FirstSetup(); return; }
            if (page.StartsWith("add")) { AddApp(); return; }
            if (setting >= 0 && setting < info.Tiles.Count) { DrawSettings(setting, ax, ay, aw, ah); return; }   // a widget's settings get the whole screen
            Dashboard();
            WidgetMenu();
            ScrollBar();
            if (!bare && page == "" && AnyScreen.PopOf(key) is { } pop && pop < info.Data.Count && WidgetKinds.HasProductPopup(info.Tiles[pop].Kind)) ProductPopup(pop);
        }

        private void Setup()
        {
            _cullY0 = _cullY1 = 0;   // no culling unless the widget area sets it
            info = st.Info!;
            (Bg, Panel, Line, Txt, Muted, Accent, Good, Warn, Bad, Hover) = PaletteOf(sk);

            // ---- responsive units: everything from the smaller side ----
            S = Math.Min(W, H);
            uiK = _uiScale > 0 ? _uiScale : 1;      // bigger on physically small screens
            u = Math.Max(11f, S * 0.036f) * uiK;    // base text height
            m = S * 0.02f; g = u * 0.35f;           // margin, gap
            rowH = u * 1.9f;                        // a control row
            rule = Math.Max(2, u * 0.12f);
            page = bare ? "" : AnyScreen.InfoPageOf(key);   // a bare cockpit screen only shows its widgets
            selected = Sel("layout:"); setting = Sel("set:") >= 0 ? Sel("set:") : Sel("new:");
            isNew = page.StartsWith("new:");   // ADD APP: a new widget's settings - PLACE goes to the dashboard
            layoutMode = page == "layout" || page.StartsWith("layout:");

            embedded = y0 > 0;
            Fill(batch, 0, y0, W, H - y0, Bg);
            GridIn(y0, H);
            if (PlainNames.Count > 4000) PlainNames.Clear();
            // widget row text: the LCD's FONT SIZE setting
            fpx = _lcdFontPx > 0 ? Math.Clamp(_lcdFontPx, u * 0.6f, S * 0.15f) : u * 0.9f;
        }

        private void Header()
        {
            // ---- header (embedded: an app bar under the OS header) ----
            if (bare) { barY = y0; barH = 0; }
            else if (!embedded)
            {
                barY = 0; barH = u * 3.2f;
                Fill(batch, 0, 0, W, barH, Panel);
                Fill(batch, 0, barH - rule, W, rule, Accent);
                TextFit(batch, font, st.Name.ToUpperInvariant(), m, barH * 0.14f, u * 1.35f, Accent, W * 0.5f);
                TextFit(batch, font, $"INFO  //  {info.Grid.ToUpperInvariant()}", m, barH * 0.6f, u * 0.75f, Muted, W * 0.5f);
            }
            else
            {
                barY = y0 + m * 0.4f; barH = rowH;
                string title = setting >= 0 ? $"{InfoLabel(info.Tiles[setting].Kind)}  //  SETTINGS"
                             : layoutMode ? (_infoTitle ?? "DASHBOARD") + "  //  ARRANGE" : "";   // the plain dashboard: no title
                // the plain dashboard has no title and no buttons: no app bar, the widgets start under the OS header
                if (title == "" && page == "") { barY = y0; barH = 0; }
                else TextFit(batch, font, title, m, barY + (barH - u) / 2, u, Accent, W * 0.45f);
            }
        }

        /// <summary>The biometric lock: the header and this message only (nothing else is drawn or can be pressed).</summary>
        private void LockedPage()
        {
            TextFit(batch, font, "ACCESS DENIED", W / 2, H * 0.38f, u * 2.5f, Bad, W - 2 * m, 1);
            TextFit(batch, font, "SORRY, YOUR BIOMETRICS ARE NOT RECOGNISED", W / 2, H * 0.52f, u * 1.1f, Txt, W - 2 * m, 1);
        }

        private void HeaderButtons()
        {
            if (!bare)
            {
                // right of the bar, one or two plain buttons for the page you are on
                float bh = embedded ? barH : barH * 0.6f, by = barY + (barH - bh) / 2, bx = W - m;
                void BarBtn(string id, string label, bool main)
                {
                    float bw = BtnW(label, u * 0.9f); bx -= bw;
                    Btn(id, bx, by, bw, bh, label, main ? Accent : Line, main ? Accent : Bg, main ? Bg : Txt, u * 0.9f);
                    bx -= g * 2;
                }
                if (setting >= 0 && isNew) BarBtn("info:placed", "PLACE", true);
                else if (setting >= 0) BarBtn($"info:done:{setting}", "DONE", true);
                else if (layoutMode) BarBtn("info:layout", "DONE", true);
                // (no EDIT LAYOUT: right click a widget for its size, look, place and REMOVE)
            }
        }

        private void Footer()
        {
            // ---- footer: tips, or (edit layout) the selected tile's controls ----
            fb = new List<(string Id, string Label, ColorSRGB Col, bool On)>();
            if (layoutMode)
            {
                if (selected >= 0)
                {
                    var t = info.Tiles[selected];
                    // UP / DOWN: trade places with the widget above / below in its column
                    int up = Neighbour(selected, -1), dn = Neighbour(selected, 1);
                    fb.Add((up >= 0 ? $"info:do:swap:{selected}:{up}" : "info:do:noop", "UP", Line, false));
                    fb.Add((dn >= 0 ? $"info:do:swap:{selected}:{dn}" : "info:do:noop", "DOWN", Line, false));
                    fb.Add(($"info:do:size:{selected}", $"WIDTH {WidthLabel(t.W)}", Line, false));
                    fb.Add((AnyScreen.AskOf(key) == $"info:do:del:{selected}" ? $"info:do:del:{selected}" : $"ask:info:do:del:{selected}",
                            AnyScreen.AskOf(key) == $"info:do:del:{selected}" ? "CONFIRM REMOVE" : "REMOVE", Bad, false));
                }
                fb.Add(("|", "", Line, false));   // right-hand group
                fb.Add(("info:page:add:l", "+ ADD TILE", Accent, false));
                fb.Add((AnyScreen.AskOf(key) == "info:do:reset" ? "info:do:reset" : "ask:info:do:reset", AnyScreen.AskOf(key) == "info:do:reset" ? "CONFIRM CLEAR" : "CLEAR ALL", Bad, false));
            }
            fu = u * 0.85f; fbh = rowH * 0.85f;
            // lay the footer buttons out in as many rows as they need
            placed = new List<(float X, int Row, float W, int I)>();
            frows = 1;
            if (fb.Count > 0)
            {
                float fx = m; int row = 0;
                int split = fb.FindIndex(b => b.Id == "|");
                float rightW = fb.Skip(split + 1).Sum(b => BtnW(b.Label, fu) + g);
                for (int k = 0; k < fb.Count; k++)
                {
                    if (k == split)
                    {
                        // right group: same row, pushed right, if it fits; else a new row
                        if (fx + rightW > W - m) { row++; }
                        fx = W - m - rightW + g;
                        continue;
                    }
                    float bw = BtnW(fb[k].Label, fu);
                    if (fx + bw > W - m && fx > m) { row++; fx = m; }
                    placed.Add((fx, row, bw, k));
                    fx += bw + g;
                }
                frows = row + 1;
            }
            footH = bare ? 0 : fb.Count > 0 ? frows * (fbh + g) + g : u * 1.6f;
            fy = H - footH;
            DrawFoot();
        }

        /// <summary>The band between the header and the footer that the pages and widgets use.</summary>
        private void WidgetArea()
        {
            top = barY + barH + m * 0.6f; bottom = fy - m * 0.5f;
            ax = m; aw = W - 2 * m; ay = top; ah = bottom - top;
        }

        /// <summary>A bare cockpit screen with no widgets yet.</summary>
        private void BareEmpty()
        {
            TextFit(batch, font, _infoTitle ?? "SCREEN", W / 2, ay + ah * 0.3f, u * 1.6f, Accent, aw, 1);
            TextFit(batch, font, "SET IT UP ON THE MAIN DISPLAY  //  SCREENS", W / 2, ay + ah * 0.3f + u * 2.4f, u * 0.8f, Muted, aw, 1);
        }

        /// <summary>First time: how should this screen be laid out?</summary>
        private void FirstSetup()
        {
            // first time: how should this screen be laid out? (side by side on wide screens, stacked on tall ones)
            TextFit(batch, font, "SET UP THIS SCREEN", W / 2, ay, u * 1.4f, Accent, aw, 1);
            bool side = aw > ah;
            float cy0 = ay + u * 2.2f, bw = side ? (aw - g * 3) / 2 : aw, bh = side ? ah - u * 2.2f : (ah - u * 2.2f - g) / 2;
            void Choice(string id, float x, float y, string label, string blurb, bool full)
            {
                bool hov = v.Hover == id;
                Fill(batch, x, y, bw, bh, hov ? Line : Panel);
                float ps = Math.Min(bw, bh) * 0.4f, px0 = x + (bw - ps * 1.4f) / 2, py0 = y + bh * 0.1f, pw = ps * 1.4f, ph = ps, gg = ps * 0.06f;
                if (full) Fill(batch, px0, py0, pw, ph, hov ? Hover : Muted);
                else { Fill(batch, px0, py0, pw / 2 - gg, ph / 2 - gg, hov ? Hover : Muted); Fill(batch, px0 + pw / 2, py0, pw / 2, ph / 2 - gg, hov ? Hover : Muted); Fill(batch, px0, py0 + ph / 2, pw, ph / 2, hov ? Hover : Muted); }
                TextFit(batch, font, label, x + bw / 2, py0 + ph + u * 0.6f, u * 1.3f, hov ? Hover : Txt, bw * 0.9f, 1);
                TextFit(batch, font, blurb, x + bw / 2, py0 + ph + u * 2.2f, u * 0.75f, Muted, bw * 0.9f, 1);
                btns.Add(new AnyScreen.Btn(id, x / W, y / H, bw / W, bh / H));
            }
            Choice("info:do:layout:widgets", ax, cy0, "WIDGETS", "A GRID OF TILES", false);
            if (side) Choice("info:do:layout:full", ax + bw + g * 3, cy0, "FULLSCREEN", "ONE TILE FILLS THE SCREEN", true);
            else Choice("info:do:layout:full", ax, cy0 + bh + g, "FULLSCREEN", "ONE TILE FILLS THE SCREEN", true);
        }

        private void AddApp()
        {
            // ---- ADD APP (the mockup's catalogue): categories on the left, the chosen one's apps on the right as cut-corner
            // cards (code, name, what it does); an app adds its widget and opens its settings (PLACE puts it on the dashboard).
            // Rows keep their size; the wheel scrolls the apps ----
            string cat = page.StartsWith("add:c:") ? page[6..] : "controls";
            TextFit(batch, font, "ADD APP", ax, ay, u, Accent, aw);
            float top2 = ay + u * 1.7f, room = ay + ah - top2;
            // sizes from the mockup: category rows a chip high, app cards about 2.7 text heights; each column scrolls on its own
            float catW = Math.Min(aw * 0.36f, u * 9.5f), cgap = g * 0.6f, catH = rowH * 0.8f, sbW = Math.Max(2, g * 0.4f);
            AnyScreen.SetScrollSplit(key, (ax + catW + g) / W);   // the wheel left of this scrolls the categories
            string ckey = key + "|cat";
            int fitCats = Math.Max(1, (int)((room + cgap) / (catH + cgap)));
            var cats = WidgetKinds.Categories;
            int firstCat = Math.Clamp(AnyScreen.ScrollOf(ckey), 0, Math.Max(0, cats.Length - fitCats));
            AnyScreen.SetScroll(ckey, firstCat);
            for (int k = firstCat; k < cats.Length && k < firstCat + fitCats; k++)
            {
                var (cid, clabel, cglyph) = (cats[k].Id, cats[k].Label, cats[k].Glyph);
                float cy2 = top2 + (k - firstCat) * (catH + cgap);
                string id = "info:page:add:c:" + cid;
                bool on = cid == cat, hov = v.Hover == id;
                if (sk.Decor == Decor.Belter) CutBox(ax, cy2, catW, catH, u * 0.35f, on ? Accent : hov ? Line : Panel, null, 0);
                else Fill(batch, ax, cy2, catW, catH, on ? Accent : hov ? Line : Panel);
                var tc = on ? Bg : hov ? Hover : Txt;
                float gs = Math.Min(u * 0.95f, catH * 0.7f), tx2 = ax + u * 0.5f + gs + u * 0.45f, ts = u * 0.85f;
                Glyph(cglyph, ax + u * 0.5f, cy2 + (catH - gs) / 2, gs, tc);
                TextFit(batch, font, clabel, tx2, cy2 + (catH - ts) / 2, ts, tc, ax + catW - tx2 - u * 0.3f);
                if (on) TextFit(batch, font, clabel, tx2 + Math.Max(1, u * 0.05f), cy2 + (catH - ts) / 2, ts, tc, ax + catW - tx2 - u * 0.3f);   // bold
                btns.Add(new AnyScreen.Btn(id, ax / W, cy2 / H, catW / W, catH / H));
            }
            if (cats.Length > fitCats)
            {
                float sbH = fitCats * (catH + cgap) - cgap, sbX = ax + catW + g * 0.5f;
                Fill(batch, sbX, top2, sbW, sbH, Line);
                Fill(batch, sbX, top2 + sbH * firstCat / cats.Length, sbW, sbH * fitCats / cats.Length, Accent);
            }
            if (cat == "help") { HelpCards(ax + catW + g * 2, top2, ax + aw - (ax + catW + g * 2)); return; }
            // the apps: one card each; not built yet = dim with SOON
            // THIS BLOCK only offers what the screen's own block has: POWER on anything with a switch, the recipe /
            // queue widgets only on production blocks
            // SOURCE PRIORITY only on a machine whose recipes merge (st.Merges)
            bool Fits(WidgetKind a) => !WidgetKinds.IsThisBlock(a.Id) || (a.Id switch
            {
                "mpower" => st.HasPowerSwitch,
                "msrc" => st.Queue != null && st.Merges,
                _ => st.Queue != null,
            });
            var apps = (cats.FirstOrDefault(c => c.Id == cat)?.Kinds ?? Array.Empty<string>()).Select(WidgetKinds.Of).Where(Fits).ToList();
            if (apps.Count == 0) TextFit(batch, font, "NOTHING FOR THIS BLOCK", ax + catW + g * 2, top2 + u, u * 0.85f, Muted, ax + aw - (ax + catW + g * 2));
            float axx = ax + catW + g * 2, aww = ax + aw - axx - sbW - g * 0.5f, agap = g * 0.6f, appH = u * 2.7f;
            int fitApps = Math.Max(1, (int)((room + agap) / (appH + agap)));
            int firstApp = Math.Clamp(AnyScreen.ScrollOf(key), 0, Math.Max(0, apps.Count - fitApps));
            AnyScreen.SetScroll(key, firstApp);
            int newIndex = info.Tiles.Count;
            for (int k = firstApp; k < apps.Count && k < firstApp + fitApps; k++)
            {
                var a = apps[k];
                bool ready = a.Built;
                string id = $"info:do:add:{a.Id}:{newIndex}";
                bool hov = ready && v.Hover == id;
                float ay2 = top2 + (k - firstApp) * (appH + agap);
                if (sk.Decor == Decor.Belter) CutBox(axx, ay2, aww, appH, u * 0.45f, hov ? Line : Panel, null, 0);
                else Fill(batch, axx, ay2, aww, appH, hov ? Line : Panel);
                string code = $"{WidgetKinds.CodeOf(a.Id)}/{k + 1:00}";   // its home code in every list
                float cs = u * 0.6f, tp = u * 0.95f, sp = u * 0.62f, ip = u * 0.6f;
                float codeW = TextW(font, "CTL/00", cs) + ip;
                float ty2 = ay2 + (appH - tp - sp * 1.3f) / 2;
                TextFit(batch, font, code, axx + ip, ty2 + (tp - cs) * 0.6f, cs, ready ? Accent : Line, codeW);
                TextFit(batch, font, a.Label, axx + ip + codeW, ty2, tp, !ready ? Line : hov ? Hover : Txt, aww - ip * 2 - codeW);
                if (ready) TextFit(batch, font, a.Label, axx + ip + codeW + Math.Max(1, u * 0.04f), ty2, tp, hov ? Hover : Txt, aww - ip * 2 - codeW);   // bold
                TextFit(batch, font, ready ? a.Blurb : "SOON", axx + ip + codeW, ty2 + tp * 1.3f, sp, ready ? Muted : Line, aww - ip * 2 - codeW);
                if (ready) btns.Add(new AnyScreen.Btn(id, axx / W, ay2 / H, aww / W, appH / H));
            }
            if (apps.Count > fitApps)
            {
                float sbH = fitApps * (appH + agap) - agap, sbX = ax + aw - sbW;
                Fill(batch, sbX, top2, sbW, sbH, Line);
                Fill(batch, sbX, top2 + sbH * firstApp / apps.Count, sbW, sbH * fitApps / apps.Count, Accent);
            }
        }

        /// <summary>ADD APP > HELP: link cards instead of widgets, each in its own colours. A press arms the card
        /// (ask:link:...), the second press opens the link in the browser (AnyScreen.Press -> HelpLink, local only).
        /// A card without a URL yet (the mod pack) is dim with COMING SOON.</summary>
        private void HelpCards(float x, float y, float w)
        {
            float gap = g * 0.6f, h = u * 3.2f, ip = u * 0.6f, gs = h * 0.56f;
            foreach (var l in HelpLink.Links)
            {
                bool ready = l.Url != "";
                string armedId = "link:" + l.Id, id = AnyScreen.AskOf(key) == armedId ? armedId : "ask:" + armedId;
                bool armed = id == armedId, hov = ready && (v.Hover == armedId || v.Hover == "ask:" + armedId);
                var brand = Hex(l.Color);
                var face = ready ? brand : MixBg(brand, 0.45f);
                if (sk.Decor == Decor.Belter) CutBox(x, y, w, h, u * 0.45f, hov || armed ? Line : Panel, null, 0);
                else Fill(batch, x, y, w, h, hov || armed ? Line : Panel);
                Fill(batch, x, y, Math.Max(2, u * 0.18f), h, face);   // the brand stripe
                float sq = h - ip * 1.2f;
                Fill(batch, x + ip, y + ip * 0.6f, sq, sq, face);
                Glyph(l.Glyph, x + ip + (sq - gs) / 2, y + ip * 0.6f + (sq - gs) / 2, gs, ready ? Hex(0xFFFFFF) : Muted);
                float tx = x + ip * 2 + sq, tw = x + w - tx - ip, tp = u * 0.95f, sp = u * 0.6f, ty = y + (h - tp - sp * 2.6f) / 2;
                TextFit(batch, font, l.Title, tx, ty, tp, ready ? brand : Muted, tw);
                if (ready) TextFit(batch, font, l.Title, tx + Math.Max(1, u * 0.04f), ty, tp, brand, tw);   // bold
                TextFit(batch, font, armed ? "CLICK AGAIN: OPEN IN YOUR BROWSER" : l.Line1, tx, ty + tp * 1.3f, sp, armed ? Good : ready ? Txt : Muted, tw);
                TextFit(batch, font, ready ? l.Line2 : "COMING SOON  //  " + l.Line2, tx, ty + tp * 1.3f + sp * 1.3f, sp, Muted, tw);
                if (ready) btns.Add(new AnyScreen.Btn(id, x / W, y / H, w / W, h / H));
                y += h + gap;
            }
        }

        // COLUMN LEFT / RIGHT (the widget's right-click menu): a widget stays on its side of the
        // dashboard, stacked in saved order, so heights changing (UNDOCK empties DOCKED SHIPS) never move it across. A
        // full-width widget spans both. A screen saved before this (not Sided) is laid out the old way - where the
        // columns are lowest - until the first look saves each widget's side from that (PinSides).
        private int[]? _cols;

        /// <summary>The column each widget starts at: from its side, or -1 (not Sided yet: wherever is lowest).</summary>
        private int[] ShownCols()
        {
            if (_cols != null) return _cols;
            var cs = new int[info.Tiles.Count];
            for (int i = 0; i < cs.Length; i++)
            {
                int w = Math.Min(info.Tiles[i].W, cols);
                cs[i] = !info.Sided ? -1 : w >= cols || !info.Tiles[i].OnRight ? 0 : w <= 2 ? cols - 2 : cols - w;
            }
            return _cols = cs;
        }

        /// <summary>The widget above (dir -1) or below (+1) this one in its column, or -1.</summary>
        private int Neighbour(int i, int dir)
        {
            if (!info.Sided) return -1;   // the old layout has no columns to go by (saved on the first look)
            var cs = ShownCols();
            int W(int k) => Math.Min(info.Tiles[k].W, cols);
            int C(int k) => Math.Max(0, cs[k]);
            for (int j = i + dir; j >= 0 && j < cs.Length; j += dir)
                if (C(j) < C(i) + W(i) && C(i) < C(j) + W(j)) return j;
            return -1;
        }

        private void Dashboard()
        {
            // ---- the dashboard: widgets stacked into columns in exact pixels - each goes where its columns
            // are lowest, so AUTO heights leave no gaps. The wheel scrolls from one widget top to the next. ----
            cw = (aw - (cols - 1) * g) / cols; chh = u * (info.Tiles.Count > 0 ? 2.4f : 5f);   // + ADD APP: the mockup's 2.4 (5 on an empty screen)
            colY = new float[cols];
            spots = new List<(int I, float X, float Y, float Wd, float Ht)>();
            var colsNow = ShownCols();
            for (int i = 0; i < info.Tiles.Count; i++)
            {
                var t = info.Tiles[i];
                int wc = Math.Min(t.W, cols);
                float ht = NeedH(i, wc * cw + (wc - 1) * g);   // always as tall as its rows
                if (HasFullGraph(i)) ht = Math.Max(ht, ah);   // graph HEIGHT FULL = the screen's height
                var (px, py, pc) = Put(wc, ht, colsNow[i]);
                colsNow[i] = pc;
                spots.Add((i, px, py, wc * cw + (wc - 1) * g, ht));
            }
            // a screen saved before COLUMN: save the side each widget landed on (once), so it stays there
            if (!bare && !info.Sided && info.Tiles.Count > 0)
                AnyScreen.PinSides(key, string.Concat(info.Tiles.Select((t, k) => colsNow[k] + Math.Min(t.W, cols) / 2f > cols / 2f ? 'R' : 'L')));
            // ADD TILE always shows, under the lowest column(s) - across every column when they are level
            addSpot = null;
            addW = cw;
            if (!bare)
            {
                float lo = colY.Min();
                int c0 = Array.FindIndex(colY, c => c <= lo + 0.5f), nc = 0;
                while (c0 + nc < cols && colY[c0 + nc] <= lo + 0.5f) nc++;
                addW = nc * cw + (nc - 1) * g;
                var (adx, ady, _) = Put(nc, chh);
                addSpot = (adx, ady);
            }
            totalH = Math.Max(0, colY.Max() - g);
            // the wheel scrolls one widget row at a time
            step = fpx * 1.7f;
            maxScroll = Math.Max(0, (int)Math.Ceiling((totalH - ah) / step));
            scroll = Math.Clamp(AnyScreen.ScrollOf(key), 0, maxScroll);
            // EDIT LAYOUT: bring the selected widget's top into view when it is off screen
            if (layoutMode && selected >= 0 && spots.FirstOrDefault(sp => sp.I == selected) is { Wd: > 0 } sel
                && (sel.Y + u * 3 < scroll * step || sel.Y > scroll * step + ah - u * 3))
                scroll = Math.Clamp((int)(sel.Y / step), 0, maxScroll);
            AnyScreen.SetScroll(key, scroll);
            sy = scroll * step;
            headH = u * 0.45f * 0.6f + u * HeadK;

            tileBtns = btns.Count;
            batch.ScissorPush(new BoundingBox2I(new Vector2I((int)MathF.Floor(_ox), (int)MathF.Floor(ay + _oy)), new Vector2I((int)MathF.Ceiling(W + _ox), (int)MathF.Ceiling(ay + ah + _oy))));
            _cullY0 = ay - 2; _cullY1 = ay + ah + 2;   // skip shapes outside the widget area (long lists)
            try
            {
                foreach (var (i, x, cy, w, ch) in spots)
                {
                    if (OnScreen(cy, ch) is not { } os) continue;
                    float y = os.Y, h = os.H;
                    // one widget that throws must not blank the whole screen (or leave the clip pushed)
                    try { DrawTile(i, x, y, w, h, os.Skip); }
                    catch (Exception ex) { if (LoggedScreens.Add("tile:" + info.Tiles[i].Kind)) SE2Core.Log.Write($"Drawing a {info.Tiles[i].Kind} widget failed (logged once): {ex.GetType().Name}: {ex.Message}"); }
                    if (layoutMode)
                    {
                        if (i == selected) Outline(x, y, w, h, Accent, rule);
                        else
                        {
                            Fill(batch, x, y, w, h, Hex(sk.Bg, 0.45f));   // others dim while one is selected / edited
                            if (v.Hover == "info:page:layout:" + i) Outline(x, y, w, h, Hover, rule);
                        }
                        btns.Add(new AnyScreen.Btn("info:page:layout:" + i, x / W, y / H, w / W, h / H));
                    }
                    else
                    {
                        if (v.Hover == "info:zoom:" + i || (v.Hover?.StartsWith($"info:v:{i}:") ?? false)) Outline(x, y, w, h, Hover, rule);
                        if (!bare) btns.Add(new AnyScreen.Btn("info:zoom:" + i, x / W, y / H, w / W, h / H));
                    }
                }
                // the widgets' buttons: only their part inside the widget area can be pressed
                for (int k = btns.Count - 1; k >= tileBtns; k--)
                {
                    var bb = btns[k];
                    double t0 = Math.Max(bb.Y, ay / H), t1 = Math.Min(bb.Y + bb.H, (ay + ah) / H);
                    if (t1 <= t0) btns.RemoveAt(k); else btns[k] = bb with { Y = t0, H = t1 - t0 };
                }
                if (addSpot is { } ad && OnScreen(ad.Y, chh) is { Skip: 0 } aos)
                {
                    float x = ad.X, y = aos.Y, hh = aos.H;
                    bool hov = v.Hover == (layoutMode ? "info:page:add:l" : "info:page:add");
                    // the mockup: an outlined, cut-corner box on the background with a + and "+ ADD APP"
                    var ac = hov ? Hover : Muted;
                    if (sk.Decor == Decor.Belter) CutBox(x, y, addW, hh, u * 0.8f, Bg, hov ? Hover : Line, hov ? 3 : 2);
                    else { Fill(batch, x, y, addW, hh, hov ? Hover : Line); Fill(batch, x + 2, y + 2, addW - 4, hh - 4, Bg); }
                    float ps = Math.Min(u * 1.6f, hh * 0.42f), blockH = ps + u * 0.3f + u * 0.85f, py = y + (hh - blockH) / 2;
                    Plus(x + addW / 2, py + ps / 2, ps, ac);
                    TextFit(batch, font, "+ ADD APP", x + addW / 2, py + ps + u * 0.3f, u * 0.85f, ac, addW * 0.9f, 1);
                    btns.Add(new AnyScreen.Btn(layoutMode ? "info:page:add:l" : "info:page:add", x / W, y / H, addW / W, hh / H));
                }
            }
            finally
            {
                batch.ScissorPop();
                _cullY0 = _cullY1 = 0;
            }
        }

        private void ScrollBar()
        {
            // scroll bar when the tiles run past the screen
            if (totalH > ah + 0.5f)
            {
                DrawScrollBar(batch, W - m * 0.7f, ay, m * 0.4f, ah, ah, totalH, sy / (totalH - ah), rowH, Panel, Line);
            }
        }

        // ---------------------------------------------------------------- shared helpers

        int Sel(string prefix) => page.StartsWith(prefix) && int.TryParse(page[prefix.Length..], out int k) && k >= 0 && k < info.Tiles.Count ? k : -1;

        // the mockup's faint grid behind everything (Belter); also redrawn in a band that gets cleared again
        void GridIn(float ya, float yb)
        {
            if (sk.Decor != Decor.Belter || yb <= ya) return;
            var gl = new ColorSRGB(Line, 0.13f); float gs0 = u * 2, gw = Math.Max(1, u * 0.06f);
            for (float gx = gs0; gx < W; gx += gs0) Fill(batch, gx, ya, gw, yb - ya, gl);
            for (float gy = y0 + gs0; gy < yb; gy += gs0) if (gy + gw > ya) Fill(batch, 0, gy, W, gw, gl);
        }


        void Btn(string id, float x, float y, float w, float h, string label, ColorSRGB edge, ColorSRGB fill, ColorSRGB text, float size = 0)
        {
            bool hov = v.Hover == id;
            float b = Math.Max(1.5f, h * (hov ? 0.08f : 0.045f));
            if (sk.Decor == Decor.Belter) CutBox(x, y, w, h, u * 0.35f, fill, hov ? Hover : edge, b);
            else
            {
                Fill(batch, x, y, w, h, hov ? Hover : edge);
                Fill(batch, x + b, y + b, w - 2 * b, h - 2 * b, fill);
            }
            float s = size > 0 ? size : u;
            TextFit(batch, font, label, x + w / 2, y + (h - s) / 2, s, hov ? Hover : text, w * 0.9f, 1);
            if (text == Bg) TextFit(batch, font, label, x + w / 2 + Math.Max(1, s * 0.05f), y + (h - s) / 2, s, hov ? Hover : text, w * 0.9f, 1);   // dark on accent: bold
            btns.Add(new AnyScreen.Btn(id, x / W, y / H, w / W, h / H));
        }
        // the mockup's cut-corner box (top right, bottom left): fill, and an edge of width bw when edge is given
        void CutBox(float x, float y, float w, float h, float n, ColorSRGB fill, ColorSRGB? edge, float bw)
        {
            n = Math.Min(n, Math.Min(w, h) * 0.45f);
            if (edge is { } ec && bw > 0)
            {
                Poly(batch, ec, new Vector2(x, y), new Vector2(x + w - n, y), new Vector2(x + w, y + n), new Vector2(x + w, y + h), new Vector2(x + n, y + h), new Vector2(x, y + h - n));
                x += bw; y += bw; w -= 2 * bw; h -= 2 * bw; n = Math.Max(0, n - bw * 0.6f);
            }
            Poly(batch, fill, new Vector2(x, y), new Vector2(x + w - n, y), new Vector2(x + w, y + n), new Vector2(x + w, y + h), new Vector2(x + n, y + h), new Vector2(x, y + h - n));
        }
        float BtnW(string label, float size = 0) => TextW(font, label, size > 0 ? size : u) + u * 1.4f;
        void Bar(float x, float y, float w, float h, double f, ColorSRGB col)
        {
            float fw = w * (float)Math.Clamp(f, 0, 1);
            if (sk.Decor == Decor.Belter && w > h * 4)
            {
                // the mockup's Belter bars: short dashes
                float dash = Math.Max(3, h * 1.7f), gap = Math.Max(1.5f, dash * 0.28f);
                for (float bx = 0; bx < w; bx += dash + gap)
                {
                    float dw = Math.Min(dash, w - bx);
                    Fill(batch, x + bx, y, dw, h, bx + dw <= fw + 0.5f ? col : Line);
                }
                return;
            }
            Fill(batch, x, y, w, h, Line);
            if (f > 0) Fill(batch, x, y, fw, h, col);
        }
        void Outline(float x, float y, float w, float h, ColorSRGB c, float e) { Fill(batch, x, y, w, e, c); Fill(batch, x, y + h - e, w, e, c); Fill(batch, x, y, e, h, c); Fill(batch, x + w - e, y, e, h, c); }
        // a tree line into a child row of the settings list - down from the row above, then across to the name at x
        void Elbow(float x, float y, float h, float s) { float e = Math.Max(1, s * 0.08f), x0 = x - s * 0.85f; Fill(batch, x0, y, e, h * 0.5f, Muted); Fill(batch, x0, y + h * 0.5f - e / 2, s * 0.6f, e, Muted); }
        void Plus(float cx, float cy, float s, ColorSRGB c) { Fill(batch, cx - s / 2, cy - s * 0.08f, s, s * 0.16f, c); Fill(batch, cx - s * 0.08f, cy - s / 2, s * 0.16f, s, c); }
        void Glyph(string kind, float x, float y, float s, ColorSRGB c)
        {
            Vector2 P(float a, float b) => new(x + a * s, y + b * s);
            switch (kind)
            {
                case "cargo":
                    Fill(batch, x, y + s * 0.12f, s, s * 0.22f, c); Fill(batch, x + s * 0.07f, y + s * 0.38f, s * 0.86f, s * 0.56f, c);
                    Fill(batch, x + s * 0.36f, y + s * 0.48f, s * 0.28f, s * 0.09f, Panel); break;
                case "prod":
                    Fill(batch, x, y + s * 0.45f, s, s * 0.55f, c); Fill(batch, x + s * 0.68f, y + s * 0.05f, s * 0.18f, s * 0.45f, c);
                    Poly(batch, c, P(0, 0.45f), P(0.33f, 0.22f), P(0.33f, 0.45f)); Poly(batch, c, P(0.33f, 0.45f), P(0.66f, 0.22f), P(0.66f, 0.45f)); break;
                case "count":
                    for (int k = 0; k < 4; k++) { float bh = s * (0.3f + 0.18f * k); Fill(batch, x + k * s * 0.26f, y + s - bh, s * 0.18f, bh, c); }
                    break;
                case "damage":
                    Poly(batch, c, P(0.5f, 0), P(1, 0.92f), P(0, 0.92f)); Fill(batch, x + s * 0.45f, y + s * 0.3f, s * 0.1f, s * 0.35f, Panel); Fill(batch, x + s * 0.45f, y + s * 0.72f, s * 0.1f, s * 0.1f, Panel); break;
                case "power":
                    Poly(batch, c, P(0.6f, 0), P(0.15f, 0.58f), P(0.48f, 0.58f), P(0.38f, 1), P(0.85f, 0.4f), P(0.52f, 0.4f)); break;
                case "controls":   // a toggle switch
                    Fill(batch, x, y + s * 0.3f, s, s * 0.4f, c); Fill(batch, x + s * 0.56f, y + s * 0.36f, s * 0.38f, s * 0.28f, Panel); break;
                case "ship":   // an arrowhead
                    Poly(batch, c, P(0.5f, 0), P(0.95f, 1), P(0.5f, 0.75f), P(0.05f, 1)); break;
                case "sensors":   // a radar sweep
                    Ring(batch, x + s / 2, y + s / 2, s * 0.45f, c, Math.Max(1.5f, s * 0.08f)); Ring(batch, x + s / 2, y + s / 2, s * 0.22f, c, Math.Max(1.5f, s * 0.08f));
                    Poly(batch, c, P(0.5f, 0.5f), P(0.95f, 0.3f), P(0.92f, 0.5f)); break;
                case "help":   // a speech bubble
                    Fill(batch, x, y + s * 0.08f, s, s * 0.62f, c); Poly(batch, c, P(0.2f, 0.68f), P(0.45f, 0.68f), P(0.15f, 0.95f));
                    Fill(batch, x + s * 0.2f, y + s * 0.3f, s * 0.12f, s * 0.12f, Panel); Fill(batch, x + s * 0.44f, y + s * 0.3f, s * 0.12f, s * 0.12f, Panel);
                    Fill(batch, x + s * 0.68f, y + s * 0.3f, s * 0.12f, s * 0.12f, Panel); break;
                case "discord":   // a game-pad face
                    Fill(batch, x + s * 0.08f, y + s * 0.2f, s * 0.84f, s * 0.6f, c); Poly(batch, c, P(0.08f, 0.8f), P(0.3f, 0.8f), P(0.12f, 0.95f)); Poly(batch, c, P(0.7f, 0.8f), P(0.92f, 0.8f), P(0.88f, 0.95f));
                    Fill(batch, x + s * 0.3f, y + s * 0.42f, s * 0.12f, s * 0.16f, Panel); Fill(batch, x + s * 0.58f, y + s * 0.42f, s * 0.12f, s * 0.16f, Panel); break;
                case "readme":   // a page with a folded corner and lines
                    Fill(batch, x + s * 0.15f, y, s * 0.5f, s, c); Fill(batch, x + s * 0.65f, y + s * 0.25f, s * 0.2f, s * 0.75f, c); Poly(batch, c, P(0.65f, 0), P(0.85f, 0.25f), P(0.65f, 0.25f));
                    for (int k = 0; k < 3; k++) Fill(batch, x + s * 0.28f, y + s * (0.42f + k * 0.17f), s * 0.44f, s * 0.07f, Panel);
                    break;
                case "steam":   // a wheel and a rod (a steam-engine piston)
                    Ring(batch, x + s * 0.64f, y + s * 0.36f, s * 0.2f, c, Math.Max(1.5f, s * 0.1f));
                    Ring(batch, x + s * 0.26f, y + s * 0.7f, s * 0.09f, c, Math.Max(1.5f, s * 0.12f));
                    Poly(batch, c, P(0.3f, 0.6f), P(0.6f, 0.44f), P(0.66f, 0.52f), P(0.36f, 0.74f)); break;
                case "web":   // a globe
                    Ring(batch, x + s / 2, y + s / 2, s * 0.44f, c, Math.Max(1.5f, s * 0.09f));
                    Fill(batch, x + s * 0.06f, y + s * 0.46f, s * 0.88f, s * 0.08f, c); Fill(batch, x + s * 0.46f, y + s * 0.06f, s * 0.08f, s * 0.88f, c);
                    Ring(batch, x + s / 2, y + s / 2, s * 0.2f, c, Math.Max(1.5f, s * 0.07f)); break;
                case "general":   // lines of text
                    for (int k = 0; k < 4; k++) Fill(batch, x, y + s * (0.08f + k * 0.25f), s * (k == 3 ? 0.6f : 1), s * 0.13f, c);
                    break;
                default:
                    Poly(batch, c, P(0.5f, 0), P(0.85f, 0.55f), P(0.75f, 0.85f), P(0.5f, 1), P(0.25f, 0.85f), P(0.15f, 0.55f)); break;
            }
        }
        ColorSRGB Mix(ColorSRGB c, float k) => new((int)(c.R * k + Panel.R * (1 - k)), (int)(c.G * k + Panel.G * (1 - k)), (int)(c.B * k + Panel.B * (1 - k)), 255);   // toward the panel
        ColorSRGB MixBg(ColorSRGB c, float k) => new((int)(c.R * k + Bg.R * (1 - k)), (int)(c.G * k + Bg.G * (1 - k)), (int)(c.B * k + Bg.B * (1 - k)), 255);   // toward the background
        // a value's warn-zone colour (null = no zones): 0 -> MAX: HIGH = top bad (60 / 85 %), LOW = bottom bad
        // (15 / 40 %); centred (- 0 +): HIGH = OUTER (far from zero) bad, LOW = MID (near zero) bad
        ColorSRGB? ZoneCol(InfoTile t, string key, double f, bool centred)
        {
            char z = t.ZoneOf(key);
            if (z == 'N') return null;
            double p = (centred ? Math.Abs(f) : f) * 100;
            // the safe zone keeps the value's own colour (theme or picked): only WARN and BAD colour it
            return z == 'H' ? (p >= 85 ? Bad : p >= 60 ? Warn : null) : (p < 15 ? Bad : p < 40 ? Warn : null);
        }
        // the INCLUDE chips, for the sub line: nothing when the whole system is read
        string IncludeLine(InfoTile t)
        {
            var on = new[] { (!t.Has("nosub"), "SUB"), (t.Has("dock"), "DOCKED"), (t.Has("mag"), "MAG") }.Where(f => f.Item1).Select(f => f.Item2).ToList();
            return on.Count == 0 ? "THIS GRID  ·  " : on.Count == 1 && on[0] == "SUB" ? "" : string.Join(" + ", on) + "  ·  ";   // this grid + sub grids = the default, no word
        }
        // shown on the widget: not hidden, and in SELECT mode ticked (summary rows always show)
        bool Shown(InfoTile t, string id) => !t.IsHidden(id) && (!t.Selecting || id == "" || InfoMachine.IsTotalId(id) || id == "all." || t.IsTicked(id));
        // ---- every value of a chart-able widget, each in its own LOOK ----
        // the values, totals first: what the widget's list used to draw, plus its totals that have no row
        string Plain(string label) => PlainNames.TryGetValue(label, out var pn) ? pn : label;
        List<WVal> ValuesOf(InfoTile t, InfoTileData d)
        {
            var rows = d.Machines ?? new();
            var chart = ChartValues(t.Kind, d);
            var hist = new Dictionary<string, string>();
            foreach (var cv in chart) hist.TryAdd(cv.Id, cv.Name);
            ColorSRGB ByLevel(int lv) => lv switch { 0 => Good, 1 => Warn, 2 => Bad, _ => Muted };
            var l = new List<WVal>();
            var labels = new Dictionary<string, int>();
            void Add(string id, string name, string reading, ColorSRGB col, double? frac, string? icon = null)
            {
                bool total = InfoMachine.IsTotalId(id) || id is "TOTAL" or "WORKING" or "INTEGRITY", h = hist.TryGetValue(id, out var hn);
                string label = h ? hn! : name.Trim().ToUpperInvariant();
                labels[label] = labels.TryGetValue(label, out var c) ? c + 1 : 1;   // two rows of one name: #2 (the gauges find values by it)
                if (labels[label] > 1) label = $"{label} #{labels[label]}";
                // two rows of one name keep "#2" as their key only - the screen shows the name
                string own = name.Trim().ToUpperInvariant();
                PlainNames[label] = label.StartsWith(own + " #") ? own : label;
                l.Add(new WVal(id, InfoTile.Key(id), name, label, reading, frac is >= 0 ? frac : null, col, icon, total, h));
            }
            foreach (var cv in chart.Where(c0 => c0.Id is "TOTAL" or "WORKING" or "INTEGRITY" && !t.IsHidden(c0.Id)))
                Add(cv.Id, cv.Name, "", cv.Id == "TOTAL" && cv.Val > 0.9 ? Warn : Accent, cv.Val);
            foreach (var r in rows)
            {
                if (t.Kind == "docked" ? t.IsHidden(r.Id) || t.IsHidden(r.Id.Count(ch => ch == '.') >= 2 ? r.Id[..r.Id.LastIndexOf('.')] : r.Id) : !Shown(t, r.Id)) continue;
                bool sum = r.IsTotal;
                switch (t.Kind)
                {
                    case "cargo":
                        Add(r.Id, r.Name.ToUpperInvariant(), t.Has("amt") && r.Detail != "" ? r.Detail : r.State, r.Level == 1 ? Warn : Good, t.Has("nobars") ? null : r.Progress);
                        break;
                    case "prod":
                        Add(r.Id, r.Name.ToUpperInvariant(), r.State, ByLevel(r.Level), r.Level == 0 ? r.Progress : null, r.ItemId);
                        break;
                    case "power": case "gas": case "damage":
                    {
                        bool bars = t.Kind == "damage" || !(t.Kind == "gas" && t.Has("nobars"));
                        Add(r.Id, r.Name.ToUpperInvariant(), t.Kind == "gas" && t.Has("amt") && r.Detail != "" ? r.Detail : r.State, sum ? Accent : ByLevel(r.Level),
                            bars ? r.Progress : null);   // a power user has no fill (-1); a generator at 0 output is still a gauge
                        break;
                    }
                    case "docked":
                        Add(r.Id, r.Name, r.State, ByLevel(r.Level), r.Progress >= 0 && r.Name.StartsWith("  ") ? r.Progress : null);
                        break;
                    default:   // batteries, power flow, take-off, gas production, flight, reserves, shortages, cargo mass
                        Add(r.Id, r.Name, r.State, ByLevel(r.Level), r.Progress >= 0 ? r.Progress : null, t.Kind == "short" ? r.ItemId : null);
                        break;
                }
            }
            return l;
        }
        // a value's LOOK: its own, else the widget's (a total or a value with a history takes the widget's GAUGE, NUMBER
        // or GRAPH; the other rows stay a list under them). Only what it can be: a gauge needs a fill, a graph a history.
        char StyleIn(InfoTile t, WVal v)
        {
            char wide = t.Has("graph") ? 'k' : t.Has("gauge") ? 'g' : t.Has("number") ? 'n' : 'r';
            char s = t.StyleOf(v.Key) ?? (v.Total || v.History ? wide : 'r');
            if (s == 'k' && !v.History) s = v.Frac != null ? 'g' : 'r';
            if (s == 'g' && v.Frac == null) s = 'n';
            return s;
        }
        // a graph's HEIGHT: its own, else the widget's (1 / 2 / 3, 4 = FULL)
        int TallOf(InfoTile t, WVal v) => t.GraphHeightOf(v.Key) ?? (t.Has("ghfull") ? 4 : GraphTall(t));
        int BandTall(InfoTile t, char style, List<WVal> vs) => style == 'k' ? TallOf(t, vs[0]) : 1;
        // totals first, then the rows; in each, the values of one LOOK share a band: graphs, gauges, numbers, then rows
        // (graphs of one HEIGHT share a band, so a row of graphs is one height)
        List<(char Style, List<WVal> Vals)> BandsOf(InfoTile t, List<WVal> vals)
        {
            var bands = new List<(char, List<WVal>)>();
            foreach (bool total in new[] { true, false })
                foreach (char style in "kgnr")
                {
                    foreach (var b in vals.Where(v => v.Total == total && StyleIn(t, v) == style).GroupBy(v => style == 'k' ? TallOf(t, v) : 0))
                        bands.Add((style, b.ToList()));
                }
            return bands;
        }
        // a band's height: PER ROW cells of its LOOK (rowH = a list row)
        float BandH(InfoTile t, char style, int n, float w, float tu, float rowH, int tall = 1)
        {
            int per = PerRow(t, n, style is 'g' or 'n'), lines = (n + per - 1) / per;
            return style switch
            {
                'g' => lines * GaugeCellH(GaugeR(w / per, tu), tu),
                'n' => lines * NumCellH(n, tu),
                'k' => lines * SparkCellH(tu, tall == 4 ? 1 : tall) + tu * 0.9f,
                _ => lines * rowH,
            };
        }
        float BandsH(InfoTile t, List<WVal> vals, float w, float tu, float rowH)
        {
            var bands = BandsOf(t, vals);
            return bands.Count == 0 ? rowH : bands.Sum(b => BandH(t, b.Style, b.Vals.Count, w, tu, rowH, BandTall(t, b.Style, b.Vals))) + (bands.Count - 1) * tu * 0.4f;
        }
        // whether widget i has a graph of HEIGHT FULL (that makes the widget the screen's height)
        bool HasFullGraph(int i) => i < info.Data.Count && info.Data[i] is { } dg && Charts(info.Tiles[i]) &&
                                    ValuesOf(info.Tiles[i], dg).Any(vv => StyleIn(info.Tiles[i], vv) == 'k' && TallOf(info.Tiles[i], vv) == 4);
        // rows a widget shows (for HEIGHT: AUTO) and the height they need at the widget's text size
        int RowsOf(int i)
        {
            var t = info.Tiles[i];
            var d = i < info.Data.Count ? info.Data[i] : null;
            if (d == null) return 0;
            return t.Kind == "count" ? d.Items.Count(it => !t.IsHidden(it.Id)) : (d.Machines ?? new()).Count(r => Shown(t, r.Id));
        }
        float NeedH(int i, float w)
        {
            var t = info.Tiles[i];
            float pad = u * 0.45f, head = pad * 0.6f + (t.Has("nohead") ? 0 : u * HeadK);
            var d = i < info.Data.Count ? info.Data[i] : null;
            if (d != null && Charts(t))
            {
                // its bands of values (POWER / TANKS in a list: the charge bar on top)
                float bar = WidgetKinds.HasFillBar(t.Kind) && !t.Has("gauge") && !t.Has("number") && !t.Has("graph") ? u * 0.5f : 0;
                return head + bar + BandsH(t, ValuesOf(t, d), w - 2 * pad, u, fpx * 1.7f) + pad * 0.6f;
            }
            if (d != null && WidgetKinds.IsButtons(t.Kind))
            {
                int n = Math.Max(1, (d.Machines ?? new()).Count(r => Shown(t, r.Id))), per = Math.Min(BtnPer(t), n), rowsN = (n + per - 1) / per;
                return head + rowsN * (u * BtnHOf(t) + g) + pad * 0.6f;
            }
            if (t.Kind == "clock") return head + NumPx(1, u) * 1.1f + fpx * 1.2f + pad * 0.6f;
            if (t.Kind == "mjob") return head + JobH(t, w - 2 * pad) + pad * 0.6f;
            if (t.Kind == "notice") return head + Math.Max(1, WrapText(NoteText(t), fpx, w - 2 * pad).Count) * fpx * 1.3f + pad * 0.6f;
            int rows = Math.Max(1, RowsOf(i));
            rows = (rows + PerRow(t, rows, false) - 1) / PerRow(t, rows, false);
            return head + rows * fpx * 1.7f + pad * 0.6f;
        }
        // ACTIVE RECIPE: LINE one row, CARD four, ICON a square (at most five rows tall)
        float JobH(InfoTile t, float w) => t.Has("jline") ? fpx * 1.7f : t.Has("jicon") ? Math.Min(w, fpx * 1.7f * 5) : fpx * 1.7f * 4;
        // NOTICE BOARD: the text in lines that fit maxW at px (words kept whole when they can be)
        List<string> WrapText(string text, float px, float maxW)
        {
            var lines = new List<string>(); string cur = "";
            foreach (var word in text.ToUpperInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                string next = cur == "" ? word : cur + " " + word;
                if (cur != "" && TextW(font, next, px) > maxW) { lines.Add(cur); cur = word; } else cur = next;
            }
            if (cur != "") lines.Add(cur);
            return lines;
        }
        double Quota(string id) => info.Quotas != null && info.Quotas.TryGetValue(id, out var q) ? q : 0;   // grid-wide

        // the footer: drawn again after the widgets, over any widget that runs past the bottom of the screen
        void DrawFoot()
        {
            if (!bare) Fill(batch, 0, fy, W, footH, Panel);
            if (!bare) Fill(batch, 0, fy, W, Math.Max(1, rule * 0.5f), Line);
            if (bare) { }
            else if (fb.Count > 0)
                foreach (var (x, row, bw, k) in placed)
                {
                    var b = fb[k];
                    Btn(b.Id, x, fy + g + row * (fbh + g), bw, fbh, b.Label, b.Col, b.On ? b.Col : Bg, b.On ? Bg : b.Label.StartsWith("<") || b.Label.StartsWith("MOVE") || b.Label.StartsWith("SIZE") || b.Label.StartsWith("WIDTH") || b.Label.StartsWith("HEIGHT") || b.Label.StartsWith("MODE") ? Txt : b.Col, fu);
                }
            else
            {
                string tips = v.Status != "" ? v.Status.ToUpperInvariant()
                    : AnyScreen.TypingKey == key ? "TYPE     BACKSPACE  DELETE     ENTER  SAVE     ESC  CLEAR     RIGHT CLICK  CANCEL"
                    : page.StartsWith("add") ? "CLICK A CATEGORY, THEN AN APP     RIGHT CLICK  BACK"
                    : setting >= 0 ? (info.Tiles[setting].Has("pick") ? "FIND BLOCKS  ·  CLICK ONE TO TICK IT" : WidgetKinds.IsButtons(info.Tiles[setting].Kind) ? "FIND BLOCKS  ·  ALL OR SELECT" : "FIND BLOCKS  ·  HOVER ONE TO HIDE IT")
                        + (isNew ? "     PLACE  PUT IT ON THE SCREEN" : "     DONE  SAVE") + "     RIGHT CLICK  BACK"
                    : info.Empty && info.Tiles.Count == 0 ? "CLICK  CHOOSE A LAYOUT"
                    : "RIGHT CLICK A WIDGET  MENU     WHEEL  SCROLL";
                TextFit(batch, font, tips, W / 2, fy + (footH - u * 0.65f) / 2, u * 0.65f, v.Status != "" ? Warn : Muted, W - 2 * m, 1);   // the mockup's 0.65
            }

        }

        // a widget's place: under whatever is already in its column(s) (col), or where the columns are lowest (col -1)
        (float X, float Y, int Col) Put(int wc, float ht, int col = -1)
        {
            int bc = 0; float by = float.MaxValue;
            for (int c = 0; c + wc <= cols; c++)
            {
                if (col >= 0 && c != Math.Clamp(col, 0, cols - wc)) continue;
                float yy = 0; for (int k = 0; k < wc; k++) yy = Math.Max(yy, colY[c + k]);
                if (yy < by - 0.5f) { by = yy; bc = c; }
            }
            for (int k = 0; k < wc; k++) colY[bc + k] = by + ht + g;
            return (ax + bc * (cw + g), by, bc);
        }
        // a widget's place on screen: null when off screen. Cut at the bottom it shows fewer rows; scrolled past at the
        // top it starts at the screen top with its title, skipping the rows above (Skip)
        (float Y, float H, int Skip)? OnScreen(float cy, float ch)
        {
            // drawn whole where it is: the widget area clips it, so a widget slides under the header and the footer
            if (Math.Min(cy + ch, sy + ah) <= Math.Max(cy, sy)) return null;
            return (ay + cy - sy, ch, 0);
        }
    }
}
