using Keen.VRage.Library.Mathematics;
using Keen.VRage.Render.Contracts;
using Keen.VRage.UI.Shared;

namespace SE2Touchscreen.Game;

/// <summary>
/// Proofs 23 + 25, client side: the dashboard of tiles ("Themed: Info", and the OS DASHBOARD app).
///
/// Responsive (proof 25), like a web page: text size comes from the screen's SMALLER side (so a rotated or tall screen
/// gets the same text as a wide one), the number of columns from its width (4 / 3 / 2 / 1), tile heights from fixed
/// cell rows, and when the tiles do not fit the body scrolls with the wheel. Long names are cut, never squashed.
///
/// Pages (AnyScreen.InfoPageOf): "" view (click a tile = fullscreen it), "zoom:i", "add" (tile kinds),
/// "layout" / "layout:i" (EDIT LAYOUT, arranging only; i = the selected tile, its controls in the footer), "zoom:i"
/// (a widget opened fullscreen), "set:i" (that widget's settings, full screen, reached from EDIT on the opened widget).
/// </summary>
internal static partial class Hooks
{
    /// <summary>Card 6: a value's key ("PUMP #2" when two rows share a name) -> the name the screen shows ("PUMP").</summary>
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
    /// <summary>Step 3: a reading split for SHOW - the number and the unit after it ("3.4 KW" -> 3.4, KW; "42%" -> 42, %;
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
    /// <summary>Card 4: how every LOOK shows a value - its number with a short unit ("3.4 KW", "45%"), and its % when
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
    /// <summary>Card 4: a power reading of 1000 or more steps up a unit (2450 KW -> 2.45 MW), every number of it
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
    // card 4: a chart-able widget's sub-line count and its empty text, as each kind's list wrote them
    private static string CountOf(InfoTile t, InfoTileData d, int rows) => t.Kind switch
    {
        "cargo" => $"{d.Fill * 100:0}% FULL  //  {rows} BLOCKS",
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
    /// <summary>Card 4: one value of a chart-able widget, whatever LOOK draws it. Id = its row id (or its name when it has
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
    {
        _cullY0 = _cullY1 = 0;   // no culling unless the widget area sets it
        var info = st.Info!;
        ColorSRGB Bg = Hex(sk.Bg), Panel = Hex(sk.Panel), Line = Hex(sk.Line), Txt = Hex(sk.Text), Muted = Hex(sk.Muted),
            Accent = Hex(sk.Accent), Good = Hex(sk.Good), Warn = Hex(sk.Warn), Bad = Hex(sk.Bad), Hover = Hex(sk.Good);

        // ---- responsive units: everything from the smaller side ----
        float S = Math.Min(W, H);
        float uiK = _uiScale > 0 ? _uiScale : 1;      // step 2: bigger on physically small screens
        float u = Math.Max(11f, S * 0.036f) * uiK;    // base text height
        float m = S * 0.02f, g = u * 0.35f;           // margin, gap
        float rowH = u * 1.9f;                        // a control row
        float rule = Math.Max(2, u * 0.12f);
        string page = bare ? "" : AnyScreen.InfoPageOf(key);   // step 3: a bare cockpit screen only shows its widgets
        int Sel(string prefix) => page.StartsWith(prefix) && int.TryParse(page[prefix.Length..], out int k) && k >= 0 && k < info.Tiles.Count ? k : -1;
        // proof 26: a widget opens when clicked ("zoom:i"); EDIT there opens its settings ("set:i"); EDIT LAYOUT only arranges
        int selected = Sel("layout:"), setting = Sel("set:") >= 0 ? Sel("set:") : Sel("new:"), opened = Sel("zoom:");
        bool isNew = page.StartsWith("new:");   // ADD APP: a new widget's settings - PLACE goes to the dashboard
        bool layoutMode = page == "layout" || page.StartsWith("layout:");

        bool embedded = y0 > 0;
        Fill(batch, 0, y0, W, H - y0, Bg);
        // the mockup's faint grid behind everything (Belter); also redrawn in a band that gets cleared again
        void GridIn(float ya, float yb)
        {
            if (sk.Decor != Decor.Belter || yb <= ya) return;
            var gl = new ColorSRGB(Line, 0.13f); float gs0 = u * 2, gw = Math.Max(1, u * 0.06f);
            for (float gx = gs0; gx < W; gx += gs0) Fill(batch, gx, ya, gw, yb - ya, gl);
            for (float gy = y0 + gs0; gy < yb; gy += gs0) if (gy + gw > ya) Fill(batch, 0, gy, W, gw, gl);
        }
        GridIn(y0, H);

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
        // card 6: a tree line into a child row of the settings list - down from the row above, then across to the name at x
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
                case "general":   // lines of text
                    for (int k = 0; k < 4; k++) Fill(batch, x, y + s * (0.08f + k * 0.25f), s * (k == 3 ? 0.6f : 1), s * 0.13f, c);
                    break;
                default:
                    Poly(batch, c, P(0.5f, 0), P(0.85f, 0.55f), P(0.75f, 0.85f), P(0.5f, 1), P(0.25f, 0.85f), P(0.15f, 0.55f)); break;
            }
        }
        ColorSRGB Mix(ColorSRGB c, float k) => new((int)(c.R * k + Panel.R * (1 - k)), (int)(c.G * k + Panel.G * (1 - k)), (int)(c.B * k + Panel.B * (1 - k)), 255);   // toward the panel
        ColorSRGB MixBg(ColorSRGB c, float k) => new((int)(c.R * k + Bg.R * (1 - k)), (int)(c.G * k + Bg.G * (1 - k)), (int)(c.B * k + Bg.B * (1 - k)), 255);   // toward the background
        // step 4: a value's warn-zone colour (null = no zones): 0 -> MAX: HIGH = top bad (60 / 85 %), LOW = bottom bad
        // (15 / 40 %); centred (- 0 +): HIGH = OUTER (far from zero) bad, LOW = MID (near zero) bad
        ColorSRGB? ZoneCol(InfoTile t, string key, double f, bool centred)
        {
            char z = t.ZoneOf(key);
            if (z == 'N') return null;
            double p = (centred ? Math.Abs(f) : f) * 100;
            // the safe zone keeps the value's own colour (theme or picked): only WARN and BAD colour it
            return z == 'H' ? (p >= 85 ? Bad : p >= 60 ? Warn : null) : (p < 15 ? Bad : p < 40 ? Warn : null);
        }
        // card 6: the INCLUDE chips, for the sub line: nothing when the whole system is read
        string IncludeLine(InfoTile t)
        {
            var on = new[] { (!t.Has("nosub"), "SUB"), (t.Has("dock"), "DOCKED"), (t.Has("mag"), "MAG") }.Where(f => f.Item1).Select(f => f.Item2).ToList();
            return on.Count == 0 ? "THIS GRID  ·  " : on.Count == 1 && on[0] == "SUB" ? "" : string.Join(" + ", on) + "  ·  ";   // this grid + sub grids = the default, no word
        }
        // shown on the widget: not hidden, and in SELECT mode ticked (summary rows always show)
        bool Shown(InfoTile t, string id) => !t.IsHidden(id) && (!t.Selecting || id == "" || id.StartsWith("sum:") || id == "all." || t.IsTicked(id));
        // ---- card 4 (Rikki 2026-12-14): every value of a chart-able widget, each in its own LOOK ----
        // the values, totals first: what the widget's list used to draw, plus its totals that have no row
        if (PlainNames.Count > 4000) PlainNames.Clear();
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
                bool total = id.StartsWith("sum:") || id is "TOTAL" or "WORKING" or "INTEGRITY", h = hist.TryGetValue(id, out var hn);
                string label = h ? hn! : name.Trim().ToUpperInvariant();
                labels[label] = labels.TryGetValue(label, out var c) ? c + 1 : 1;   // two rows of one name: #2 (the gauges find values by it)
                if (labels[label] > 1) label = $"{label} #{labels[label]}";
                // card 6 (Rikki): two rows of one name keep "#2" as their key only - the screen shows the name
                string own = name.Trim().ToUpperInvariant();
                PlainNames[label] = label.StartsWith(own + " #") ? own : label;
                l.Add(new WVal(id, InfoTile.Key(id), name, label, reading, frac is >= 0 ? frac : null, col, icon, total, h));
            }
            foreach (var cv in chart.Where(c0 => c0.Id is "TOTAL" or "WORKING" or "INTEGRITY" && !t.IsHidden(c0.Id)))
                Add(cv.Id, cv.Name, "", cv.Id == "TOTAL" && cv.Val > 0.9 ? Warn : Accent, cv.Val);
            foreach (var r in rows)
            {
                if (t.Kind == "docked" ? t.IsHidden(r.Id) || t.IsHidden(r.Id.Count(ch => ch == '.') >= 2 ? r.Id[..r.Id.LastIndexOf('.')] : r.Id) : !Shown(t, r.Id)) continue;
                bool sum = r.Id.StartsWith("sum:");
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
                            bars && (t.Kind != "power" || r.Progress > 0 || sum) ? r.Progress : null);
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
        // widget row text: the LCD's FONT SIZE setting (proof 26c)
        float fpx = _lcdFontPx > 0 ? Math.Clamp(_lcdFontPx, u * 0.6f, S * 0.15f) : u * 0.9f;
        // proof 26e: rows a widget shows (for HEIGHT: AUTO) and the height they need at the widget's text size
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
                // card 4: its bands of values (POWER / TANKS in a list: the charge bar on top)
                float bar = t.Kind is "power" or "gas" && !t.Has("gauge") && !t.Has("number") && !t.Has("graph") ? u * 0.5f : 0;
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
        double Quota(string id) => info.Quotas != null && info.Quotas.TryGetValue(id, out var q) ? q : 0;   // grid-wide (proof 26)

        // ---- header (embedded: an app bar under the OS header) ----
        float barY, barH;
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
            string title = setting >= 0 ? $"{InfoLabel(info.Tiles[setting].Kind)}  //  SETTINGS" : opened >= 0 ? InfoLabel(info.Tiles[opened].Kind)
                         : layoutMode ? (_infoTitle ?? "DASHBOARD") + "  //  ARRANGE" : "";   // the plain dashboard: no title
            // the plain dashboard has no title and no buttons: no app bar, the widgets start under the OS header
            if (title == "" && !info.Full && page == "") { barY = y0; barH = 0; }
            else TextFit(batch, font, title, m, barY + (barH - u) / 2, u, Accent, W * 0.45f);
        }
        if (info.Locked)
        {
            TextFit(batch, font, "ACCESS DENIED", W / 2, H * 0.38f, u * 2.5f, Bad, W - 2 * m, 1);
            TextFit(batch, font, "SORRY, YOUR BIOMETRICS ARE NOT RECOGNISED", W / 2, H * 0.52f, u * 1.1f, Txt, W - 2 * m, 1);
            return;
        }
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
            else if (opened >= 0) { BarBtn($"info:page:set:{opened}", "EDIT", false); BarBtn("info:back", "< BACK", false); }
            else if (layoutMode) BarBtn("info:layout", "DONE", true);
            else if (page == "" && info.Full && info.Tiles.Count > 0) { BarBtn("info:page:set:0", "EDIT", false); BarBtn("info:layout", "LAYOUT", false); }
            // (no EDIT LAYOUT: right click a widget for its size, look, place and REMOVE)
        }

        // ---- footer: tips, or (edit layout) the selected tile's controls ----
        var fb = new List<(string Id, string Label, ColorSRGB Col, bool On)>();   // Col: edge and text colour
        if (layoutMode)
        {
            if (selected >= 0)
            {
                var t = info.Tiles[selected];
                if (!info.Full)
                {
                    fb.Add(($"info:do:move:{selected}:-1", "< MOVE", Line, false));
                    fb.Add(($"info:do:move:{selected}:1", "MOVE >", Line, false));
                    fb.Add(($"info:do:size:{selected}", $"WIDTH {WidthLabel(t.W)}", Line, false));
                }
                fb.Add((AnyScreen.AskOf(key) == $"info:do:del:{selected}" ? $"info:do:del:{selected}" : $"ask:info:do:del:{selected}",
                        AnyScreen.AskOf(key) == $"info:do:del:{selected}" ? "CONFIRM REMOVE" : "REMOVE", Bad, false));
            }
            fb.Add(("|", "", Line, false));   // right-hand group
            fb.Add(("info:page:add:l", info.Full ? "CHANGE TILE" : "+ ADD TILE", Accent, false));
            fb.Add(("info:do:layout:" + (info.Full ? "widgets" : "full"), info.Full ? "MODE: FULLSCREEN" : "MODE: WIDGETS", Line, false));
            fb.Add((AnyScreen.AskOf(key) == "info:do:reset" ? "info:do:reset" : "ask:info:do:reset", AnyScreen.AskOf(key) == "info:do:reset" ? "CONFIRM CLEAR" : "CLEAR ALL", Bad, false));
        }
        float fu = u * 0.85f, fbh = rowH * 0.85f;
        // lay the footer buttons out in as many rows as they need
        var placed = new List<(float X, int Row, float W, int I)>();
        int frows = 1;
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
        float footH = bare ? 0 : fb.Count > 0 ? frows * (fbh + g) + g : u * 1.6f;
        float fy = H - footH;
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
                    : opened >= 0 ? "EDIT  WIDGET SETTINGS     WHEEL  SCROLL     RIGHT CLICK  BACK"
                    : info.Empty && info.Tiles.Count == 0 ? "CLICK  CHOOSE A LAYOUT"
                    : info.Full ? "EDIT  WIDGET SETTINGS     LAYOUT  CHANGE THE WIDGET OR MODE"
                    : "RIGHT CLICK A WIDGET  MENU     WHEEL  SCROLL";
                TextFit(batch, font, tips, W / 2, fy + (footH - u * 0.65f) / 2, u * 0.65f, v.Status != "" ? Warn : Muted, W - 2 * m, 1);   // the mockup's 0.65
            }

        }
        DrawFoot();
        float top = barY + barH + m * 0.6f, bottom = fy - m * 0.5f;
        float ax = m, aw = W - 2 * m, ay = top, ah = bottom - top;

        // ---- a widget's content (big = opened: larger text, rows highlight on hover, wheel scrolls) ----
        // skip: rows already scrolled past above the screen (the title stays on top)
        void DrawTile(int i, float x, float y, float w, float h, bool big, int skip = 0)
        {
            var t = info.Tiles[i];
            var d = i < info.Data.Count ? info.Data[i] : new InfoTileData(0, 0, new(), null, new());
            float tu = big ? u * 1.2f : u, pad = tu * 0.45f;
            if (sk.Decor == Decor.Belter)
            {
                // the mockup's cut corners: top right and bottom left
                float n = Math.Min(tu * 0.8f, Math.Min(w, h) * 0.3f);
                Poly(batch, Panel, new Vector2(x, y), new Vector2(x + w - n, y), new Vector2(x + w, y + n), new Vector2(x + w, y + h), new Vector2(x + n, y + h), new Vector2(x, y + h - n));
            }
            else Fill(batch, x, y, w, h, Panel);
            // step 3: on the dashboard each value (and the header) is its own target: right click it for its menu,
            // a left click still opens the widget. Hovered, it gets a faint patch behind it.
            bool vb = !big && !bare && !layoutMode && !info.Full;
            // panel colour 35% of the way to the line colour: shows on near-black themes (Belter), where a darker patch could not
            var hoverPatch = new ColorSRGB((int)(Panel.R + (Line.R - Panel.R) * 0.35f), (int)(Panel.G + (Line.G - Panel.G) * 0.35f), (int)(Panel.B + (Line.B - Panel.B) * 0.35f), 255);
            void Target(string vkey, float tx, float ty, float tw, float th)
            {
                if (!vb) return;
                string id = $"info:v:{i}:{vkey}";
                if (v.Hover == id) Fill(batch, tx, ty, tw, th, hoverPatch);   // a patch behind what you point at
                btns.Add(new AnyScreen.Btn(id, tx / W, ty / H, tw / W, th / H));
            }
            // the mockup's sub line: where from (SELECT: how many ticked), then the count, joined by  ·
            int nTicked = t.TickedIds.Count();
            bool noFind = !WidgetKinds.Of(t.Kind).Has(WidgetOption.FindBy);   // reads the whole ship: no filter line
            string where = t.Selecting ? $"{nTicked} SELECTED"
                : IncludeLine(t) + (t.Has("fgrid") ? "GRID" : t.Has("fr") ? "GROUP" : "BLOCK") + " \"" + (t.Search != "" ? t.Search.ToUpperInvariant() : "*") + "\"";
            string filt = noFind ? "" : t.Type != "" ? t.Type.ToUpperInvariant() + "  ·  " + where : where;
            bool noHead = t.Has("nohead");   // the mockup: no name = no header
            float cy = y + pad * 0.6f + (noHead ? 0 : tu * HeadK), ch = y + h - pad * 0.4f - cy, cw = w - 2 * pad, cx = x + pad;
            // row text = the LCD's FONT SIZE setting (opened: a little larger); step 1: PER ROW columns, filled row by row
            float fp = fpx;
            float rt = big ? fp * 1.2f : fp, rh = rt * 1.7f;   // row text, row height
            int pages = 1, pageNo = 0;
            // proof 26g: a widget is as tall as its rows (the dashboard scrolls); an opened widget scrolls its own rows
            void Rows(int n, Action<int, float, float, float> draw)
            {
                int cols = PerRow(t, n, false);
                float colW = (cw - (cols - 1) * pad * 1.5f) / cols;
                int perCol = Math.Max(1, (int)((ch + rh * 0.05f) / rh)), lines = (n + cols - 1) / cols;
                int start = big ? 0 : Math.Clamp(skip, 0, lines);   // in rows of the widget
                if (big)
                {
                    start = Math.Clamp(AnyScreen.ScrollOf(key), 0, Math.Max(0, lines - perCol));
                    AnyScreen.SetScroll(key, start);
                    if (lines > perCol)
                    {
                        float bx = x + w - pad * 0.5f, th = Math.Max(ch * perCol / lines, rh);
                        Fill(batch, bx, cy, pad * 0.3f, ch, Bg);
                        Fill(batch, bx, cy + (ch - th) * start / Math.Max(1, lines - perCol), pad * 0.3f, th, Line);
                    }
                }
                for (int k = start * cols; k < n && k / cols < start + perCol; k++)
                    draw(k, cx + k % cols * (colW + pad * 1.5f), cy + (k / cols - start) * rh, colW);
            }
            // one row: icon, name (cut), value on the right, optional thin bar; highlights on hover when opened
            void ItemRow(int k, float rx, float ry, float rw, string? icon, string name, string value, ColorSRGB vcol, double? bar = null, string id0 = "")
            {
                // step 3: SHOW parts, colour and name from the right-click menu (keyed by the row's id, else its name)
                string vk = InfoTile.Key(id0 != "" ? id0 : name.Trim());
                Target(vk, rx - pad * 0.3f, ry, rw + pad * 0.6f, rh * 0.94f);
                // card 6: on the widget the ship tree stays flat (Rikki: only the settings page steps in); ships and groups
                // in the accent colour
                var nameCol = IsParentRow(id0) ? Accent : Txt;
                name = TreeName(name).Name;
                if (t.ColorOf(vk) is { } vc) vcol = Hex(vc);
                if (t.NameOf(vk) is { } vn) name = vn;
                if (!t.Shows(vk, 'T')) name = "";
                bool centred = bar != null && t.Centred(vk, value);
                bool neg = value.TrimStart().StartsWith('-');
                if (bar is { } bf && ZoneCol(t, vk, neg ? -bf : bf, centred) is { } zc) vcol = zc;
                value = PresentLine(t, vk, value, bar);
                if (!t.Shows(vk, 'B')) bar = null;
                if (centred && bar is { } cb)
                {
                    // - 0 +: the bar grows from the middle, right = in / up, left = out / down
                    float bx0 = rx + (icon != null && Tuning.Current.ShowIcons ? rh : 0), bw0 = rw - (bx0 - rx), half = bw0 / 2, len = half * (float)Math.Clamp(cb, 0, 1);
                    float byy = ry + rh * 0.74f, bhh = rh * 0.12f;
                    Fill(batch, bx0, byy, bw0, bhh, Line);
                    Fill(batch, neg ? bx0 + half - len : bx0 + half, byy, len, bhh, vcol);
                    Fill(batch, bx0 + half - Math.Max(1, bhh * 0.3f), byy - bhh * 0.5f, Math.Max(2, bhh * 0.6f), bhh * 2, Txt);
                    bar = null;
                    float ixc = bx0 - rx, vwc = Math.Min(TextW(font, value, rt), rw * 0.45f), tyc = ry + (rh - rt) / 2 - rh * 0.12f;
                    if (icon != null && Tuning.Current.ShowIcons && IconOf(icon) is { } icc) Image(batch, icc, rx, ry + rh * 0.05f, rh * 0.85f, rh * 0.85f, name);
                    TextFit(batch, font, name, rx + ixc, tyc, rt, nameCol, rw - ixc - vwc - pad);
                    TextFit(batch, font, value, rx + rw, tyc, rt, vcol, vwc + 1, 2);
                    return;
                }
                if (big)
                {
                    string id = $"info:row:{i}:{k}";
                    if (v.Hover == id) Fill(batch, rx - pad * 0.3f, ry, rw + pad * 0.6f, rh * 0.94f, Line);
                    btns.Add(new AnyScreen.Btn(id, (rx - pad * 0.3f) / W, ry / H, (rw + pad * 0.6f) / W, rh * 0.94f / H));
                }
                float ix = 0;
                if (icon != null && Tuning.Current.ShowIcons && IconOf(icon) is { } ic) { Image(batch, ic, rx, ry + rh * 0.05f, rh * 0.85f, rh * 0.85f, name); ix = rh; }
                float vw = Math.Min(TextW(font, value, rt), rw * 0.45f);
                float ty = ry + (rh - rt) / 2 - (bar != null ? rh * 0.12f : 0);
                TextFit(batch, font, name, rx + ix, ty, rt, nameCol, rw - ix - vw - pad);
                TextFit(batch, font, value, rx + rw, ty, rt, vcol, vw + 1, 2);
                if (t.Shows(vk, 'L') && name.Trim() != "" && value != "")
                {
                    // the mockup's dotted leader from the name across to the value
                    float d0 = rx + ix + Math.Min(TextW(font, name, rt), rw - ix - vw - pad) + rt * 0.4f, d1 = rx + rw - vw - rt * 0.4f;
                    float ds = Math.Max(1.5f, rt * 0.12f);
                    for (float dx = d0; dx + ds <= d1; dx += ds * 2.6f) Fill(batch, dx, ty + rt * 0.78f, ds, ds, Line);
                }
                if (bar is { } f) Bar(rx + ix, ry + rh * 0.74f, rw - ix, rh * 0.12f, f, vcol);
            }
            // the product pop-up opens from here (ACTIVE RECIPE's big icon): a press target over the box. Not on a small
            // cockpit widget screen (bare): the pop-up is drawn only on a full dashboard
            void PopTarget(float bx, float by, float bw, float bh)
            {
                if (layoutMode || bare) return;
                string id = "info:pop:open:" + i;
                if (v.Hover == id) Outline(bx, by, bw, bh, Hover, rule);
                btns.Add(new AnyScreen.Btn(id, bx / W, by / H, bw / W, bh / H));
            }
            // PRODUCT PICKER, LAYOUT CHOOSE: one button showing what the machine makes now; a press opens the product pop-up
            void ChooseButton(InfoMachine? cur)
            {
                string id = "info:pop:open:" + i, nm = (cur?.Name ?? "CHOOSE PRODUCT").ToUpperInvariant();
                bool hov = v.Hover == id && !layoutMode && !bare, icon = cur?.ItemId != null && Tuning.Current.ShowIcons;
                float bh = Math.Min(ch, tu * 3.2f), isz = bh * 0.84f, ix = cx + bh * 0.08f;
                Fill(batch, cx, cy, cw, bh, hov ? Line : Panel);
                if (icon) BigIcon(cur!.ItemId!, ix, cy + (bh - isz) / 2, isz, nm);
                float tx = icon ? ix + isz + tu * 0.5f : cx + tu * 0.5f, tw = cx + cw - tx - tu * 0.5f;
                TextFit(batch, font, nm, tx, cy + bh * 0.18f, tu * 1.1f, hov ? Hover : Txt, tw);
                string sub = cur?.State is { Length: > 0 } st ? st + "  ·  CLICK TO CHANGE" : "CLICK TO CHOOSE";
                TextFit(batch, font, sub, tx, cy + bh * 0.18f + tu * 1.4f, tu * 0.75f, Muted, tw);
                if (!layoutMode && !bare) btns.Add(new AnyScreen.Btn(id, cx / W, cy / H, cw / W, bh / H));
            }
            // a big item icon: game icons carry a wide empty border, so it is drawn larger and cut to its box (Rikki: zoom)
            void BigIcon(string itemId, float bx, float by, float bs, string what)
            {
                if (IconOf(itemId) is not { } ic) return;
                float z = bs * 1.45f;
                batch.ScissorPush(new BoundingBox2I(new Vector2I((int)MathF.Floor(bx + _ox), (int)MathF.Floor(by + _oy)), new Vector2I((int)MathF.Ceiling(bx + bs + _ox), (int)MathF.Ceiling(by + bs + _oy))));
                Image(batch, ic, bx + (bs - z) / 2, by + (bs - z) / 2, z, z, what);
                batch.ScissorPop();
            }
            // ACTIVE RECIPE (Rikki 2026-12-15): what the machine makes, readable at a glance. LAYOUT: LINE (one row), CARD
            // (big icon, name, thick bar, % and time left, why it is stuck, what comes next) or ICON (the icon fills the
            // widget, progress as a ring round it); SHOW turns each part off and on (JobParts)
            void JobView(InfoMachine job, List<InfoMachine> next, string queued)
            {
                bool On(string flag) => JobShows(t, flag);
                var col = job.Level switch { 0 => Good, 1 => Warn, 2 => Bad, _ => Muted };
                bool making = job.Level == 0;
                string name = On("notxt") ? job.Name.ToUpperInvariant() : "";
                string? icon = On("noicon") && Tuning.Current.ShowIcons ? job.ItemId : null;
                // the bar shows whenever there is a job, stuck or not (Rikki: a waiting job still has its bar); off / idle: none
                double? bar = On("nobar") && job.ItemId != null && job.Level != 3 ? job.Progress : null;
                string pct = bar != null && On("nopct") ? $"{job.Progress * 100:0}%" : "";
                string time = making && On("notime") && job.Product is { Length: > 0 } tl ? tl + " LEFT" : "";
                string status = On("nostat") && !making ? job.State : "";
                string howMany = On("jcount") && queued != "" ? queued + " QUEUED" : "";
                string reading = string.Join("  ·  ", new[] { pct, time, howMany }.Where(part => part != ""));
                if (t.Has("jline"))
                {
                    ItemRow(0, cx, cy, cw, icon, name, status != "" ? status : reading, col, bar, "job");
                    return;
                }
                if (t.Has("jicon"))
                {
                    // the icon in a ring: the ring fills clockwise from the top as the job runs
                    float s = Math.Min(cw, Math.Max(JobH(t, cw), ch)), gx = cx + cw / 2, gy = cy + Math.Max(JobH(t, cw), ch) / 2, r1 = s * 0.48f, r0 = r1 * 0.88f;
                    if (bar is { } f)
                    {
                        Arc(gx, gy, r0, r1, 0, MathF.Tau, Line);
                        Arc(gx, gy, r0, r1, -MathF.PI / 2, -MathF.PI / 2 + MathF.Tau * (float)Math.Clamp(f, 0, 1), col);
                    }
                    // item icons carry a wide clear margin: draw them big inside the ring (Rikki: still tiny at 1.2)
                    float isz = r0 * 1.75f;   // the box may reach past the ring: an icon's corners are empty
                    if (icon != null) BigIcon(icon, gx - isz / 2, gy - isz * 0.56f, isz, name);
                    PopTarget(gx - r1, gy - r1, 2 * r1, 2 * r1);
                    string big = status != "" ? status : pct;
                    if (big != "") TextFit(batch, font, big, gx, gy + r0 * 0.72f, s * 0.09f, col, r0 * 1.6f, 1);
                    return;
                }
                // CARD: the icon on the left, the rest beside it; on a screen that gives it more room (a machine's own
                // screen) everything grows with it
                float jh = Math.Max(JobH(t, cw), ch), isz2 = icon != null ? Math.Min(jh, cw * 0.32f) : 0, fs = fp * Math.Clamp(jh / JobH(t, cw), 1, 3);
                if (icon != null) { BigIcon(icon, cx, cy + (jh - isz2) / 2, isz2, name); PopTarget(cx, cy + (jh - isz2) / 2, isz2, isz2); }
                float tx = cx + (isz2 > 0 ? isz2 + pad : 0), tw = cw - (tx - cx), ty = cy;
                if (name != "") { TextFit(batch, font, name, tx, ty, fs * 1.35f, Txt, tw); ty += fs * 1.35f * 1.25f; }
                if (status != "") { TextFit(batch, font, status, tx, ty, fs * 1.2f, col, tw); ty += fs * 1.2f * 1.3f; }
                if (bar is { } bf) { Bar(tx, ty + fs * 0.1f, tw, fs * 0.55f, bf, col); ty += fs * 1.0f; }
                if (reading != "") { TextFit(batch, font, reading, tx, ty, fs, making ? col : Muted, tw); ty += fs * 1.3f; }
                if (On("nonext") && next.Count > 0 && ty + fs * 1.2f <= cy + jh + 0.5f)
                {
                    // what comes next: small icons with how many, along the bottom
                    float nh = Math.Min(fs * 1.2f, cy + jh - ty), nx = tx;
                    TextFit(batch, font, "NEXT", nx, ty + (nh - fs * 0.7f) / 2, fs * 0.7f, Muted, tw);
                    nx += TextW(font, "NEXT", fs * 0.7f) + pad * 0.6f;
                    foreach (var n in next)
                    {
                        if (nx + nh > tx + tw) break;
                        if (n.ItemId != null && Tuning.Current.ShowIcons && IconOf(n.ItemId) is { } nic) { Image(batch, nic, nx, ty, nh, nh, n.Name); nx += nh * 1.05f; }
                        else { TextFit(batch, font, n.Name.ToUpperInvariant(), nx, ty + (nh - fs * 0.7f) / 2, fs * 0.7f, Txt, tx + tw - nx); nx += TextW(font, n.Name, fs * 0.7f) + pad * 0.3f; }
                        TextFit(batch, font, n.State, nx, ty + (nh - fs * 0.7f) / 2, fs * 0.7f, Muted, tx + tw - nx);
                        nx += TextW(font, n.State, fs * 0.7f) + pad;
                    }
                }
            }
            // card 4: one band of values - PER ROW gauges, numbers or graphs, or list rows
            void DrawBand(char style, List<WVal> vs, float by, float bh, bool stretch)
            {
                if (style == 'r')
                {
                    int cols = PerRow(t, vs.Count, false);
                    float colW = (cw - (cols - 1) * pad * 1.5f) / cols;
                    for (int k = 0; k < vs.Count; k++)
                        ItemRow(k, cx + k % cols * (colW + pad * 1.5f), by + k / cols * rh, colW, vs[k].Icon, vs[k].Name, vs[k].Reading, vs[k].Col, vs[k].Frac, vs[k].Id);
                    return;
                }
                // the gauges, numbers and graphs find a value by its label (its history's name)
                var byLabel = vs.ToDictionary(vv => vv.Label);
                var vals = vs.Select(vv => (vv.Label, (float)(vv.Frac ?? 0))).ToList();
                string KeyOf(string label) => byLabel[label].Key;
                string StateOf(string label) => byLabel[label].Reading;
                ColorSRGB[] pal = { Accent, Good, Warn, Bad, Txt };
                ColorSRGB ColOf(int k, string label, float val) => t.ColorOf(KeyOf(label)) is { } own ? Hex(own) : t.Kind switch
                {
                    "power" => label == "USING" ? (val > 0.9f ? Bad : Warn) : label == "GENERATING" ? Good : val < 0.15f ? Warn : Accent,
                    "cargo" => val > 0.9f ? Warn : Accent,
                    _ => val < 0.15f ? Warn : pal[k % pal.Length],
                };
                if (style == 'k') DrawGraph(cx, by, cw, bh, tu, d.Series ?? new(), vals, ColOf, RangeLabel(t), PerRow(t, vs.Count, false), t, KeyOf, StateOf, Target, stretch, BandTall(t, style, vs));
                else if (style == 'g') DrawGauges(cx, by, cw, bh, tu, vals, ColOf, PerRow(t, vs.Count, true), t, KeyOf, StateOf, Target, false);
                else DrawNumbers(cx, by, cw, bh, tu, vals, PerRow(t, vs.Count, true), t, KeyOf, StateOf, Target, false);
            }
            string count;
            if (Charts(t))
            {
                // card 4: every value in its own LOOK - the totals, then the rows; values of one LOOK share a band
                var all = ValuesOf(t, d);
                count = CountOf(t, d, all.Count(vv => !vv.Total));
                bool listLook = !t.Has("gauge") && !t.Has("number") && !t.Has("graph");
                if (listLook && t.Kind is "power" or "gas") { Bar(cx, cy - tu * 0.15f, cw, tu * 0.3f, d.Fill, d.Fill < 0.15 ? Warn : Accent); cy += tu * 0.5f; ch -= tu * 0.5f; }
                if (all.Count == 0) TextFit(batch, font, NothingText(t, d), cx, cy, tu * 0.8f, t.Kind == "damage" ? Good : Muted, cw);
                // graphs of HEIGHT FULL share what the other bands leave of the widget
                var bands = BandsOf(t, all);
                bool Full((char Style, List<WVal> Vals) b) => b.Style == 'k' && BandTall(t, b.Style, b.Vals) == 4;
                int graphs = bands.Count(Full);
                float fixedH = bands.Where(b => !Full(b)).Sum(b => BandH(t, b.Style, b.Vals.Count, cw, tu, rh, BandTall(t, b.Style, b.Vals))) + (bands.Count - 1) * tu * 0.4f;
                float by = cy;
                foreach (var (style, vs) in bands)
                {
                    float bh = BandH(t, style, vs.Count, cw, tu, rh, BandTall(t, style, vs));
                    bool stretch = Full((style, vs));
                    if (stretch) bh = Math.Max(bh, (ch - fixedH) / graphs);
                    DrawBand(style, vs, by, bh, stretch);
                    by += bh + tu * 0.4f;
                }
            }
            else switch (t.Kind)
            {
                case "switch": case "door": case "conn": case "battmode": case "tankmode": case "light": case "mpower": case "mmode": case "msrc": case "mpick": case "mqueue":
                {
                    // C1: one button per block - first state (ON / OPEN / LOCKED / AUTO) in full colour, the others dimmed;
                    // a click acts on the block, a right click opens its menu (colour, name, hide)
                    var rows = (d.Machines ?? new()).Where(r => Shown(t, r.Id) && r.Id != "cur").ToList();   // "cur": PRODUCT PICKER's CHOOSE button
                    if (t.Kind == "mpick" && t.Has("pchoose")) { count = d.Summary; ChooseButton(d.Machines?.FirstOrDefault(r => r.Id == "cur")); break; }
                    count = WidgetKinds.IsThisBlock(t.Kind) ? d.Summary : $"{rows.Count} {(rows.Any(r => r.Id.StartsWith("grp.")) ? "GROUPS" : "ITEMS")}";
                    if (rows.Count == 0) { TextFit(batch, font, "NO BLOCKS MATCH", cx, cy, tu * 0.8f, Muted, cw); break; }
                    int per = Math.Min(BtnPer(t), rows.Count);
                    bool bList = t.Has("blist"), bComp = t.Has("bcomp");
                    float bgap = g, bw0 = (cw - (per - 1) * bgap) / per, bh0 = tu * BtnHOf(t);
                    for (int k = 0; k < rows.Count; k++)
                    {
                        float bx = cx + (k % per) * (bw0 + bgap), by = cy + (k / per) * (bh0 + bgap);
                        if (by + bh0 > cy + ch + 0.5f) break;   // cut off at the bottom (the dashboard scrolls)
                        var r = rows[k];
                        // ASK FIRST (POWER SWITCH): the first press arms the button (CONFIRM?), the second acts
                        string vk = InfoTile.Key(r.Id), pid = $"info:do:press:{i}:{r.Id}";
                        bool askFirst = t.Kind == "switch" && t.Has("ask"), armed = askFirst && AnyScreen.AskOf(key) == pid;
                        string id = askFirst && !armed ? "ask:" + pid : pid, sTxt = armed ? "CONFIRM?" : r.State;
                        bool dead = ControlDead(t.Kind, r.Level), hov = v.Hover == id && !dead, first = r.Level == 0;
                        // the mockup's KIND colours: ON / OPEN / LOCKED / AUTO = the theme's on, OFF / CLOSED / UNLOCKED = its off,
                        // RECHARGE / FILL blue, DISCHARGE / EMPTY / READY / moving doors amber. An own colour: full in the first
                        // state, mixed 45% / 28% toward the background in the others. Can't be pressed: 75%.
                        ColorSRGB On = Hex(sk.BtnOn), Off = Hex(sk.BtnOff), Amber = Hex(0x8a6510), Blue = Hex(0x1f5f8a);
                        var fillC = t.ColorOf(vk) is { } oc ? (first ? Hex(oc) : MixBg(Hex(oc), r.Level == 1 ? 0.45f : 0.28f))
                            : r.Level == 0 ? On : t.Kind switch
                            {
                                "mpick" or "mqueue" or "msrc" when r.Level == 3 => Panel,   // not chosen: a plain button
                                "conn" => r.Level == 1 ? Amber : Off,
                                "battmode" or "tankmode" => r.Level == 1 ? Blue : Amber,
                                _ => r.Level == 1 ? Off : Amber,
                            };
                        if (dead) fillC = MixBg(fillC, 0.75f);
                        if (hov) fillC = new ColorSRGB((int)(fillC.R * 0.78f), (int)(fillC.G * 0.78f), (int)(fillC.B * 0.78f), 255);
                        if (sk.Decor == Decor.Belter)
                        {
                            float n2 = Math.Min(bh0 * 0.25f, tu * 0.6f);
                            Poly(batch, fillC, new Vector2(bx, by), new Vector2(bx + bw0 - n2, by), new Vector2(bx + bw0, by + n2), new Vector2(bx + bw0, by + bh0), new Vector2(bx + n2, by + bh0), new Vector2(bx, by + bh0 - n2));
                        }
                        else Fill(batch, bx, by, bw0, bh0, fillC);
                        if (hov)
                        {
                            float ow = Math.Max(1.5f, tu * 0.09f), n3 = sk.Decor == Decor.Belter ? Math.Min(bh0 * 0.25f, tu * 0.6f) : 0;
                            void Seg2(Vector2 p0, Vector2 p1) { var dv = Vector2.Normalize(p1 - p0); var nn = new Vector2(-dv.Y, dv.X) * ow; Poly(batch, Hover, p0, p1, p1 + nn, p0 + nn); }
                            var c0 = new Vector2(bx, by); var c1 = new Vector2(bx + bw0 - n3, by); var c2 = new Vector2(bx + bw0, by + n3);
                            var c3 = new Vector2(bx + bw0, by + bh0); var c4 = new Vector2(bx + n3, by + bh0); var c5 = new Vector2(bx, by + bh0 - n3);
                            Seg2(c0, c1); if (n3 > 0) Seg2(c1, c2); Seg2(c2, c3); Seg2(c3, c4); if (n3 > 0) Seg2(c4, c5); Seg2(c5, c0);
                        }
                        var btc = hov ? Hover : Txt;
                        string nm = (t.NameOf(vk) ?? r.Name).ToUpperInvariant();
                        float bp = tu * 0.5f, bold = Math.Max(1, tu * 0.05f);
                        if (t.Kind is "mpick" or "mqueue" or "msrc")
                        {
                            // THIS BLOCK product / source buttons: item icon, name, and the state (x3, ASSIGNED, IN USE) on the right
                            float ioff = 0;
                            if (r.ItemId != null && Tuning.Current.ShowIcons && IconOf(r.ItemId) is { } bic)
                            {
                                float isz = bh0 * 0.84f;
                                Image(batch, bic, bx + bp * 0.4f, by + (bh0 - isz) / 2, isz, isz, r.Name);
                                ioff = isz;
                            }
                            float tp2 = Math.Min(tu * 0.85f, bh0 * 0.55f), sw = sTxt != "" ? TextW(font, sTxt, tp2) + bp : 0;
                            TextFit(batch, font, nm, bx + bp + ioff, by + (bh0 - tp2) / 2, tp2, btc, bw0 - 2 * bp - ioff - sw);
                            if (sTxt != "")
                            {
                                TextFit(batch, font, sTxt, bx + bw0 - bp, by + (bh0 - tp2) / 2, tp2, btc, sw, 2);
                                TextFit(batch, font, sTxt, bx + bw0 - bp + bold, by + (bh0 - tp2) / 2, tp2, btc, sw, 2);
                            }
                        }
                        else if (bComp) TextFit(batch, font, nm, bx + bw0 / 2, by + (bh0 - tu * 0.8f) / 2, tu * 0.8f, btc, bw0 - 2 * bp, 1);
                        else if (bList)
                        {
                            float sw = TextW(font, sTxt, tu * 0.85f);
                            TextFit(batch, font, nm, bx + bp, by + (bh0 - tu * 0.85f) / 2, tu * 0.85f, btc, bw0 - 3 * bp - sw);
                            TextFit(batch, font, sTxt, bx + bw0 - bp, by + (bh0 - tu * 0.85f) / 2, tu * 0.85f, btc, sw + 1, 2);
                            TextFit(batch, font, sTxt, bx + bw0 - bp + bold, by + (bh0 - tu * 0.85f) / 2, tu * 0.85f, btc, sw + 1, 2);
                        }
                        else
                        {
                            // TILES: the name small, the state big and bold under it, both from the left
                            float ny = by + (bh0 - tu * 2.05f) / 2;
                            TextFit(batch, font, nm, bx + bp, ny, tu * 0.75f, btc, bw0 - 2 * bp);
                            TextFit(batch, font, sTxt, bx + bp, ny + tu * 0.9f, tu * 1.15f, btc, bw0 - 2 * bp);
                            TextFit(batch, font, sTxt, bx + bp + bold, ny + tu * 0.9f, tu * 1.15f, btc, bw0 - 2 * bp);
                        }
                        if (!layoutMode) btns.Add(new AnyScreen.Btn(id, bx / W, by / H, bw0 / W, bh0 / H));   // a cockpit's small screens press too
                    }
                    break;
                }
                case "monitor": case "alerts": case "queue":
                {
                    // BLOCK MONITOR, ALERTS, PRODUCTION QUEUE: one row each
                    var rows = (d.Machines ?? new()).Where(r => Shown(t, r.Id)).ToList();
                    count = t.Kind != "monitor" && d.Summary != "" ? d.Summary : $"{rows.Count} ITEMS";
                    if (rows.Count == 0) TextFit(batch, font, t.Kind == "queue" ? "NO MACHINES MATCH" : t.Has("pick") ? "TICK BLOCKS IN ITS SETTINGS" : "NO BLOCKS MATCH", cx, cy, tu * 0.8f, Muted, cw);
                    Rows(rows.Count, (k, rx, ry, rw) => ItemRow(k, rx, ry, rw, t.Kind == "queue" ? rows[k].ItemId : null, rows[k].Name, rows[k].State,
                        rows[k].Level switch { 0 => Good, 1 => Warn, 2 => Bad, _ => Muted }, rows[k].Progress >= 0 ? rows[k].Progress : null, rows[k].Id));
                    break;
                }
                case "finder":
                {
                    // C2 ITEM FINDER: the item (icon, name), where it is and how many
                    var rows = (d.Machines ?? new()).Where(r => !t.IsHidden(r.Id)).ToList();
                    count = d.Summary != "" ? d.Summary : $"{rows.Count} PLACES";
                    if (rows.Count == 0) TextFit(batch, font, "NOT FOUND", cx, cy, tu * 0.8f, Muted, cw);
                    Rows(rows.Count, (k, rx, ry, rw) => ItemRow(k, rx, ry, rw, rows[k].ItemId, rows[k].Name.ToUpperInvariant(), rows[k].State.ToUpperInvariant() + "  " + rows[k].Detail, Good, null, rows[k].Id));
                    break;
                }
                case "clock":
                {
                    // C2 CLOCK: the time big, STATION TIME under it
                    var r = (d.Machines ?? new()).FirstOrDefault();
                    count = t.Has("h12") ? "12 H" : "24 H";
                    float bp = NumPx(1, tu);
                    Target("time", cx, cy, cw, bp * 1.1f + fp * 1.1f);
                    TextFit(batch, font, r?.State ?? "--:--", cx, cy, bp, t.ColorOf("time") is { } tc ? Hex(tc) : Txt, cw);
                    TextFit(batch, font, "STATION TIME", cx, cy + bp * 1.1f, fp * 0.8f, Muted, cw);
                    break;
                }
                case "notice":
                {
                    // C2 NOTICE BOARD: the text you wrote, wrapped
                    count = "";
                    var lines = WrapText(NoteText(t), fp, cw);
                    if (lines.Count == 0) TextFit(batch, font, "NOTHING WRITTEN YET", cx, cy, fp, Muted, cw);
                    for (int k = 0; k < lines.Count; k++) TextFit(batch, font, lines[k], cx, cy + k * fp * 1.3f, fp, Txt, cw);
                    break;
                }
                case "mjob":
                {
                    var ms = d.Machines ?? new();
                    if (ms.FirstOrDefault(r => r.Id == "job") is not { } job) { count = ""; TextFit(batch, font, ms.FirstOrDefault()?.Name ?? "NO JOB", cx, cy, tu * 0.8f, Muted, cw); break; }
                    count = job.State;
                    JobView(job, ms.Where(r => r.Id.StartsWith("next.")).ToList(), ms.FirstOrDefault(r => r.Id == "count")?.State ?? "");
                    break;
                }
                case "mneeds":
                {
                    // THIS MACHINE: its job / its inputs - recipe icon, name, status
                    var ms = (d.Machines ?? new()).Where(r => Shown(t, r.Id)).ToList();
                    count = $"{ms.Count(mm => mm.Level == 0)} WORKING";
                    if (ms.Count == 0) TextFit(batch, font, "NO MACHINES MATCH", cx, cy, tu * 0.8f, Muted, cw);
                    Rows(ms.Count, (k, rx, ry, rw) =>
                    {
                        var mm = ms[k];
                        var col = mm.Level switch { 0 => Good, 1 => Warn, 2 => Bad, _ => Muted };
                        ItemRow(k, rx, ry, rw, mm.ItemId, mm.Name.ToUpperInvariant(), mm.State, col, mm.Level == 0 ? mm.Progress : null, mm.Id);
                    });
                    break;
                }
                default:
                {
                    // ITEM COUNT: every item not hidden here, grouped by category (server order); short of the grid quota in red
                    var shown = d.Items.Where(it => !t.IsHidden(it.Id)).ToList();
                    count = $"{shown.Count} ITEMS";
                    if (shown.Count == 0) TextFit(batch, font, d.Items.Count == 0 ? "NO ITEMS IN THESE BLOCKS" : "EVERY ITEM IS HIDDEN", cx, cy, tu * 0.8f, Muted, cw);
                    Rows(shown.Count, (k, rx, ry, rw) =>
                    {
                        var it = shown[k];
                        double q = Quota(it.Id);
                        bool shortOf = q > 0 && it.Amount < q;
                        bool sq = t.Has("quota") && q > 0, sp = t.Has("pct") && q > 0;
                        string pc = q > 0 ? $"{it.Amount / q * 100:0}%" : "";
                        string amt = sp && sq ? $"{pc} OF {Amount(q)}" : sp ? pc : sq ? $"{Amount(it.Amount)} / {Amount(q)}" : Amount(it.Amount);
                        ItemRow(k, rx, ry, rw, it.Id, it.Name.ToUpperInvariant(), amt, shortOf ? Bad : Good, t.Has("bar") && q > 0 ? it.Amount / q : null, it.Id);
                    });
                    break;
                }
            }
            // title last, so it can say how many rows did not fit
            // the mockup's head: TITLE ......... PWR-01, a rule with an accent start, then the sub line (filter / count)
            if (noHead) return;
            float hy = y + pad * 0.6f;
            string code = WidgetKinds.CodeOf(t.Kind) + "-" + (i + 1).ToString("00");   // the home category's code (WidgetKinds.cs)
            float codeW = Math.Min(TextW(font, code, tu * 0.55f), w * 0.3f);
            Target("*title", x + pad * 0.5f, hy - pad * 0.3f, w - 2.5f * pad - codeW, tu * 1.2f);
            TextFit(batch, font, (t.Title != "" ? t.Title : InfoLabel(t.Kind)).ToUpperInvariant(), x + pad, hy, tu, t.ColorOf("*title") is { } hc ? Hex(hc) : Accent, w - 3 * pad - codeW);
            TextFit(batch, font, code, x + w - pad, hy + tu * 0.35f, tu * 0.55f, Muted, codeW + 1, 2);
            float ry0 = hy + tu * 1.15f, rth = Math.Max(1, tu * 0.06f);
            Fill(batch, x + pad, ry0, w - 2 * pad, rth, Line);
            Fill(batch, x + pad, ry0, (w - 2 * pad) * 0.24f, rth, Accent);
            string sub = string.Join("  ·  ", new[] { filt, count, pages > 1 ? $"{pageNo + 1}/{pages}" : "" }.Where(z => z != ""));
            TextFit(batch, font, sub, x + pad, ry0 + tu * 0.3f, tu * 0.6f, Muted, w - 2 * pad);
        }

        // ---- proof 31: gauges (segmented 240-degree arcs) and graphs (last 15 minutes) ----
        void Seg(float gx, float gy, float r0, float r1, float a0, float a1, ColorSRGB c)
        {
            Poly(batch, c, new Vector2(gx + r0 * MathF.Cos(a0), gy + r0 * MathF.Sin(a0)), new Vector2(gx + r1 * MathF.Cos(a0), gy + r1 * MathF.Sin(a0)),
                           new Vector2(gx + r1 * MathF.Cos(a1), gy + r1 * MathF.Sin(a1)), new Vector2(gx + r0 * MathF.Cos(a1), gy + r0 * MathF.Sin(a1)));
        }
        // a smooth band of a ring from angle a0 to a1 (one polygon, a point every 2 degrees)
        void Arc(float gx, float gy, float r0, float r1, float a0, float a1, ColorSRGB c)
        {
            if (a1 - a0 < 0.001f) return;
            int n = Math.Clamp((int)MathF.Ceiling((a1 - a0) / (MathF.PI / 90)), 1, 120);
            var pts = new Vector2[2 * (n + 1)];
            for (int j = 0; j <= n; j++)
            {
                float a = a0 + (a1 - a0) * j / n, cs = MathF.Cos(a), sn = MathF.Sin(a);
                pts[j] = new Vector2(gx + r1 * cs, gy + r1 * sn);
                pts[2 * (n + 1) - 1 - j] = new Vector2(gx + r0 * cs, gy + r0 * sn);
            }
            Poly(batch, c, pts);
        }
        void DrawGauges(float gx, float gy, float gw, float gh, float gu, List<(string Name, float Val)> vals, Func<int, string, float, ColorSRGB> colOf, int per,
                        InfoTile t, Func<string, string> keyOf, Func<string, string> stateOf, Action<string, float, float, float, float> target, bool fit)
        {
            // step 1: PER ROW gauges in a row, then the next row
            int n = vals.Count;
            if (n == 0) return;
            per = Math.Clamp(per, 1, n);
            int rowsN = (n + per - 1) / per;
            float cellW = gw / per;
            float r = GaugeR(cellW, gu), cellH = GaugeCellH(r, gu);
            // opened: shrink to fit the screen; on the dashboard keep the size and leave out rows cut off at the bottom
            if (fit && rowsN * cellH > gh + 0.5f) { r = Math.Max(gu * 0.6f, (gh / rowsN - gu * 1.3f) / 1.5f); cellH = GaugeCellH(r, gu); }
            const int Steps = 60;   // zone tint resolution along the arc
            float start = MathF.PI * 5 / 6, sweep = MathF.PI * 4 / 3, gap = sweep / 24 * 0.22f;
            for (int k = 0; k < n; k++)
            {
                var (name, val) = vals[k];
                float f = Math.Clamp(val, 0, 1);
                if (!fit && (k / per + 1) * cellH > gh + 0.5f) break;   // cut off at the bottom (the dashboard scrolls)
                float ox = gx + cellW * (k % per + 0.5f), oy = gy + k / per * cellH + r * 1.05f;
                var col = colOf(k, name, f);
                // step 3: right click a gauge for its menu; SHOW: DIAL, TXT (name), # + UNIT (its reading), %
                string vk = keyOf(name);
                target(vk, ox - cellW / 2, gy + k / per * cellH, cellW, cellH);
                // step 4: centred (- 0 +) fills from the top either way; warn zones tint the empty segments and colour the value
                string reading = stateOf(name);
                bool centred = t.Centred(vk, reading), neg = reading.TrimStart().StartsWith('-');
                if (ZoneCol(t, vk, neg ? -f : f, centred) is { } zc) col = zc;
                if (t.Shows(vk, 'D'))
                {
                    // the mockup's smooth arc: the track, the warn zones tinted on it, then the value on top
                    float ri = r * 0.78f;
                    if (sk.Decor == Decor.Belter)
                    {
                        // the mockup's Belter dial: a dashed track, the warn zones as faint dashes on it
                        const int Dash = 33;
                        for (int s = 0; s < Dash; s++)
                        {
                            float a0 = start + sweep * s / Dash, a1 = a0 + sweep / Dash * 0.73f, pos = (s + 0.5f) / Dash;
                            var zc3 = ZoneCol(t, vk, centred ? (pos - 0.5) * 2 : pos, centred);
                            Arc(ox, oy, ri, r, a0, a1, zc3 is { } z3 ? Mix(z3, 0.45f) : Line);
                        }
                    }
                    else Arc(ox, oy, ri, r, start, start + sweep, Line);
                    int runFrom = 0; ColorSRGB? runCol = null;
                    if (sk.Decor != Decor.Belter)
                    for (int s = 0; s <= Steps; s++)
                    {
                        ColorSRGB? zc2 = null;
                        if (s < Steps)
                        {
                            float pos = (s + 0.5f) / Steps;
                            zc2 = ZoneCol(t, vk, centred ? (pos - 0.5) * 2 : pos, centred) is { } bandc ? Mix(bandc, 0.35f) : null;
                        }
                        if (s == Steps || !Equals(zc2, runCol))
                        {
                            if (runCol is { } rc) Arc(ox, oy, ri, r, start + sweep * runFrom / Steps, start + sweep * s / Steps, rc);
                            runFrom = s; runCol = zc2;
                        }
                    }
                    if (centred) Arc(ox, oy, ri, r, start + sweep * (neg ? 0.5f - f / 2 : 0.5f), start + sweep * (neg ? 0.5f : 0.5f + f / 2), col);
                    else Arc(ox, oy, ri, r, start, start + sweep * f, col);
                    if (centred)
                    {
                        float am = start + sweep / 2;
                        Seg(ox, oy, r * 0.7f, r * 1.08f, am - gap * 0.35f, am + gap * 0.35f, Txt);   // zero mark
                    }
                }
                var (main, pc) = Present(t, vk, reading, f, dial: true);   // card 4: the same text as every LOOK
                string l1 = main != "" ? main : pc, l2 = main != "" ? pc : "";
                var txtCol = t.ColorOf(vk) is { } ownCol ? Hex(ownCol) : Txt;   // the mockup: the reading in the text colour
                // the mockup's reading: text sized to the widget's text (not to the dial), the % under it, smaller
                float p1 = Math.Min(gu * (l1.Length > 7 ? 0.75f : 0.95f), r * 0.6f), p2 = p1 * 0.7f;
                float blockH = p1 + (l2 != "" ? p2 * 1.1f : 0), mid2 = t.Shows(vk, 'D') ? oy - r * 0.15f : oy;
                float ty = mid2 - blockH / 2;
                if (l1 != "") TextFit(batch, font, l1, ox, ty, p1, txtCol, r * 1.4f, 1);
                if (l2 != "") TextFit(batch, font, l2, ox, ty + p1 * 1.1f, p2, Muted, r * 1.3f, 1);
                if (t.Shows(vk, 'T')) TextFit(batch, font, (t.NameOf(vk) ?? Plain(name)).ToUpperInvariant(), ox, oy + r * 0.45f, gu * 0.8f, Muted, cellW * 0.92f, 1);
            }
        }
        void DrawNumbers(float gx, float gy, float gw, float gh, float gu, List<(string Name, float Val)> vals, int per,
                         InfoTile t, Func<string, string> keyOf, Func<string, string> stateOf, Action<string, float, float, float, float> target, bool fit)
        {
            int n = vals.Count;
            if (n == 0) return;
            per = Math.Clamp(per, 1, n);
            int rowsN = (n + per - 1) / per;
            float gapX = gu * 1.2f, cellW = (gw - (per - 1) * gapX) / per, px = NumPx(n, gu), cellH = NumCellH(n, gu);
            if (fit && rowsN * cellH > gh + 0.5f) { float k = gh / (rowsN * cellH); px *= k; cellH *= k; }
            for (int k = 0; k < n; k++)
            {
                if (!fit && (k / per + 1) * cellH > gh + 0.5f) break;   // cut off at the bottom (the dashboard scrolls)
                var (name, val) = vals[k];
                float f = Math.Clamp(val, 0, 1), x0 = gx + (k % per) * (cellW + gapX), y0 = gy + k / per * cellH;
                string vk = keyOf(name), reading = stateOf(name);
                target(vk, x0, y0, cellW, cellH - gu * 0.3f);
                bool centred = t.Centred(vk, reading), neg = reading.TrimStart().StartsWith('-');
                var col = t.ColorOf(vk) is { } own ? Hex(own) : Txt;
                if (ZoneCol(t, vk, neg ? -f : f, centred) is { } zc) col = zc;
                string shown = PresentLine(t, vk, reading, f);   // card 4: the same text as every LOOK
                if (shown != "") TextFit(batch, font, shown, x0, y0, px, col, cellW);
                if (t.Shows(vk, 'T')) TextFit(batch, font, (t.NameOf(vk) ?? Plain(name)).ToUpperInvariant(), x0, y0 + px * 1.1f, gu * 0.75f, Muted, cellW);
            }
        }
        // the mockup's GRAPH: small multiples - one sparkline per value with its name and reading, PER ROW in a row,
        // all on the same time axis
        void DrawGraph(float gx, float gy, float gw, float gh, float gu, List<(string Name, float[] Vals)> series, List<(string Name, float Val)> now, Func<int, string, float, ColorSRGB> colOf, string rangeLabel,
                       int per, InfoTile t, Func<string, string> keyOf, Func<string, string> stateOf, Action<string, float, float, float, float> target, bool fit, int tall = 1)
        {
            int n = now.Count;
            if (n == 0) return;
            per = Math.Clamp(per, 1, n);
            int rowsN = (n + per - 1) / per;
            float gapX = gu * 1.2f, cellW = (gw - (per - 1) * gapX) / per, axisH = gu * 0.9f;
            if (tall == 4) tall = 1;   // FULL: stretched to the band below
            float cellH = SparkCellH(gu, tall), headH = gu * 1.1f, sparkH = gu * 2.2f * tall;
            if (fit) { cellH = Math.Max(gu * 2.2f, (gh - axisH) / rowsN); sparkH = Math.Max(gu * 0.6f, cellH - headH - gu * 0.5f); }
            int shownRows = 0;
            float lineW = Math.Max(1.5f, gu * 0.12f);
            for (int k = 0; k < n; k++)
            {
                int row = k / per;
                if (!fit && (row + 1) * cellH + axisH > gh + 0.5f) break;   // cut off at the bottom (the dashboard scrolls)
                shownRows = row + 1;
                var (name, val) = now[k];
                float x0 = gx + (k % per) * (cellW + gapX), y0 = gy + row * cellH;
                var col = colOf(k, name, val);
                string vk = keyOf(name);
                target(vk, x0, y0, cellW, headH + sparkH);
                // card 4: the value's own name and the same reading text as every LOOK
                string reading = PresentLine(t, vk, stateOf(name), val), shownName = t.Shows(vk, 'T') ? (t.NameOf(vk) ?? Plain(name)).ToUpperInvariant() : "";
                float hp = gu * 0.8f, vw = Math.Min(TextW(font, reading, hp), cellW * 0.5f);
                TextFit(batch, font, shownName, x0, y0 + (headH - hp) / 2, hp, Muted, cellW - vw - gu * 0.5f);
                TextFit(batch, font, reading, x0 + cellW, y0 + (headH - hp) / 2, hp, Txt, vw + 1, 2);
                float py = y0 + headH;
                Fill(batch, x0, py + sparkH - Math.Max(1, gu * 0.06f), cellW, Math.Max(1, gu * 0.06f), Line);   // base line
                var vs = series.FirstOrDefault(s => s.Name == name).Vals;
                if (vs == null || vs.Length == 0) continue;
                float step = cellW / (GraphPoints - 1);
                float X(int j) => x0 + cellW - (vs.Length - 1 - j) * step;
                float Y(float vv) => py + sparkH * (1 - 0.08f - 0.84f * Math.Clamp(vv, 0, 1));
                if (vs.Length == 1) { Fill(batch, X(0) - lineW, Y(vs[0]) - lineW, lineW * 2, lineW * 2, col); continue; }
                // the area under the line (faint), then the line
                var area = new Vector2[vs.Length + 2];
                for (int j = 0; j < vs.Length; j++) area[j] = new Vector2(X(j), Y(vs[j]));
                area[vs.Length] = new Vector2(X(vs.Length - 1), py + sparkH);
                area[vs.Length + 1] = new Vector2(X(0), py + sparkH);
                Poly(batch, new ColorSRGB(col, 0.14f), area);
                for (int j = 1; j < vs.Length; j++)
                {
                    float xa = X(j - 1), ya = Y(vs[j - 1]), xb = X(j), yb = Y(vs[j]);
                    Poly(batch, col, new Vector2(xa, ya - lineW / 2), new Vector2(xb, yb - lineW / 2), new Vector2(xb, yb + lineW / 2), new Vector2(xa, ya + lineW / 2));
                }
            }
            if (shownRows > 0)
            {
                float ay3 = gy + shownRows * cellH - gu * 0.3f;
                TextFit(batch, font, rangeLabel, gx, ay3, gu * 0.6f, Muted, gw * 0.3f);
                TextFit(batch, font, "NOW", gx + gw, ay3, gu * 0.6f, Muted, gw * 0.3f, 2);
            }
        }

        // ---- a tile's settings page ----
        void DrawSettings(int i, float x, float y, float w, float h)
        {
            var t = info.Tiles[i];
            var d = i < info.Data.Count ? info.Data[i] : new InfoTileData(0, 0, new(), null, new());
            // the mockup's settings: no box - rows on the screen, a line under each, a label column on the left
            float pad = u * 0.5f, fh = rowH * 0.8f, lx = x, lw = w - pad;
            float yy = y;
            bool wide = lw > u * 34;
            float lab = Math.Min(lw * 0.26f, u * 8.5f);
            string? typingField = AnyScreen.TypeFieldOf(key);
            // a text box: click to type, ENTER (or a click elsewhere) saves, ESC clears, right click cancels
            void Field(string field, float fx, float fy, float fw, float fhh, string value, string placeholder, float ts, int align = 0)
            {
                string id = "info:type:" + field;
                bool typing = typingField == field, hov = v.Hover == id;
                Fill(batch, fx, fy, fw, fhh, typing ? Accent : hov ? Hover : Line);
                float bd = Math.Max(1.5f, fhh * 0.05f);
                Fill(batch, fx + bd, fy + bd, fw - 2 * bd, fhh - 2 * bd, Bg);
                string shown = typing ? AnyScreen.TypeBuf + "_" : value;
                bool empty = !typing && value == "";
                float tx = align == 1 ? fx + fw / 2 : fx + fhh * 0.3f;
                TextFit(batch, font, empty ? placeholder : shown.ToUpperInvariant(), tx, fy + (fhh - ts) / 2, ts, empty ? Muted : typing ? Accent : Txt, fw - fhh * 0.6f, align);
                btns.Add(new AnyScreen.Btn(id, fx / W, fy / H, fw / W, fhh / H));
            }

            // the whole page scrolls: the wheel first moves past the rows at the top (one at a time), then the list
            int pageScroll = AnyScreen.ScrollOf(key), rowNo = 0;
            void RowEnd() { yy += fh + u * 0.3f; Fill(batch, lx, yy, lw, Math.Max(1, rule * 0.5f), Line); yy += u * 0.3f + Math.Max(1, rule * 0.5f); }
            bool Row() => rowNo++ >= pageScroll;
            // proof 31b: VISUAL (list / gauge / graph) and, for graphs, the time RANGE - their own rows
            void Choice(string label, (string Act, string Text, bool On)[] opts, string note = "")
            {
                if (!Row()) return;
                TextFit(batch, font, label, lx, yy + (fh - u * 0.75f) / 2, u * 0.75f, Muted, lab - u * 0.3f);
                float ox = lx + lab;
                foreach (var (act, text, on) in opts)
                {
                    float bw2 = BtnW(text, u * 0.85f);
                    if (ox + bw2 > lx + lw + 0.5f) break;   // no room left on the row
                    Btn($"info:do:{act}", ox, yy, bw2, fh, text, on ? Accent : Line, on ? Accent : Bg, on ? Bg : Txt, u * 0.85f);
                    ox += bw2 + g;
                }
                if (note != "") TextFit(batch, font, note, ox + g, yy + (fh - u * 0.6f) / 2, u * 0.6f, Muted, lx + lw - ox - g);
                RowEnd();
            }
            // card 2 (Rikki): this page holds the DATA choices only (what the widget reads); its name, look and size are
            // set from the right-click menu, where the change shows at once
            yy += u * 0.3f;
            if (Row())
            {
                TextFit(batch, font, "NAME, LOOK AND SIZE: RIGHT-CLICK THE WIDGET", lx, yy + (fh - u * 0.7f) / 2, u * 0.7f, Muted, lw);
                RowEnd();
            }
            // NOTICE BOARD: its TEXT (no blocks to find)
            var sheet = WidgetKinds.Of(t.Kind);   // which options this kind has (WidgetKinds.cs): the menu asks the same
            bool noBlocks = !sheet.Has(WidgetOption.FindBy);
            if (t.Kind is "twr" or "cmass") Choice("LIFT WITH", new[] { (t.Has("main") ? $"flag:{i}:main" : "noop", "BELLY (UP)", !t.Has("main")), (!t.Has("main") ? $"flag:{i}:main" : "noop", "MAIN (FORWARD)", t.Has("main")) });
            if (t.Kind == "notice" && Row())
            {
                TextFit(batch, font, "TEXT", lx, yy + (fh - u * 0.75f) / 2, u * 0.75f, Muted, lab - u * 0.3f);
                Field($"note:{i}", lx + lab, yy, lw - lab, fh, NoteText(t), "WRITE A NOTICE", u);
                RowEnd();
            }

            // card 6 (Rikki 2026-12-14): INCLUDE - which parts of the system the widget reads besides its own grid (a
            // part left out takes the grids hanging from it along)
            if (!noBlocks)
                Choice("INCLUDE", new[] { ("noop", "THIS GRID", true), ($"flag:{i}:nosub", "SUB GRIDS", !t.Has("nosub")),
                    ($"flag:{i}:dock", "DOCKED", t.Has("dock")), ($"flag:{i}:mag", "MAG LOCKED", t.Has("mag")) });

            // FIND BY (from the mockup): what one row is - a GRID (the tree: sub grids and docked ships under the grid
            // they hang from), a block GROUP, or a BLOCK; the name box filters blocks (GROUP: group names)
            string matches = t.Kind == "prod" ? $"{d.Machines?.Count ?? 0} MACHINES" : $"{d.Blocks} BLOCKS";
            char by = t.Has("fgrid") ? 'g' : t.Has("fr") ? 'r' : 'b';
            // ITEM FINDER: no TEXT FILTER row (Rikki); its third choice is ITEM, the name box the item to find
            var findOpts = new[] { ($"find:{i}:grid", "GRID", by == 'g'), ($"find:{i}:r", "GROUP", by == 'r'), ($"find:{i}:b", t.Kind == "finder" ? "ITEM" : "BLOCK", by == 'b') };
            if (noBlocks) { }
            else if (Row())
            {
                // GROUP / BLOCK: the name box on the same row as the FIND BY chips (below them when the row is too narrow)
                TextFit(batch, font, "FIND BY", lx, yy + (fh - u * 0.75f) / 2, u * 0.75f, Muted, lab - u * 0.3f);
                float ox = lx + lab;
                foreach (var (act, text, on) in findOpts)
                {
                    float bw2 = BtnW(text, u * 0.85f);
                    Btn($"info:do:{act}", ox, yy, bw2, fh, text, on ? Accent : Line, on ? Accent : Bg, on ? Bg : Txt, u * 0.85f);
                    ox += bw2 + g;
                }
                ox += g;
                if (lx + lw - ox < u * 9) { yy += fh + g; ox = lx + lab; }
                Field($"search:{i}", ox, yy, lx + lw - ox, fh, t.Search, by == 'r' ? "ANY GROUP NAME..." : t.Kind == "finder" ? "ANY ITEM NAME..." : t.Kind == "prod" ? "ANY MACHINE NAME..." : "ANY BLOCK NAME...", u);
                RowEnd();
            }
            // ITEM COUNT keeps its item category, TANKS its gas: a TYPE row
            if (t.Kind is "count" or "gas" && Row())
            {
                TextFit(batch, font, t.Kind == "count" ? "CATEGORY" : "TYPE", lx, yy + (fh - u * 0.75f) / 2, u * 0.75f, Muted, lab - u * 0.3f);
                float tbx = lx + lab, tbw = Math.Min(lw - lab, u * 18);
                Btn($"info:do:type:{i}:-1", tbx, yy, fh, fh, "<", Line, Panel, Txt);
                TextFit(batch, font, t.Type == "" ? (t.Kind == "count" ? "ALL CATEGORIES" : "ALL TYPES") : t.Type.ToUpperInvariant(), tbx + tbw / 2, yy + (fh - u * 0.9f) / 2, u * 0.9f, t.Type == "" ? Muted : Accent, tbw - 2.4f * fh, 1);
                Btn($"info:do:type:{i}:1", tbx + tbw - fh, yy, fh, fh, ">", Line, Panel, Txt);
                RowEnd();
            }
            // ALL = every match; SELECT = only the blocks ticked in the list below
            bool picking = t.Selecting;
            if (sheet.Has(WidgetOption.Select))
                Choice("ON THE WIDGET", new[] { (picking ? $"flag:{i}:pick" : "noop", "ALL", !picking), (!picking ? $"flag:{i}:pick" : "noop", "SELECT", picking) },
                    picking ? "TICKED ONES STAY ON TOP  ·  FILTER AGAIN TO ADD MORE" : "EVERY MATCH, NEW ONES TOO");

            // show toggles
            var flags = t.Kind switch
            {
                "cargo" => new[] { ("!nobars", "PROGRESS BARS"), ("!amt", "AS %"), ("tanks", "TANKS") },
                "prod" => new[] { ("idle", "IDLE / OFF") },
                "power" => new[] { ("!nogen", "GENERATORS"), ("!nobat", "BATTERIES"), ("use", "CONSUMERS") },
                "battery" or "flow" => Array.Empty<(string, string)>(),
                "monitor" => Hooks.MonFields.Select(m => (m.Default ? "!" + m.Flag : m.Flag, m.Label)).ToArray(),
                "alerts" => Hooks.AlertSources.Select(m => ("!" + m.Flag, m.Label)).ToArray(),
                "reserves" => new[] { ("!nopwr", "POWER"), ("!noh2", "HYDROGEN"), ("!noo2", "OXYGEN") },
                "short" => new[] { ("!nomax", "OVER MAX") },
                "flight" => Hooks.FlightMetrics.Select(m => (m.Default ? "!" + m.Flag : m.Flag, m.Label)).ToArray(),
                "twr" => Hooks.TwrMetrics.Select(m => (m.Default ? "!" + m.Flag : m.Flag, m.Label)).ToArray(),
                "docked" => new[] { ("!nopwr", "POWER"), ("!noh2", "HYDROGEN"), ("!noo2", "OXYGEN"), ("!noice", "ICE"), ("!noammo", "AMMO") },
                "gas" => new[] { ("!nobars", "PROGRESS BARS"), ("!amt", "AS %") },
                "damage" => new[] { ("off", "OFF / NOT WORKING") },
                "mjob" => Hooks.JobParts.Select(m => (m.Default ? "!" + m.Flag : m.Flag, m.Label)).ToArray(),
                "switch" or "door" or "conn" or "battmode" or "tankmode" or "light" or "mneeds" or "msrc" or "mmode" or "mpower" or "mpick" or "mqueue" => Array.Empty<(string, string)>(),
                _ => new[] { ("quota", "QUOTA"), ("bar", "QUOTA BARS"), ("pct", "AS %") },
            };
            if (t.Kind == "switch")
                Choice("ASK FIRST", new[] { (t.Has("ask") ? $"flag:{i}:ask" : "noop", "NO", !t.Has("ask")), (!t.Has("ask") ? $"flag:{i}:ask" : "noop", "YES", t.Has("ask")) });
            if (sheet.Has(WidgetOption.Buttons) && sheet.Has(WidgetOption.FindBy))   // buttons for the blocks it found
                Choice("BUTTONS", new[] { ($"bmode:{i}:each", "EACH BLOCK", t.Has("bEach")), ($"bmode:{i}:group", "PER GROUP", !t.Has("bEach") && !t.Has("bOne")), ($"bmode:{i}:one", "ONE BUTTON", t.Has("bOne")) });
            if (t.Kind == "battery") Choice("READ", new[] { (t.Has("flow") ? $"flag:{i}:flow" : "noop", "LEVEL", !t.Has("flow")), (!t.Has("flow") ? $"flag:{i}:flow" : "noop", "FLOW IN / OUT", t.Has("flow")) });
            if (flags.Length > 0 && Row())
            {
            TextFit(batch, font, "SHOW", lx, yy + (fh - u * 0.75f) / 2, u * 0.75f, Muted, lab - u * 0.3f);
            float fx = lx + lab;
            foreach (var (f0, label) in flags)
            {
                // "!flag": the toggle is ON while the flag is NOT set (so older widgets keep their look)
                bool inv = f0.StartsWith("!"); string f = inv ? f0[1..] : f0;
                bool on = inv ? !t.Has(f) : t.Has(f);
                float bw = BtnW(label, u * 0.85f);
                if (fx + bw > lx + lw + 0.5f && fx > lx + lab) { yy += fh + g; fx = lx + lab; }   // many chips: wrap to a new line
                Btn($"info:do:flag:{i}:{f}", fx, yy, bw, fh, label, on ? Accent : Line, on ? Accent : Bg, on ? Bg : Txt, u * 0.85f);
                fx += bw + g;
            }
            RowEnd();
            }
            int formRows = rowNo;   // rows at the top the wheel can scroll past

            float listY = yy, listH = y + h - pad - listY;
            if (t.Kind == "count")
            {
                // proof 26b: every item is shown; hover a row for HIDE (SHOW on hidden ones, which sit dimmed at the end).
                // QUOTA is the whole grid's wanted amount: click it and type a number, or turn the wheel over it.
                TextFit(batch, font, "HOVER A ROW TO HIDE IT     QUOTA (WHOLE GRID): CLICK AND TYPE, OR WHEEL UP / DOWN", lx, listY, u * 0.7f, Accent, lw);
                listY += u * 1.2f; listH -= u * 1.2f;
                float lh = rowH * 0.8f, step = lh + g * 0.4f;
                // rows: a category heading (Id null) where the category changes, then its items; hidden items last
                var rows = new List<(string? Cat, PanelItem? It)>();
                string? lastCat = null;
                foreach (var it in d.Items.Where(z => !t.IsHidden(z.Id)).Concat(d.Items.Where(z => t.IsHidden(z.Id))))
                {
                    string cat = t.IsHidden(it.Id) ? "HIDDEN" : ItemCat(it.Id);
                    if (cat != lastCat) { rows.Add((cat, null)); lastCat = cat; }
                    rows.Add((null, it));
                }
                int fit = Math.Max(1, (int)((listH + g * 0.4f) / step));
                int scroll = Math.Clamp(pageScroll - formRows, 0, Math.Max(0, rows.Count - fit));
                AnyScreen.SetScroll(key, Math.Min(pageScroll, formRows) + scroll);
                float qw = Math.Min(BtnW("QUOTA 000000", u * 0.8f), lw * 0.3f), hw = Math.Min(BtnW("SHOW", u * 0.8f), lw * 0.15f);
                float amw = Math.Min(TextW(font, "00.0K", u * 0.9f) + pad, lw * 0.15f);
                for (int k = scroll; k < rows.Count && k < scroll + fit; k++)
                {
                    float ry = listY + (k - scroll) * step;
                    if (rows[k].It is not { } it)
                    {
                        TextFit(batch, font, rows[k].Cat!, lx, ry + (lh - u * 0.75f) / 2 + lh * 0.15f, u * 0.75f, Accent, lw * 0.5f);
                        Fill(batch, lx, ry + lh - rule * 0.5f, lw, Math.Max(1, rule * 0.4f), Line);
                        continue;
                    }
                    bool shown = !t.IsHidden(it.Id);
                    string rid = $"info:row:{i}:{k}", hid = $"info:do:item:{i}:{it.Id}", qf = $"quota:{i}:{it.Id}";
                    bool rowHov = v.Hover == rid || v.Hover == hid || v.Hover == "info:type:" + qf;
                    float qx = lx + lw - qw, hx = qx - g - hw;
                    if (rowHov) Fill(batch, lx - pad * 0.3f, ry, lw + pad * 0.6f, lh, Line);
                    // quota field and HIDE / SHOW first: the first button under the pointer wins over the row
                    double q = Quota(it.Id);
                    Field(qf, qx, ry, qw, lh, q > 0 ? $"QUOTA {q:0}" : "", "NO QUOTA", u * 0.8f, 1);
                    if (rowHov || !shown)
                        Btn(hid, hx, ry, hw, lh, shown ? "HIDE" : "SHOW", shown ? Bad : Accent, Panel, shown ? Bad : Accent, u * 0.8f);
                    btns.Add(new AnyScreen.Btn(rid, (lx - pad * 0.3f) / W, ry / H, (lw + pad * 0.6f) / W, lh / H));
                    float nx = lx;
                    if (Tuning.Current.ShowIcons && IconOf(it.Id) is { } ic) { Image(batch, ic, nx, ry, lh, lh, it.Name); nx += lh + g; }
                    bool shortOf = q > 0 && it.Amount < q;
                    TextFit(batch, font, it.Name.ToUpperInvariant(), nx, ry + (lh - u * 0.9f) / 2, u * 0.9f, shown ? Txt : Muted, hx - amw - nx - pad);
                    TextFit(batch, font, Amount(it.Amount), hx - pad, ry + (lh - u * 0.9f) / 2, u * 0.9f, !shown ? Muted : shortOf ? Bad : Good, amw, 2);
                }
                if (d.Items.Count == 0) TextFit(batch, font, "NO ITEMS IN THE MATCHING BLOCKS", lx, listY, u * 0.85f, Muted, lw);
                if (rows.Count > fit)
                {
                    float bx = x + w - pad * 0.6f, th2 = Math.Max(listH * fit / rows.Count, lh);
                    Fill(batch, bx, listY, pad * 0.35f, listH, Bg);
                    Fill(batch, bx, listY + (listH - th2) * scroll / Math.Max(1, rows.Count - fit), pad * 0.35f, th2, Line);
                }
            }
            else if (!noBlocks)
            {
                // proof 26d: every container / machine; hover a row for HIDE (hidden ones sit dimmed at the end with SHOW)
                // the mockup's match list: a tick, the name, what it is on the right; SELECT keeps the ticked ones on top
                listY += g; listH -= g;
                float lh = rowH * 0.75f, step = lh + g * 0.5f;
                var all = d.Machines ?? new();
                bool Tk(InfoMachine r) => t.IsTicked(r.Id);
                var rows = IsTree(t) ? Unfolded(all)   // the ship tree keeps its order (hidden and unticked rows dim in place)
                         : picking ? all.Where(Tk).Concat(all.Where(r => !Tk(r))).ToList()
                                   : all.Where(r => !t.IsHidden(r.Id)).Concat(all.Where(r => t.IsHidden(r.Id))).ToList();
                // card 6: a folded ship or group row hides the rows under it (those deeper than it, until the next at its level)
                List<InfoMachine> Unfolded(List<InfoMachine> tree)
                {
                    var open = new List<InfoMachine>();
                    int shutAt = -1;
                    foreach (var r in tree)
                    {
                        int dep = TreeName(r.Name).Depth;
                        if (shutAt >= 0 && dep > shutAt) continue;
                        shutAt = IsParentRow(r.Id) && AnyScreen.IsFolded(key, r.Id) ? dep : -1;
                        open.Add(r);
                    }
                    return open;
                }
                // the fold arrow: pointing right when folded shut, down when open
                void FoldArrow(string id, float ax, float ay, float ah, bool shut)
                {
                    float s = u * 0.7f, cx0 = ax + s / 2, cy0 = ay + ah / 2;
                    var c = v.Hover == id ? Hover : Accent;
                    if (shut) Poly(batch, c, new Vector2(cx0 - s * 0.3f, cy0 - s * 0.4f), new Vector2(cx0 + s * 0.35f, cy0), new Vector2(cx0 - s * 0.3f, cy0 + s * 0.4f));
                    else Poly(batch, c, new Vector2(cx0 - s * 0.4f, cy0 - s * 0.3f), new Vector2(cx0 + s * 0.4f, cy0 - s * 0.3f), new Vector2(cx0, cy0 + s * 0.35f));
                    btns.Add(new AnyScreen.Btn(id, ax / W, ay / H, s / W, ah / H));
                }
                int fit = Math.Max(1, (int)((listH + g * 0.4f) / step));
                int scroll = Math.Clamp(pageScroll - formRows, 0, Math.Max(0, rows.Count - fit));
                AnyScreen.SetScroll(key, Math.Min(pageScroll, formRows) + scroll);
                float hw = Math.Min(BtnW("SHOW", u * 0.8f), lw * 0.15f), sw2 = Math.Min(TextW(font, "WAITING: MISSING ITEMS", u * 0.85f), lw * 0.4f);
                for (int k = scroll; k < rows.Count && k < scroll + fit; k++)
                {
                    var r = rows[k];
                    float ry = listY + (k - scroll) * step;
                    bool ticked = t.IsTicked(r.Id);
                    bool shown = picking ? ticked || r.Id == "" || r.Id.StartsWith("sum:") : !t.IsHidden(r.Id);
                    string rid = picking && r.Id != "" && !r.Id.StartsWith("sum:") ? $"info:do:tick:{i}:{r.Id}" : $"info:row:{i}:{k}", hid = $"info:do:item:{i}:{r.Id}";
                    bool rowHov = v.Hover == rid || v.Hover == hid;
                    float hx = lx + lw - hw;
                    Fill(batch, lx, ry, lw, lh, rowHov ? Line : Panel);
                    if (!picking && (rowHov || !shown) && r.Id != "")
                        Btn(hid, hx, ry, hw, lh, shown ? "HIDE" : "SHOW", shown ? Bad : Accent, Panel, shown ? Bad : Accent, u * 0.8f);
                    var (depth, plainName) = TreeName(r.Name);
                    bool tree = IsTree(t), fold = tree && IsParentRow(r.Id);
                    float nx = lx + u * 0.4f + (tree ? u * 1.2f : 0) + depth * u * 1.2f;
                    if (fold) FoldArrow($"fold:{r.Id}", nx - u * 1.15f, ry, lh, AnyScreen.IsFolded(key, r.Id));   // before the row: the arrow wins
                    else if (depth > 0) Elbow(nx, ry, lh, u);
                    btns.Add(new AnyScreen.Btn(rid, (lx - pad * 0.3f) / W, ry / H, (lw + pad * 0.6f) / W, lh / H));
                    if (r.Id != "" && !r.Id.StartsWith("sum:"))
                    {
                        // a tick box (ALL: every match is on, the ticks dimmed)
                        float bs = u * 0.8f, bt = Math.Max(1.5f, rowH * 0.045f);
                        bool on = !picking ? shown : ticked;
                        var tc = on ? (picking ? Accent : Mix(Accent, 0.55f)) : Line;
                        Fill(batch, nx, ry + (lh - bs) / 2, bs, bs, tc);
                        if (!on) Fill(batch, nx + bt, ry + (lh - bs) / 2 + bt, bs - 2 * bt, bs - 2 * bt, Panel);
                        nx += bs + u * 0.5f;
                    }
                    if (r.ItemId != null && Tuning.Current.ShowIcons && IconOf(r.ItemId) is { } ic) { Image(batch, ic, nx, ry, lh, lh, r.Name); nx += lh + g; }
                    var col = !shown ? Muted : t.Kind == "cargo" ? (r.Level == 1 ? Warn : Good) : r.Level switch { 0 => Good, 1 => Warn, 2 => Bad, _ => Muted };
                    TextFit(batch, font, plainName.ToUpperInvariant(), nx, ry + (lh - u * 0.85f) / 2, u * 0.85f, !shown ? Muted : IsParentRow(r.Id) ? Accent : Txt, hx - sw2 - nx - pad * 2);
                    // right: controls say what the block is (TYPE · GRID, or BLOCK GROUP · N BLOCKS); the rest their reading
                    if (WidgetKinds.IsButtons(t.Kind)) TextFit(batch, font, r.Detail, hx - pad, ry + (lh - u * 0.55f) / 2, u * 0.55f, Muted, sw2, 2);
                    else TextFit(batch, font, t.Has("amt") && r.Detail != "" ? r.Detail : r.State, hx - pad, ry + (lh - u * 0.85f) / 2, u * 0.85f, col, sw2, 2);
                }
                if (rows.Count == 0) TextFit(batch, font, "NOTHING MATCHES", lx, listY, u * 0.6f, Muted, lw);
                if (rows.Count > fit)
                {
                    float bx = x + w - pad * 0.6f, th2 = Math.Max(listH * fit / rows.Count, lh);
                    Fill(batch, bx, listY, pad * 0.35f, listH, Bg);
                    Fill(batch, bx, listY + (listH - th2) * scroll / Math.Max(1, rows.Count - fit), pad * 0.35f, th2, Line);
                }
            }
        }

        // ---- pages ----
        if (bare && info.Tiles.Count == 0)
        {
            TextFit(batch, font, _infoTitle ?? "SCREEN", W / 2, ay + ah * 0.3f, u * 1.6f, Accent, aw, 1);
            TextFit(batch, font, "SET IT UP ON THE MAIN DISPLAY  //  SCREENS", W / 2, ay + ah * 0.3f + u * 2.4f, u * 0.8f, Muted, aw, 1);
            return;
        }
        if (info.Empty && info.Tiles.Count == 0 && page == "")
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
            return;
        }
        if (page.StartsWith("add"))
        {
            // ---- ADD APP (the mockup's catalogue): categories on the left, the chosen one's apps on the right as cut-corner
            // cards (code, name, what it does); an app adds its widget and opens its settings (PLACE puts it on the dashboard).
            // Rows keep their size; the wheel scrolls the apps ----
            string cat = page.StartsWith("add:c:") ? page[6..] : "controls";
            TextFit(batch, font, info.Full ? "CHOOSE WHAT THIS SCREEN SHOWS" : "ADD APP", ax, ay, u, Accent, aw);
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
            // the apps: one card each; not built yet = dim with SOON
            // THIS BLOCK only offers what the screen's own block has: POWER on anything with a switch, the recipe /
            // queue widgets only on production blocks
            bool Fits(WidgetKind a) => !WidgetKinds.IsThisBlock(a.Id) || (a.Id == "mpower" ? st.HasPowerSwitch : st.Queue != null);
            var apps = (cats.FirstOrDefault(c => c.Id == cat)?.Kinds ?? Array.Empty<string>()).Select(WidgetKinds.Of).Where(Fits).ToList();
            if (apps.Count == 0) TextFit(batch, font, "NOTHING FOR THIS BLOCK", ax + catW + g * 2, top2 + u, u * 0.85f, Muted, ax + aw - (ax + catW + g * 2));
            float axx = ax + catW + g * 2, aww = ax + aw - axx - sbW - g * 0.5f, agap = g * 0.6f, appH = u * 2.7f;
            int fitApps = Math.Max(1, (int)((room + agap) / (appH + agap)));
            int firstApp = Math.Clamp(AnyScreen.ScrollOf(key), 0, Math.Max(0, apps.Count - fitApps));
            AnyScreen.SetScroll(key, firstApp);
            int newIndex = info.Full ? 0 : info.Tiles.Count;
            for (int k = firstApp; k < apps.Count && k < firstApp + fitApps; k++)
            {
                var a = apps[k];
                bool ready = a.Built;
                string id = $"info:do:add:{a.Id}:{newIndex}";
                bool hov = ready && v.Hover == id;
                float ay2 = top2 + (k - firstApp) * (appH + agap);
                if (sk.Decor == Decor.Belter) CutBox(axx, ay2, aww, appH, u * 0.45f, hov ? Line : Panel, null, 0);
                else Fill(batch, axx, ay2, aww, appH, hov ? Line : Panel);
                string code = $"{WidgetKinds.CodeOf(a.Id)}/{k + 1:00}";   // its home code in every list (Rikki)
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
            return;
        }
        if (setting >= 0 && setting < info.Tiles.Count)
        {
            DrawSettings(setting, ax, ay, aw, ah);   // a widget's settings get the whole screen
            return;
        }
        if (page.StartsWith("zoom:") && int.TryParse(page[5..], out int zi) && zi < info.Tiles.Count)
        {
            DrawTile(zi, ax, ay, aw, ah, true);
            return;
        }

        // ---- the dashboard (proof 26f): widgets stacked into columns in exact pixels - each goes where its columns
        // are lowest, so AUTO heights leave no gaps. The wheel scrolls from one widget top to the next. ----
        int cols = info.Full ? 1 : 4;   // step 1: a screen is always 4 columns; WIDTH = quarters
        float cw = (aw - (cols - 1) * g) / cols, chh = u * (info.Tiles.Count > 0 ? 2.4f : 5f);   // + ADD APP: the mockup's 2.4 (5 on an empty screen)
        var colY = new float[cols];
        (float X, float Y) Put(int wc, float ht)
        {
            int bc = 0; float by = float.MaxValue;
            for (int c = 0; c + wc <= cols; c++)
            {
                float yy = 0; for (int k = 0; k < wc; k++) yy = Math.Max(yy, colY[c + k]);
                if (yy < by - 0.5f) { by = yy; bc = c; }
            }
            for (int k = 0; k < wc; k++) colY[bc + k] = by + ht + g;
            return (ax + bc * (cw + g), by);
        }
        var spots = new List<(int I, float X, float Y, float Wd, float Ht)>();
        for (int i = 0; i < info.Tiles.Count && (!info.Full || i == 0); i++)
        {
            var t = info.Tiles[i];
            int wc = info.Full ? 1 : Math.Min(t.W, cols);
            float ht = info.Full ? ah : NeedH(i, wc * cw + (wc - 1) * g);   // proof 26g: always as tall as its rows
            if (HasFullGraph(i)) ht = Math.Max(ht, ah);   // card 4: graph HEIGHT FULL = the screen's height
            var (px, py) = Put(wc, ht);
            spots.Add((i, px, py, wc * cw + (wc - 1) * g, ht));
        }
        // step 1: ADD TILE always shows, under the lowest column(s) - across every column when they are level
        (float X, float Y)? addSpot = null;
        float addW = cw;
        if (!bare && !info.Full)
        {
            float lo = colY.Min();
            int c0 = Array.FindIndex(colY, c => c <= lo + 0.5f), nc = 0;
            while (c0 + nc < cols && colY[c0 + nc] <= lo + 0.5f) nc++;
            addW = nc * cw + (nc - 1) * g;
            addSpot = Put(nc, chh);
        }
        float totalH = Math.Max(0, colY.Max() - g);
        // the wheel scrolls one widget row at a time
        float step = fpx * 1.7f;
        int maxScroll = Math.Max(0, (int)Math.Ceiling((totalH - ah) / step));
        int scroll = Math.Clamp(AnyScreen.ScrollOf(key), 0, maxScroll);
        // EDIT LAYOUT: bring the selected widget's top into view when it is off screen
        if (layoutMode && selected >= 0 && spots.FirstOrDefault(sp => sp.I == selected) is { Wd: > 0 } sel
            && (sel.Y + u * 3 < scroll * step || sel.Y > scroll * step + ah - u * 3))
            scroll = Math.Clamp((int)(sel.Y / step), 0, maxScroll);
        AnyScreen.SetScroll(key, scroll);
        float sy = scroll * step;
        float headH = u * 0.45f * 0.6f + u * HeadK;
        // a widget's place on screen: null when off screen. Cut at the bottom it shows fewer rows; scrolled past at the
        // top it starts at the screen top with its title, skipping the rows above (Skip)
        (float Y, float H, int Skip)? OnScreen(float cy, float ch)
        {
            // drawn whole where it is: the widget area clips it, so a widget slides under the header and the footer
            if (Math.Min(cy + ch, sy + ah) <= Math.Max(cy, sy)) return null;
            return (ay + cy - sy, ch, 0);
        }

        int tileBtns = btns.Count;
        batch.ScissorPush(new BoundingBox2I(new Vector2I((int)MathF.Floor(_ox), (int)MathF.Floor(ay + _oy)), new Vector2I((int)MathF.Ceiling(W + _ox), (int)MathF.Ceiling(ay + ah + _oy))));
        _cullY0 = ay - 2; _cullY1 = ay + ah + 2;   // skip shapes outside the widget area (long lists)
        foreach (var (i, x, cy, w, ch) in spots)
        {
            if (OnScreen(cy, ch) is not { } os) continue;
            float y = os.Y, h = os.H;
            DrawTile(i, x, y, w, h, info.Full, os.Skip);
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
                if (!info.Full && !bare) btns.Add(new AnyScreen.Btn("info:zoom:" + i, x / W, y / H, w / W, h / H));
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
        batch.ScissorPop();
        _cullY0 = _cullY1 = 0;
        if (info.Full && info.Tiles.Count == 0)
        {
            bool hov = v.Hover == "info:page:add";
            Fill(batch, ax, ay, aw, ah, hov ? Line : Panel);
            Plus(W / 2, ay + ah * 0.42f, Math.Min(aw, ah) * 0.25f, hov ? Hover : Muted);
            TextFit(batch, font, "CHOOSE WHAT THIS SCREEN SHOWS", W / 2, ay + ah * 0.68f, u, hov ? Hover : Muted, aw, 1);
            btns.Add(new AnyScreen.Btn("info:page:add", ax / W, ay / H, aw / W, ah / H));
        }
        // ---- step 2: the right-click menu on a widget (from the mockup): name, WIDTH, LOOK, PER ROW, EDIT SETTINGS,
        // LEFT | RIGHT, REMOVE. It stays open while used; its buttons go first in the hit list so they win over the widgets ----
        if (!bare && !info.Full && page == "" && AnyScreen.MenuOf(key) is { } mn && mn.I >= 0 && mn.I < info.Tiles.Count)
        {
            int i = mn.I, first = btns.Count;
            var t = info.Tiles[i];
            var d = i < info.Data.Count ? info.Data[i] : null;
            bool isCount = t.Kind == "count", gg = Charts(t) && t.Has("graph"), ga = Charts(t) && t.Has("gauge") && !gg, gn = Charts(t) && t.Has("number") && !gg && !ga;
            bool ctl = WidgetKinds.IsButtons(t.Kind);
            var wv = d != null && Charts(t) ? ValuesOf(t, d) : new List<WVal>();   // card 4: the widget's values, each in its LOOK
            int nv = (ga || gg || gn) && wv.Count > 0 ? BandsOf(t, wv).Max(b => b.Vals.Count) : 6, perNow = ctl ? BtnPer(t) : PerRow(t, ga || gg || gn ? nv : 99, ga || gn);
            // step 3: what was right-clicked - the widget, its header ("*title") or one value
            string K = mn.K;
            bool onWidget = K == "", onTitle = K == "*title", onVal = !onWidget && !onTitle;
            // the widget's values (keys + own names), as its list or its gauges draw them
            var vals = new List<(string Key, string Name, string Reading)>();
            if (d != null)
            {
                if (Charts(t)) vals.AddRange(wv.Select(vv => (vv.Key, vv.Name.Trim(), vv.Reading)));
                else if (isCount) vals.AddRange(d.Items.Where(it => !t.IsHidden(it.Id)).Select(it => (InfoTile.Key(it.Id), it.Name, "")));
                else vals.AddRange((d.Machines ?? new()).Where(r => Shown(t, r.Id)).Select(r => (InfoTile.Key(r.Id != "" ? r.Id : r.Name), r.Name, r.State)));
            }
            string ReadingOf(string kk) => vals.FirstOrDefault(x => x.Key == kk).Reading ?? "";
            var keys = onVal ? new List<string> { K } : onWidget ? vals.Select(x => x.Key).ToList() : new();
            // what was clicked decides the menu (Rikki 2026-12-14): a value or button gets only its own options (THIS VALUE,
            // SHOW, COLOUR, HIDE); the widget and its header get the widget's (title, WIDTH, LOOK, PER ROW, graphs, moves)
            bool parent = !onVal;
            var sheet = WidgetKinds.Of(t.Kind);   // the same options as the settings page (WidgetKinds.cs)
            // card 4: one value's own LOOK (ROW / GAUGE / NUMBER / GRAPH, only what it can be; the arrow = the widget's again)
            int vi = onVal ? wv.FindIndex(vv => vv.Key == K) : -1;
            bool hasStyle = vi >= 0, anyGraph = wv.Any(vv => StyleIn(t, vv) == 'k');   // any graph: TIME and HEIGHT
            char lookOf = vi >= 0 ? StyleIn(t, wv[vi]) : gg ? 'k' : ga ? 'g' : gn ? 'n' : 'r';
            bool hasPer = parent && sheet.Has(WidgetOption.PerRow), hasShow = keys.Count > 0 && lookOf != 'k' && !ctl && t.Kind != "mjob", hasCol = !onWidget, hideBtn = onVal;
            // SCALE (0 - MAX or - 0 +) only for a value that can go below zero (Rikki: show what makes sense)
            bool hasScale = hasShow && keys.Any(kk => ReadingOf(kk).TrimStart() is ['-' or '+', ..]);
            // ITEM COUNT: a counter's menu sets its grid-wide QUOTA (MIN) and MAX; its name is the item's (not renamed)
            string? qItem = isCount && onVal ? d?.Items.FirstOrDefault(it => InfoTile.Key(it.Id) == K)?.Id : null;
            bool hasQuota = qItem != null;
            bool hasLook = sheet.Has(WidgetOption.ChartLook);   // buttons have their own LOOK
            // this menu is for look and feel (card 2, Rikki); two data choices sit here on purpose: BLOCK MONITOR's SHOW
            // fields and an ITEM COUNT row's QUOTA (Rikki asked for both)
            var fields = t.Kind == "monitor" ? Hooks.MonFields : t.Kind == "mjob" ? Hooks.JobParts : null;
            bool hasFields = parent && fields != null, hasJobLook = parent && t.Kind == "mjob";   // ACTIVE RECIPE: LAYOUT + SHOW parts
            bool hasPickLook = parent && t.Kind == "mpick";   // PRODUCT PICKER: LAYOUT BUTTONS / CHOOSE
            bool hasFormat = parent && t.Kind == "clock";   // 24 H / 12 H
            int sections = (parent ? 1 + (hasLook || ctl ? 1 : 0) + (anyGraph && !ctl ? 2 : 0) : 0) + (hasStyle ? (lookOf == 'k' ? 2 : 1) : 0) + (hasFields ? 1 : 0) + (hasJobLook ? 1 : 0) + (hasPickLook ? 1 : 0) + (hasFormat ? 1 : 0) + (hasPer ? 1 : 0) + (hasShow ? 2 : 0) + (hasScale ? 1 : 0) + (hasCol ? 1 : 0) + (hasQuota ? 1 : 0);   // SHOW + SCALE + WARN ZONES
            // too tall for the screen: only the name stays on top; everything below it (settings and actions) scrolls
            // with the wheel, one row at a time - the text keeps its size
            float q = u * 0.95f, avail = H - 2 * m;   // it may sit over the screen's header too
            var chartKeys = d != null && !isCount ? ChartValues(t.Kind, d).Select(cv => cv.Id).ToHashSet() : new HashSet<string>();
            int hidN = t.HiddenIds.Count(id => (d?.Machines ?? new()).Any(r => r.Id == id) || chartKeys.Contains(id) || (isCount && d!.Items.Any(it => it.Id == id)));   // SHOW n HIDDEN (mockup)
            int units = sections + 1 + (parent ? 2 : 0) + (hideBtn ? 1 : 0) + (hidN > 0 ? 1 : 0);   // the settings, then EDIT SETTINGS (+ the widget's LEFT | RIGHT, REMOVE; a value's HIDE)
            float FixedH(float qq) => qq * 0.4f + qq * 1.75f + qq * 0.6f;
            float UnitH(int k, float qq) => k < sections ? qq * 2.45f : k == sections ? qq * 0.3f + qq * 1.75f : qq * 1.75f;
            float SumH(int a, int b, float qq) { float s = 0; for (int k = a; k < b; k++) s += UnitH(k, qq); return s; }
            // too tall: shrink toward the mockup's size (0.72 text heights) before it has to scroll
            { float full = FixedH(q) + SumH(0, units, q); if (full > avail) q = Math.Max(u * 0.72f, q * avail / full); }
            int minU = Math.Min(units, 2);
            if (FixedH(q) + SumH(0, minU, q) > avail) q *= avail / (FixedH(q) + SumH(0, minU, q));   // only if even 2 rows do not fit
            float totalU = SumH(0, units, q), area = Math.Min(totalU, avail - FixedH(q));
            int maxFirst = 0;
            while (maxFirst < units - 1 && SumH(maxFirst, units, q) > area + 0.01f) maxFirst++;
            int firstSec = Math.Max(0, Math.Min(AnyScreen.MenuScrollOf(key), maxFirst));
            AnyScreen.SetMenuScroll(key, firstSec);
            var shownU = new bool[units];
            { float acc = 0; for (int k = firstSec; k < units && acc + UnitH(k, q) <= area + 0.01f; k++) { shownU[k] = true; acc += UnitH(k, q); } }
            int secIdx = 0;
            bool Vis() => shownU[secIdx++];
            float mw = Math.Min(q * 12, W - 2 * m), ih = q * 1.75f, chipH = q * 1.55f, mh = FixedH(q) + area;
            // Max(lo, Min(v, hi)), not Math.Clamp: a menu that exactly fills the screen makes hi a hair under lo (it threw)
            float mx = Math.Max(m, Math.Min((float)mn.U * W, W - mw - m)), my = Math.Max(m, Math.Min((float)mn.V * H, H - mh - m));
            float bd = Math.Max(1.5f, q * 0.1f);
            {
                // the mockup's cut corners: top right and bottom left
                float n = q * 0.9f, n2 = Math.Max(0, n - bd * 0.6f);
                Poly(batch, Accent, new Vector2(mx, my), new Vector2(mx + mw - n, my), new Vector2(mx + mw, my + n), new Vector2(mx + mw, my + mh), new Vector2(mx + n, my + mh), new Vector2(mx, my + mh - n));
                float mfx = mx + bd, mfy = my + bd, mfw = mw - 2 * bd, mfh = mh - 2 * bd;
                Poly(batch, Panel, new Vector2(mfx, mfy), new Vector2(mfx + mfw - n2, mfy), new Vector2(mfx + mfw, mfy + n2), new Vector2(mfx + mfw, mfy + mfh), new Vector2(mfx + n2, mfy + mfh), new Vector2(mfx, mfy + mfh - n2));
            }
            float colX = mx, colWo = mw;
            float iy = my + q * 0.4f, ix = colX + q * 0.6f, iw = colWo - q * 1.2f;
            void MBtn(string id, float bx, float by, float bw, float bh, string label, bool on, ColorSRGB? col = null)
            {
                string mid = "info:m:" + id;
                bool hov = v.Hover == mid;
                // the mockup's chip: an outline (accent when picked) with cut corners, the picked one filled
                float ew = Math.Max(1.5f, q * (hov ? 0.12f : 0.08f));
                if (sk.Decor == Decor.Belter) CutBox(bx, by, bw, bh, q * 0.4f, on ? Accent : Bg, hov ? Hover : on ? Accent : Line, ew);
                else { Fill(batch, bx, by, bw, bh, hov ? Hover : on ? Accent : Line); Fill(batch, bx + ew, by + ew, bw - 2 * ew, bh - 2 * ew, on ? Accent : Bg); }
                var tcol = on ? Bg : hov ? Hover : col ?? Txt;
                if (label.StartsWith("@")) MIcon(label[1..], bx + bw / 2, by + bh / 2, Math.Min(bh * 0.62f, q * 1.15f), tcol);
                else
                {
                    TextFit(batch, font, label, bx + bw / 2, by + (bh - q * 0.85f) / 2, q * 0.85f, tcol, bw * 0.88f, 1);
                    // bold, as the mockup (text drawn twice, a hair apart)
                    TextFit(batch, font, label, bx + bw / 2 + Math.Max(1, q * 0.05f), by + (bh - q * 0.85f) / 2, q * 0.85f, tcol, bw * 0.88f, 1);
                }
                btns.Add(new AnyScreen.Btn(mid, bx / W, by / H, bw / W, bh / H));
            }
            // the mockup's LOOK icons, centred on (cx, cy), s across
            void MIcon(string name, float cx, float cy, float s, ColorSRGB c)
            {
                float x0 = cx - s / 2, y0 = cy - s / 2, lw2 = Math.Max(1.5f, s * 0.1f);
                switch (name)
                {
                    case "tiles":
                        float hs = s * 0.44f;
                        Fill(batch, x0, y0, hs, hs, c); Fill(batch, x0 + s - hs, y0, hs, hs, c);
                        Fill(batch, x0, y0 + s - hs, hs, hs, c); Fill(batch, x0 + s - hs, y0 + s - hs, hs, hs, c);
                        break;
                    case "list":
                        Fill(batch, x0, y0 + s * 0.12f, s * 0.38f, lw2, c); Fill(batch, x0 + s * 0.5f, y0 + s * 0.12f, s * 0.5f, lw2, c);
                        Fill(batch, x0, y0 + s * 0.37f, s, lw2, c);
                        Fill(batch, x0, y0 + s * 0.62f, s * 0.38f, lw2, c); Fill(batch, x0 + s * 0.5f, y0 + s * 0.62f, s * 0.5f, lw2, c);
                        Fill(batch, x0, y0 + s * 0.87f, s * 0.6f, lw2, c);
                        break;
                    case "compact":
                        for (int r2 = 0; r2 < 2; r2++)
                        {
                            float yy2 = y0 + s * (0.28f + r2 * 0.3f);
                            Fill(batch, x0, yy2, s * 0.28f, s * 0.14f, c); Fill(batch, x0 + s * 0.36f, yy2, s * 0.28f, s * 0.14f, c);
                            if (r2 == 0) Fill(batch, x0 + s * 0.72f, yy2, s * 0.28f, s * 0.14f, c);
                        }
                        break;
                    case "gauge":
                        Arc(cx, cy + s * 0.15f, s * 0.38f, s * 0.38f + lw2, MathF.PI * 0.8f, MathF.PI * 2.2f, c);
                        Poly(batch, c, new Vector2(cx - lw2 / 2, cy + s * 0.15f), new Vector2(cx + s * 0.18f - lw2 / 2, cy - s * 0.1f), new Vector2(cx + s * 0.18f + lw2 / 2, cy - s * 0.1f + lw2), new Vector2(cx + lw2 / 2, cy + s * 0.15f + lw2));
                        break;
                    case "graph":
                    {
                        Fill(batch, x0, y0 + s * 0.92f, s, lw2, c);
                        var pts = new[] { (0f, 0.7f), (0.25f, 0.4f), (0.45f, 0.55f), (0.7f, 0.2f), (1f, 0.35f) };
                        for (int k2 = 1; k2 < pts.Length; k2++)
                        {
                            float xa = x0 + s * pts[k2 - 1].Item1, ya = y0 + s * pts[k2 - 1].Item2, xb = x0 + s * pts[k2].Item1, yb = y0 + s * pts[k2].Item2;
                            Poly(batch, c, new Vector2(xa, ya - lw2 / 2), new Vector2(xb, yb - lw2 / 2), new Vector2(xb, yb + lw2 / 2), new Vector2(xa, ya + lw2 / 2));
                        }
                        break;
                    }
                    case "reset":   // a circle arrow: back to the widget's LOOK
                    {
                        float rr = s * 0.4f;
                        Arc(cx, cy, rr - lw2, rr, MathF.PI * 0.6f, MathF.PI * 2.25f, c);
                        float rax = cx + rr * MathF.Cos(MathF.PI * 2.25f), ray = cy + rr * MathF.Sin(MathF.PI * 2.25f), rah = s * 0.22f;
                        Poly(batch, c, new Vector2(rax - rah, ray - rah * 0.2f), new Vector2(rax + rah * 0.6f, ray - rah * 0.6f), new Vector2(rax + rah * 0.1f, ray + rah * 0.9f));
                        break;
                    }
                    default:   // number
                        TextFit(batch, font, "#", cx, cy - s * 0.5f, s, c, s * 2, 1);
                        break;
                }
            }
            void Item(string id, string label, ColorSRGB col, int align = 0)
            {
                string mid = "info:m:" + id;
                bool hov = v.Hover == mid;
                if (hov) Fill(batch, colX + bd, iy, colWo - 2 * bd, ih, Line);
                TextFit(batch, font, label, align == 1 ? colX + colWo / 2 : ix, iy + (ih - q * 0.85f) / 2, q * 0.85f, hov ? Hover : col, iw, align);
                TextFit(batch, font, label, (align == 1 ? colX + colWo / 2 : ix) + Math.Max(1, q * 0.05f), iy + (ih - q * 0.85f) / 2, q * 0.85f, hov ? Hover : col, iw, align);   // bold
                btns.Add(new AnyScreen.Btn(mid, (colX + bd) / W, iy / H, (colWo - 2 * bd) / W, ih / H));
                iy += ih;
            }
            void Chips(string label, (string Id, string Text, bool On)[] opts)
            {
                if (!Vis()) return;   // scrolled out of the menu
                TextFit(batch, font, label, ix, iy + q * 0.1f, q * 0.6f, Muted, iw);
                iy += q * 0.9f;
                float cg = q * 0.3f, cw2 = (iw - (opts.Length - 1) * cg) / opts.Length;
                for (int k = 0; k < opts.Length; k++) MBtn(opts[k].Id, ix + k * (cw2 + cg), iy, cw2, chipH, opts[k].Text, opts[k].On);
                iy += chipH;
            }
            // the name: click and type - the widget's title, or this value's own name (empty = its own again)
            if (isCount && onVal)
            {
                // a counter is named after its item: no rename (Rikki)
                string own = vals.FirstOrDefault(x => x.Key == K).Name ?? K;
                TextFit(batch, font, own.ToUpperInvariant(), ix, iy + (ih - q * 0.95f) / 2, q * 0.95f, Accent, iw);
                Fill(batch, colX + bd, iy + ih - Math.Max(1, q * 0.06f), colWo - 2 * bd, Math.Max(1, q * 0.06f), Line);
                iy += ih;
            }
            else
            {
                string field = onVal ? $"vname:{i}:{K}" : $"title:{i}", mid = "info:m:info:type:" + field;
                bool typing = AnyScreen.TypeFieldOf(key) == field, hov = v.Hover == mid;
                string own = onVal ? t.NameOf(K) ?? vals.FirstOrDefault(x => x.Key == K).Name ?? K : t.Title != "" ? t.Title : t.Has("nohead") ? "" : InfoLabel(t.Kind);
                string shown = typing ? AnyScreen.TypeBuf + "_" : own;
                if (!typing && own == "") { shown = "NO NAME = NO HEADER"; }
                TextFit(batch, font, shown.ToUpperInvariant(), ix, iy + (ih - q * 0.95f) / 2, q * 0.95f, typing || hov ? Hover : Accent, iw);
                Fill(batch, colX + bd, iy + ih - Math.Max(1, q * 0.06f), colWo - 2 * bd, Math.Max(1, q * 0.06f), typing ? Accent : Line);
                btns.Add(new AnyScreen.Btn(mid, (colX + bd) / W, iy / H, (colWo - 2 * bd) / W, ih / H));
                iy += ih;
            }
            float secTop = my + q * 0.4f + ih;
            if (parent) Chips("WIDTH", Enumerable.Range(1, 4).Select(n => ($"info:do:setw:{i}:{n}", n == 4 ? "FULL" : n.ToString(), t.W == n)).ToArray());
            if (hasFormat) Chips("FORMAT", new[] { (t.Has("h12") ? $"info:do:flag:{i}:h12" : "info:do:noop", "24 H", !t.Has("h12")), (!t.Has("h12") ? $"info:do:flag:{i}:h12" : "info:do:noop", "12 H", t.Has("h12")) });
            if (parent && ctl)
            {
                bool bl = t.Has("blist"), bc = t.Has("bcomp");
                Chips("LOOK", new[] { ($"info:do:blook:{i}:tiles", "@tiles", !bl && !bc), ($"info:do:blook:{i}:list", "@list", bl), ($"info:do:blook:{i}:compact", "@compact", bc) });
            }
            if (parent && hasLook && !ctl) Chips("LOOK", new[] { ($"info:do:vis:{i}:list", "@list", !gg && !ga && !gn), ($"info:do:vis:{i}:gauge", "@gauge", ga), ($"info:do:vis:{i}:number", "@number", gn), ($"info:do:vis:{i}:graph", "@graph", gg) });
            if (hasStyle)
            {
                var wvK = wv[vi];
                var looks = new List<(string Id, string Text, bool On)> { ($"info:do:val:{i}:{K}:style=r", "@list", lookOf == 'r') };
                if (wvK.Frac != null) looks.Add(($"info:do:val:{i}:{K}:style=g", "@gauge", lookOf == 'g'));
                looks.Add(($"info:do:val:{i}:{K}:style=n", "@number", lookOf == 'n'));
                if (wvK.History) looks.Add(($"info:do:val:{i}:{K}:style=k", "@graph", lookOf == 'k'));
                looks.Add(($"info:do:val:{i}:{K}:style=", "@reset", t.StyleOf(K) == null));   // the widget's LOOK again
                Chips("THIS VALUE", looks.ToArray());
                if (lookOf == 'k')   // this graph's own HEIGHT (the widget's HEIGHT is the default)
                {
                    int tl = TallOf(t, wvK);
                    Chips("HEIGHT", new[] { ($"info:do:val:{i}:{K}:gh=1", "1", tl == 1), ($"info:do:val:{i}:{K}:gh=2", "2", tl == 2),
                        ($"info:do:val:{i}:{K}:gh=3", "3", tl == 3), ($"info:do:val:{i}:{K}:gh=f", "FULL", tl == 4) });
                }
            }
            if (hasPickLook) Chips("LAYOUT", new[] { ($"info:do:plook:{i}:buttons", "BUTTONS", !t.Has("pchoose")), ($"info:do:plook:{i}:choose", "CHOOSE", t.Has("pchoose")) });
            if (hasJobLook) Chips("LAYOUT", new[] { ($"info:do:jlook:{i}:line", "LINE", t.Has("jline")), ($"info:do:jlook:{i}:card", "CARD", !t.Has("jline") && !t.Has("jicon")), ($"info:do:jlook:{i}:icon", "ICON", t.Has("jicon")) });
            if (hasFields) Chips("SHOW", fields!.Select(f => ($"info:do:flag:{i}:{f.Flag}", f.Label, f.Default ? !t.Has(f.Flag) : t.Has(f.Flag))).ToArray());
            if (parent && anyGraph && !ctl) Chips("TIME", new[] { ($"info:do:range:{i}:rlive", "LIVE", t.Has("rlive")), ($"info:do:range:{i}:r15", "15 MIN", !t.Has("rlive") && !t.Has("r1h")), ($"info:do:range:{i}:r1h", "1 H", t.Has("r1h")) });   // a graph's time range
            if (parent && anyGraph && !ctl && !(hasStyle && lookOf == 'k')) Chips("HEIGHT  //  ALL GRAPHS", new[] { ($"info:do:gh:{i}:", "1", GraphTall(t) == 1 && !t.Has("ghfull")), ($"info:do:gh:{i}:gh2", "2", t.Has("gh2")),
                ($"info:do:gh:{i}:gh3", "3", t.Has("gh3")), ($"info:do:gh:{i}:ghfull", "FULL", t.Has("ghfull")) });
            if (hasPer) Chips("PER ROW", Enumerable.Range(1, Math.Min(6, Math.Max(nv, perNow))).Select(n => ($"info:do:per:{i}:{n}", n.ToString(), n == perNow)).ToArray());
            if (hasCol && Vis())
            {
                // COLOUR: the value's (or the header's) own colour; AUTO = the theme's
                TextFit(batch, font, onTitle ? "HEADER COLOUR" : ctl ? "BUTTON COLOUR" : "COLOUR", ix, iy + q * 0.1f, q * 0.6f, Muted, iw);
                iy += q * 0.9f;
                var cur = t.ColorOf(K);
                float cg = q * 0.25f, sw2 = (iw - (ValueColours.Length - 1) * cg) / ValueColours.Length;
                for (int k = 0; k < ValueColours.Length; k++)
                {
                    var (cn, rgb) = ValueColours[k];
                    string mid = $"info:m:info:do:val:{i}:{K}:col={(rgb is { } c0 ? c0.ToString("x6") : "")}";
                    float sx = ix + k * (sw2 + cg);
                    bool picked = cur == rgb, hov = v.Hover == mid;
                    Fill(batch, sx, iy, sw2, chipH, picked || hov ? Txt : Line);
                    float e = Math.Max(1.5f, q * (picked ? 0.18f : 0.08f));
                    Fill(batch, sx + e, iy + e, sw2 - 2 * e, chipH - 2 * e, rgb is { } c1 ? Hex(c1) : Accent);
                    if (rgb == null)
                    {
                        float ex = sx + e, ey = iy + e, ew = sw2 - 2 * e, eh = chipH - 2 * e, sw3 = ew * 0.12f;
                        Poly(batch, Bg, new Vector2(ex + ew * 0.5f - sw3, ey + eh), new Vector2(ex + ew - sw3, ey), new Vector2(ex + ew + sw3 - sw3, ey), new Vector2(ex + ew * 0.5f + sw3, ey + eh));
                    }
                    btns.Add(new AnyScreen.Btn(mid, sx / W, iy / H, sw2 / W, chipH / H));
                }
                iy += chipH;
            }
            if (hasQuota && Vis())
            {
                // QUOTA: MIN (the grid's wanted amount, red below it) and MAX - click and type, or wheel up / down over MIN
                TextFit(batch, font, "QUOTA (WHOLE GRID)  //  MIN  ·  MAX", ix, iy + q * 0.1f, q * 0.6f, Muted, iw);
                iy += q * 0.9f;
                float cg = q * 0.3f, fw = (iw - cg) / 2;
                foreach (var (fk, word, k2) in new[] { ($"quota:{i}:{qItem}", "MIN", 0), ($"qmax:{i}:{qItem}", "MAX", 1) })
                {
                    string mid = "info:m:info:type:" + fk;
                    float fx2 = ix + k2 * (fw + cg);
                    bool typing = AnyScreen.TypeFieldOf(key) == fk, hov = v.Hover == mid;
                    double qv = info.Quotas != null && info.Quotas.TryGetValue(k2 == 0 ? qItem! : "max." + qItem, out var qq) ? qq : 0;
                    string txt = typing ? AnyScreen.TypeBuf + "_" : qv > 0 ? $"{word} {Amount(qv)}" : $"NO {word}";
                    float ew = Math.Max(1.5f, q * (hov || typing ? 0.12f : 0.08f));
                    if (sk.Decor == Decor.Belter) CutBox(fx2, iy, fw, chipH, q * 0.4f, Bg, typing || hov ? Hover : Line, ew);
                    else { Fill(batch, fx2, iy, fw, chipH, typing || hov ? Hover : Line); Fill(batch, fx2 + ew, iy + ew, fw - 2 * ew, chipH - 2 * ew, Bg); }
                    TextFit(batch, font, txt, fx2 + fw / 2, iy + (chipH - q * 0.85f) / 2, q * 0.85f, typing || hov ? Hover : qv > 0 ? Txt : Muted, fw * 0.88f, 1);
                    btns.Add(new AnyScreen.Btn(mid, fx2 / W, iy / H, fw / W, chipH / H));
                }
                iy += chipH;
            }
            if (hasShow)
            {
                // SHOW: name, number, unit, % and the bar (list) or dial (gauge) - one value, or every value of the widget
                string ks = string.Join(",", keys);
                var parts = new List<(char P, string Label)> { ('T', "TXT"), ('N', "#"), ('U', "UNIT"), ('P', "%") };
                if (lookOf == 'g') parts.Add(('D', "DIAL")); else if (lookOf == 'r') { parts.Add(('B', "BAR")); parts.Add(('L', ". . .")); }
                Chips(onWidget ? "SHOW  //  ALL VALUES" : "SHOW", parts.Select(pp =>
                {
                    bool on = keys.All(kk => t.Shows(kk, pp.P));
                    return ($"info:do:val:{i}:{ks}:{(on ? "off" : "on")}={pp.P}", pp.Label, on);
                }).ToArray());
                // step 4: SCALE (0 - MAX or - 0 +; it starts from the reading: signed = centred) and WARN ZONES
                bool cAll = keys.All(kk => t.Centred(kk, ReadingOf(kk))), zAll = keys.All(kk => !t.Centred(kk, ReadingOf(kk)));
                if (hasScale) Chips("SCALE", new[] { ($"info:do:val:{i}:{ks}:scale=Z", "0 - MAX", zAll), ($"info:do:val:{i}:{ks}:scale=C", "-  0  +", cAll) });
                Chips("WARN ZONES", new[] { ($"info:do:val:{i}:{ks}:zone=N", "NONE", keys.All(kk => t.ZoneOf(kk) == 'N')),
                    ($"info:do:val:{i}:{ks}:zone=H", cAll ? "OUTER" : "HIGH", keys.All(kk => t.ZoneOf(kk) == 'H')),
                    ($"info:do:val:{i}:{ks}:zone=L", cAll ? "MID" : "LOW", keys.All(kk => t.ZoneOf(kk) == 'L')) });
            }
            void Rule() { iy += q * 0.3f; Fill(batch, colX + bd, iy - q * 0.15f, colWo - 2 * bd, Math.Max(1, q * 0.06f), Line); }
            // C1: a button's menu can hide it (SHOW again from the widget's settings list)
            if (hideBtn && Vis()) { Rule(); Item($"info:do:item:{i}:{qItem ?? (d?.Machines ?? new()).FirstOrDefault(r => InfoTile.Key(r.Id) == K)?.Id ?? K}", ctl ? "HIDE THIS BUTTON" : "HIDE THIS VALUE", Txt); }
            if (hidN > 0 && Vis()) { if (!hideBtn) Rule(); Item($"info:do:unhide:{i}", $"SHOW {hidN} HIDDEN", Txt); }
            if (Vis())
            {
                if (!hideBtn && hidN == 0) Rule();
                Item($"info:page:set:{i}", "EDIT SETTINGS", Txt);
            }
            if (parent && Vis())
            {
                float hw = (colWo - 2 * bd) / 2;
                foreach (var (dir, label, al, ok2) in new[] { (-1, "< LEFT", 0, i > 0), (1, "RIGHT >", 2, i < info.Tiles.Count - 1) })
                {
                    float bx = dir < 0 ? colX + bd : colX + bd + hw;
                    string mid = $"info:m:info:do:move:{i}:{dir}";
                    bool hov = ok2 && v.Hover == mid;
                    if (hov) Fill(batch, bx, iy, hw, ih, Line);
                    TextFit(batch, font, label, al == 0 ? bx + q * 0.6f : bx + hw - q * 0.6f, iy + (ih - q * 0.85f) / 2, q * 0.85f, !ok2 ? Line : hov ? Hover : Txt, hw - q, al);
                    if (ok2) btns.Add(new AnyScreen.Btn(mid, bx / W, iy / H, hw / W, ih / H));
                }
                iy += ih;
            }
            bool armed = AnyScreen.AskOf(key) == $"info:do:del:{i}";
            if (parent && Vis()) Item(armed ? $"info:do:del:{i}" : $"ask:info:do:del:{i}", armed ? "CONFIRM REMOVE" : "REMOVE", Bad);
            if (area < totalU - 0.01f)
            {
                // scroll bar: where the shown rows sit among all of them
                float thumb = Math.Max(q, area * area / totalU);
                Fill(batch, mx + mw - bd - q * 0.3f, secTop, q * 0.18f, area, Line);
                Fill(batch, mx + mw - bd - q * 0.3f, secTop + (area - thumb) * firstSec / Math.Max(1, maxFirst), q * 0.18f, thumb, Accent);
            }
            // the menu's own area: a press on its background does nothing (it does not close it)
            btns.Add(new AnyScreen.Btn("info:m:shield", mx / W, my / H, mw / W, mh / H));
            var mine = btns.GetRange(first, btns.Count - first);
            btns.RemoveRange(first, btns.Count - first);
            btns.InsertRange(0, mine);
        }
        // scroll bar when the tiles run past the screen
        if (totalH > ah + 0.5f)
        {
            float bx = W - m * 0.7f, th = Math.Max(ah * ah / totalH, rowH);
            Fill(batch, bx, ay, m * 0.4f, ah, Panel);
            Fill(batch, bx, ay + (ah - th) * Math.Clamp(sy / (totalH - ah), 0, 1), m * 0.4f, th, Line);
        }
        if (!bare && page == "" && AnyScreen.PopOf(key) is { } pop && pop < info.Data.Count && info.Tiles[pop].Kind is "mpick" or "mjob") ProductPopup(pop);

        // ---- the product pop-up (Rikki 2026-12-15): PRODUCT PICKER's CHOOSE button or ACTIVE RECIPE's big icon opens the
        // product grid over the screen (ProductGrid.cs, the terminal page's grid). QUEUE mode: a pick adds and it stays
        // open; ASSIGN mode: a pick assigns and it closes. While it is open only its own buttons can be pressed ----
        void ProductPopup(int pi)
        {
            var rows = info.Data[pi].Machines ?? new();
            bool assign = rows.FirstOrDefault(r => r.Id == "cur")?.Product == "ASSIGN";
            var products = rows.Where(r => r.Id.StartsWith("p.")).ToList();
            btns.Clear();
            Fill(batch, 0, y0, W, H - y0, new ColorSRGB(Bg, 0.75f));   // dim the dashboard behind it
            float px0 = m, py0 = y0 + m, pw = W - 2 * m, ph = H - y0 - 2 * m, bd = Math.Max(2, u * 0.1f);
            Fill(batch, px0, py0, pw, ph, Accent);
            Fill(batch, px0 + bd, py0 + bd, pw - 2 * bd, ph - 2 * bd, Bg);
            // header: the mode and what a click does, CLOSE on the right
            float hy = py0 + u * 0.5f, cwd = TextW(font, "CLOSE", u * 0.85f) + u * 1.2f;
            TextFit(batch, font, assign ? "ASSIGN MODE" : "QUEUE MODE", px0 + u * 0.7f, hy, u, Accent, pw * 0.3f);
            string how = assign ? "CLICK A PRODUCT TO ASSIGN IT" : "CLICK ADDS ONE  ·  CTRL x10  ·  SHIFT x100  ·  CTRL + RIGHT CLICK REMOVES";
            TextFit(batch, font, how, px0 + pw * 0.3f, hy + u * 0.15f, u * 0.7f, Muted, pw * 0.7f - cwd - u * 1.5f);
            float cx0 = px0 + pw - cwd - u * 0.6f;
            bool ch0 = v.Hover == "info:pop:close";
            Fill(batch, cx0, hy - u * 0.25f, cwd, u * 1.4f, ch0 ? Bad : Panel);
            TextFit(batch, font, "CLOSE", cx0 + cwd / 2, hy - u * 0.25f + u * 0.28f, u * 0.85f, ch0 ? Bg : Txt, cwd, 1);
            btns.Add(new AnyScreen.Btn("info:pop:close", cx0 / W, (hy - u * 0.25f) / H, cwd / W, u * 1.4f / H));
            // the grid, and under it the product under the pointer: its inputs (or its source)
            float gx = px0 + u * 0.7f, gy = hy + u * 1.6f, gw = pw - u * 1.4f, gh = py0 + ph - gy - u * 1.8f;
            string mode = assign ? "a" : "q";
            var tiles = products.Select(r => new ProductTile($"info:pop:{mode}:{pi}:{r.Id}", r.Name, r.ItemId,
                !assign && r.State.StartsWith('x') ? r.State : "", r.State == "ASSIGNED")).ToList();
            int hi = DrawProductGrid(batch, font, sk, v.Hover, btns, W, H, tiles, gx, gy, gw, gh, Math.Max(3, (int)(gw / (u * 6))), key + "|pop", u * 0.9f, m);
            if (products.Count == 0) TextFit(batch, font, "NO RECIPES", gx + gw / 2, gy + u, u, Muted, gw, 1);
            if (hi >= 0) TextFit(batch, font, products[hi].Name.ToUpperInvariant() + "  ·  " + products[hi].Detail, gx, py0 + ph - u * 1.4f, u * 0.75f, Txt, gw);
            // the pop-up's own area: a press on its background does nothing, a right click there does not close it
            btns.Add(new AnyScreen.Btn("info:pop:shield", px0 / W, py0 / H, pw / W, ph / H));
        }
    }
}
