using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Lcd;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Production.ItemConverters;
using Keen.Game2.Simulation.WorldObjects.Items;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Render.Contracts;
using Keen.VRage.UI.Shared;
using SE2Core;

namespace SE2Touchscreen.Game;

/// <summary>
/// the screen OS. Every "Themed: Info" screen runs it; one system per grid (its name is the grid's
/// name, its style is set once for the grid). Apps are dropped in: one class deriving from <see cref="OsApp"/>, found
/// by reflection at start - no list to edit. The OS shell (header, icons, access, style, home, pointer, typing,
/// scrolling, saving) is shared; an app only reads its data (server), handles its presses (server) and draws its
/// part of the screen (client).
///
/// To add an app: new file, <c>internal static partial class Hooks { private sealed class MyApp : OsApp { ... } }</c>.
/// Its saved settings are its own [section] of the screen's text (<see cref="OsText"/>). Buttons with id
/// "term:app:&lt;Id&gt;:&lt;action&gt;" arrive in <see cref="OsApp.Handle"/> on the server.
/// </summary>
internal static partial class Hooks
{
    private abstract class OsApp
    {
        public abstract string Id { get; }
        public abstract string Label { get; }
        /// <summary>Header icon order (left to right).</summary>
        public virtual int Order => 100;
        /// <summary>Only on plain LCD blocks (a production machine's screen keeps its machine pages).</summary>
        public virtual bool LcdOnly => true;
        /// <summary>Can a plain LCD use this app as its home?</summary>
        public virtual bool CanBeHome => true;
        /// <summary>Server: does this app show on this screen at all (SCREENS only on a cockpit's main display)?</summary>
        public virtual bool AppliesTo(Entity lcd, int surface) => true;

        /// <summary>Server, every scan: this app's data for the screen (null = none). Keep it cheap or cache it.</summary>
        public virtual IAppData? Read(Session server, Entity lcd, OsText text) => null;
        /// <summary>Server: a press "term:app:&lt;Id&gt;:&lt;action&gt;". Change <paramref name="text"/> to save; return true when changed.</summary>
        public virtual bool Handle(Session server, Entity lcd, OsText text, string action) => false;

        /// <summary>Client: draw everything below the OS header (body and footer).</summary>
        public abstract void Draw(OsDraw d);
        /// <summary>Client: the header icon, drawn as shapes in a square of side s; hole = the tile colour.</summary>
        public abstract void Icon(IDrawBatch b, float x, float y, float s, ColorSRGB c, ColorSRGB hole);
    }

    /// <summary>What an app draws with. Top = where the body starts (below the OS header).</summary>
    private sealed record OsDraw(IDrawBatch Batch, Font Font, float W, float H, float Top, PanelState St, AnyScreen.View V, Skin Sk,
                                 string Key, List<AnyScreen.Btn> Btns, IAppData? Data);

    private static List<OsApp>? _osApps;
    private static List<OsApp> OsAppList => _osApps ??= typeof(Hooks).GetNestedTypes(System.Reflection.BindingFlags.NonPublic)
        .Where(t => !t.IsAbstract && typeof(OsApp).IsAssignableFrom(t))
        .Select(t => (OsApp)Activator.CreateInstance(t, true)!).OrderBy(a => a.Order).ToList();
    private static OsApp? OsAppById(string id) => OsAppList.FirstOrDefault(a => a.Id == id);

    // ---------------- server ----------------

    private static readonly string[] OsStyles = { "belter", "eros", "standard" };
    private static List<Entity> _allLcds = new();   // every LCD-carrying block (ScanPanels)
    private static readonly Dictionary<object, (int Lcds, int Off)> LcdCounts = new();   // per grid, cleared every scan

    /// <summary>A plain screen block: not a machine, not storage, not a vending machine. Only these get custom homes
    /// and are switched over by SET ALL SCREENS TO OS.</summary>
    private static bool IsPlainLcd(Entity e) =>
        Find<ItemConverterComponent>(e) == null && !e.Components.Any(c => c is InventoryComponent) && VendingLcdOf(e) == null;

    private static bool SameGridAs(Entity a, Entity b)
    {
        var ga = Find<CubeBlockComponent>(a)?.Grid;
        return ga != null && ga == Find<CubeBlockComponent>(b)?.Grid;
    }

    /// <summary>Screens that run the OS: the one themed content mode (Themed: Info).</summary>
    private static bool IsOsContent(byte content) => content == Skins.Offered;

    /// <summary>Makes one surface an OS screen in this style ("" = keep its own). Its old text stays in the save
    /// ([legacy]). False when it already is themed.</summary>
    private static bool MakeOsScreen(LcdMultiPanelComponent l, int surface, string style)
    {
        var state = l.GetSurfaceState(surface);
        if (Skins.IsThemed((byte)state.Content)) return false;
        var t = OsText.Parse(state.Text);
        if (style != "") t.Set("style", style);
        state.Content = (LcdPanelContent)Skins.Offered;
        state.Text = t.Serialize();
        l.SetSurfaceState(surface, in state);
        return true;
    }

    /// <summary>OS screens (any block) on this block's grid, with their text.</summary>
    private static IEnumerable<(Entity E, LcdMultiPanelComponent Lcd, int Surface)> OsScreensOnGrid(Entity lcd)
    {
        foreach (var e in _allLcds)
            if (SameGridAs(e, lcd))
                foreach (var ts in TaggedSurfaces(e))   // every screen of the block
                    if (IsOsContent((byte)ts.Lcd.GetSurfaceState(ts.Surface).Content)) yield return (e, ts.Lcd, ts.Surface);
    }

    // ---- grid-wide item quotas, kept in every OS screen's [quotas] section (any screen can show / change them) ----

    private static Dictionary<string, double> ParseQuotas(string text)
    {
        var q = new Dictionary<string, double>();
        foreach (var line in text.Split('\n'))
        {
            int eq = line.IndexOf('=');
            if (eq > 0 && double.TryParse(line[(eq + 1)..].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) && v > 0)
                q[line[..eq].Trim()] = v;
        }
        return q;
    }

    private static string QuotaText(Dictionary<string, double> q) =>
        string.Concat(q.OrderBy(k => k.Key).Select(k => $"{k.Key}={k.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)}\n"));

    /// <summary>The grid's quotas: this screen's copy, else any OS screen's on the grid.</summary>
    private static Dictionary<string, double> GridQuotas(Entity lcd)
    {
        if (TaggedSurface(lcd) is { } own && OsText.Parse(own.Lcd.GetSurfaceState(own.Surface).Text).Section("quotas") is { Length: > 0 } mine) return ParseQuotas(mine);
        foreach (var (_, l, i) in OsScreensOnGrid(lcd))
            if (OsText.Parse(l.GetSurfaceState(i).Text).Section("quotas") is { Length: > 0 } q) return ParseQuotas(q);
        return new();
    }

    /// <summary>Writes the quotas to every other OS screen on the grid (the caller saves its own screen).</summary>
    private static void SaveQuotasOnGrid(Entity lcd, string quotas)
    {
        foreach (var (e, l, i) in OsScreensOnGrid(lcd).ToList())
        {
            if (e == lcd && i == CurSurface(lcd)) continue;
            var t = OsText.Parse(l.GetSurfaceState(i).Text);
            t.SetSection("quotas", quotas == "" ? "" : quotas);
            SaveOs(l, i, t);
        }
    }

    /// <summary>The grid's style: this screen's own, else any OS screen's on the grid ("" = the grid is not set up yet).</summary>
    private static string GridStyle(Entity lcd, OsText own)
    {
        string s = own.Get("style");
        if (s != "") return s;
        foreach (var (_, l, i) in OsScreensOnGrid(lcd))
            if (OsText.Parse(l.GetSurfaceState(i).Text).Get("style") is { Length: > 0 } g) return g;
        return "";
    }

    private static void SaveOs(LcdMultiPanelComponent lcd, int surface, OsText text)
    {
        var state = lcd.GetSurfaceState(surface);
        state.Text = text.Serialize();
        lcd.SetSurfaceState(surface, in state);
    }

    /// <summary>Every scan, for an OS screen: the OS around it and its apps' data.</summary>
    private static PanelState AddOs(Session server, Entity lcd, PanelState st, LcdMultiPanelComponent panel, int surface)
    {
        var text = OsText.Parse(panel.GetSurfaceState(surface).Text);
        bool isLcd = IsPlainLcd(lcd) || IsCockpit(lcd);   // a cockpit's screens are widget screens too
        bool multiMachine = !isLcd && panel.SurfaceCount > 1 && CockpitMain(lcd, panel) >= 0;   // screen manager: SCREENS on a keyboard block's main display
        var apps = OsAppList.Where(a => (isLcd || !a.LcdOnly || multiMachine && a.Id is "screens" or "dash") && a.AppliesTo(lcd, surface)).ToList();
        var data = new Dictionary<string, IAppData>();
        foreach (var a in apps)
        {
            long a0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try { if (a.Read(server, lcd, text) is { } d) data[a.Id] = d; }
            catch (Exception ex) { if (LoggedTerm.Add("app:" + a.Id)) Log.Write($"App {a.Id} read failed: {ex.GetType().Name}: {ex.Message}"); }
            Cost("app " + a.Id, a0);
        }
        // counts SCREENS (every surface of every block with screens) on this grid - once per grid per scan,
        // not a walk over every screen in the world for every screen read
        var g = Find<CubeBlockComponent>(lcd)?.Grid;
        object gk = (object?)g ?? lcd;
        if (!LcdCounts.TryGetValue(gk, out var lc))
        {
            int lcds0 = 0, off0 = 0;
            foreach (var e in _allLcds)
            {
                if (VendingLcdOf(e) != null || !SameGridAs(e, lcd) || Find<LcdMultiPanelComponent>(e) is not { } l) continue;
                for (int i = 0; i < l.SurfaceCount; i++)
                {
                    lcds0++;
                    if (!Skins.IsThemed((byte)l.GetSurfaceState(i).Content)) off0++;
                }
            }
            LcdCounts[gk] = lc = (lcds0, off0);
        }
        var (lcds, off) = lc;
        string style = GridStyle(lcd, text);
        string home = isLcd || multiMachine ? "dash" : "";   // a keyboard block's home is its widget screen too   // HOME on an LCD is always its widget screen
        return st with { Os = new OsInfo(home, style == "" ? "belter" : style, isLcd, apps.Select(a => a.Id).ToList(), lcds, off, style != ""), Apps = data };
    }

    /// <summary>A press "app:&lt;id&gt;:&lt;action&gt;" from an OS screen (HandleTerm).</summary>
    private static void HandleOsApp(Session server, Entity lcd, string action)
    {
        if (TaggedSurface(lcd) is not { } ts) return;
        int c = action.IndexOf(':');
        string id = c < 0 ? action : action[..c], rest = c < 0 ? "" : action[(c + 1)..];
        if (OsAppById(id) is not { } app) { Answer("No such app"); return; }
        var text = OsText.Parse(ts.Lcd.GetSurfaceState(ts.Surface).Text);
        if (app.Handle(server, lcd, text, rest)) SaveOs(ts.Lcd, ts.Surface, text);
        Log.Write($"'{BlockRow(lcd).Name}' app {id}: {rest}");
    }

    // ---------------- client: shared pieces ----------------

    // ---------------- app: DASHBOARD (the dashboard widgets) ----------------

    private sealed class DashApp : OsApp
    {
        public override string Id => "dash";
        public override string Label => "DASHBOARD";
        public override int Order => 10;

        public override IAppData? Read(Session server, Entity lcd, OsText text) => InfoOf(server, lcd, DashTextOf(lcd, CurSurface(lcd), text));   // a keyboard block not set up yet shows its default

        public override void Draw(OsDraw d)
        {
            if (d.Data is not InfoInfo info) { Text(d.Batch, d.Font, "LOADING...", d.W / 2, d.H / 2, d.H * 0.05f, Hex(d.Sk.Muted), true, d.W); return; }
            RenderInfo(d.Batch, d.Font, d.W, d.H, d.St with { Info = info }, d.V, d.Sk, d.Key, d.Btns, d.Top);
        }

        public override void Icon(IDrawBatch b, float x, float y, float s, ColorSRGB c, ColorSRGB hole)
        {
            float g = s * 0.12f;   // one wide tile on top, two below
            Fill(b, x, y, s, s * 0.44f - g / 2, c);
            Fill(b, x, y + s * 0.44f + g / 2, s * 0.44f, s * 0.56f - g / 2, c);
            Fill(b, x + s * 0.44f + g, y + s * 0.44f + g / 2, s * 0.56f - g, s * 0.56f - g / 2, c);
        }
    }

    // ---------------- app: SYSTEM (grid setup: style, this screen's home, switch every screen to the OS) ----------------

    private sealed class SysApp : OsApp
    {
        public override string Id => "sys";
        public override string Label => "SYSTEM";
        public override int Order => 90;
        public override bool LcdOnly => false;
        public override bool CanBeHome => false;

        public override bool Handle(Session server, Entity lcd, OsText text, string action)
        {
            var p = action.Split(':');
            switch (p[0])
            {
                case "home" when IsPlainLcd(lcd):
                {
                    string id = p.Length > 1 ? p[1] : "";
                    text.Set("home", id);
                    Answer(id == "" ? "Home: this block" : $"Home: {OsAppById(id)?.Label ?? id}");
                    return true;
                }
                case "style":
                case "setup":
                {
                    // the grid's style: written to every OS screen on the grid (any screen can show and change it)
                    string cur = GridStyle(lcd, text);
                    int k = Array.IndexOf(OsStyles, cur == "" ? "belter" : cur);
                    if (p[0] == "style") k = ((k + (p.Length > 1 && p[1] == "-1" ? -1 : 1)) % OsStyles.Length + OsStyles.Length) % OsStyles.Length;
                    string style = OsStyles[Math.Max(0, k)];
                    text.Set("style", style);
                    foreach (var (e, l, i) in OsScreensOnGrid(lcd).ToList())
                    {
                        if (e == lcd && i == CurSurface(lcd)) continue;
                        var t = OsText.Parse(l.GetSurfaceState(i).Text);
                        t.Set("style", style);
                        SaveOs(l, i, t);
                    }
                    int extra = 0;
                    if (p[0] == "setup" && VendingLcdOf(lcd) == null && Find<LcdMultiPanelComponent>(lcd) is { } own)
                    {
                        // setting up the OS on one screen takes over the block's OTHER screens too
                        // (every cockpit screen, a machine's keyboard screen); their old text stays in [legacy]
                        for (int si = 0; si < own.SurfaceCount; si++)
                            if (MakeOsScreen(own, si, style)) extra++;
                    }
                    Answer(p[0] == "setup" ? (extra > 0 ? $"System set up on all {extra + 1} screens" : "System set up") : "Style: " + style.ToUpperInvariant());
                    return true;
                }
                case "takeover":
                {
                    // EVERY screen on the grid that is not themed yet becomes an OS screen - all surfaces of
                    // LCDs, cockpits, seats, machines (main + keyboard screens); vending machines keep theirs.
                    // Whatever text it showed is kept in its save ([legacy]); it is not put back on its own if the screen is
                    // switched back to text (copy it out of [legacy] by hand).
                    string style = GridStyle(lcd, text);
                    if (style == "") { style = "belter"; text.Set("style", style); }
                    int n = 0;
                    foreach (var e in _allLcds.ToList())
                    {
                        if (VendingLcdOf(e) != null || !SameGridAs(e, lcd)) continue;
                        if (Find<LcdMultiPanelComponent>(e) is not { SurfaceCount: > 0 } l) continue;
                        for (int si = 0; si < l.SurfaceCount; si++)
                            if (MakeOsScreen(l, si, style)) n++;
                    }
                    Answer(n == 0 ? "Every screen already runs the OS" : $"{n} screen(s) now run the OS");
                    Log.Write($"Takeover on '{BlockRow(lcd).Name}': {n} screen(s) switched to the OS");
                    return true;
                }
            }
            return false;
        }

        public override void Draw(OsDraw d)
        {
            var (b, font, W, H, sk, v) = (d.Batch, d.Font, d.W, d.H, d.Sk, d.V);
            var os = d.St.Os!;
            var (Bg, Panel, Line, Txt, Muted, Accent, Good, Warn, Bad, _) = PaletteOf(sk);
            float S = Math.Min(W, H), m = S * 0.02f, rowH = Math.Max(11f, S * 0.036f) * 1.9f, px = rowH * 0.5f, gap = rowH * 0.25f, footH = rowH * 0.8f;   // sizes from the smaller side
            Fill(b, 0, d.Top, W, H - d.Top, Bg);
            void Btn(string id, float x, float y, float w, float h, string label, bool on = false, ColorSRGB? col = null)
            {
                bool hov = v.Hover == id;
                Fill(b, x, y, w, h, hov ? Good : on ? Accent : col ?? Line);
                float e = Math.Max(1.5f, h * 0.05f);
                Fill(b, x + e, y + e, w - 2 * e, h - 2 * e, on ? Accent : Panel);
                Text(b, font, label, x + w / 2, y + (h - px * 0.85f) / 2, px * 0.85f, on ? Bg : hov ? Good : col ?? Txt, true, w * 0.9f);
                d.Btns.Add(new AnyScreen.Btn(id, x / W, y / H, w / W, h / H));
            }

            float y = d.Top + m * 0.5f, lab = W * 0.24f, x0 = m + lab, cw = W - m - x0;
            string grid = d.St.Term?.Grid ?? "GRID";
            if (!os.SetUp)
            {
                Fill(b, m, y, W - 2 * m, rowH, Panel);
                Text(b, font, "NEW SYSTEM  //  CHOOSE A STYLE, THEN CONFIRM - EVERY SCREEN ON THIS GRID JOINS IT", m + px, y + (rowH - px * 0.8f) / 2, px * 0.8f, Warn, false, W - 2 * m - 2 * px);
                y += rowH + gap;
            }
            void Label(string s, float yy) => Text(b, font, s, m, yy + (rowH - px * 0.8f) / 2, px * 0.8f, Muted, false, lab - m);

            Label("SYSTEM", y);
            Text(b, font, grid.ToUpperInvariant(), x0, y + (rowH - px * 1.1f) / 2, px * 1.1f, Accent, false, cw * 0.7f);
            Text(b, font, "NAMED AFTER THE GRID", x0 + cw * 0.72f, y + (rowH - px * 0.7f) / 2, px * 0.7f, Muted, false, cw * 0.28f);
            y += rowH + gap;

            Label("STYLE", y);
            Btn("term:app:sys:style:-1", x0, y, rowH, rowH, "<");
            Text(b, font, os.Style.ToUpperInvariant(), x0 + rowH + (cw * 0.4f - rowH) / 2, y + (rowH - px) / 2, px, Txt, true, cw * 0.4f - rowH);
            Btn("term:app:sys:style:1", x0 + cw * 0.4f, y, rowH, rowH, ">");
            if (!os.SetUp) Btn("term:app:sys:setup", x0 + cw * 0.4f + rowH + gap * 2, y, cw * 0.3f, rowH, "CONFIRM", true);
            else Text(b, font, "WHOLE GRID", x0 + cw * 0.4f + rowH + gap * 2, y + (rowH - px * 0.7f) / 2, px * 0.7f, Muted, false, cw * 0.3f);
            y += rowH + gap;

            Label("ACCESS", y);
            Text(b, font, "EACH BLOCK'S OWN OWNERSHIP / SHARE SETTING", x0, y + (rowH - px * 0.8f) / 2, px * 0.8f, Txt, false, cw);
            y += rowH + gap;

            Label("SCREENS", y);
            Text(b, font, $"{os.GridLcds - os.GridLcdsOff} OF {os.GridLcds} SCREENS RUN THE OS", x0, y + (rowH - px * 0.85f) / 2, px * 0.85f, os.GridLcdsOff == 0 ? Good : Txt, false, cw * 0.5f);
            if (os.GridLcdsOff > 0)
            {
                float bx = x0 + cw * 0.5f, bw = cw * 0.5f;
                if (AnyScreen.AskOf(d.Key) == "term:app:sys:takeover")
                {
                    Btn("term:app:sys:takeover", bx, y, bw * 0.62f, rowH, $"CONFIRM: SWITCH {os.GridLcdsOff}", true);
                    Btn("ask:", bx + bw * 0.65f, y, bw * 0.35f, rowH, "CANCEL");
                }
                else Btn("ask:term:app:sys:takeover", bx, y, bw, rowH, "SET ALL SCREENS TO OS", false, Warn);
            }
            y += rowH + gap;

            // HELP: version + the Discord invite; the browser opens only on the second (confirm) press
            Label("HELP", y);
            Text(b, font, $"SE2TOUCHSCREEN {HelpLink.Version}  //  QUESTIONS, BUGS, IDEAS: {HelpLink.DiscordText}", x0, y + (rowH - px * 0.8f) / 2, px * 0.8f, Txt, false, cw * 0.58f);
            {
                float bx = x0 + cw * 0.6f, bw = cw * 0.4f;
                if (AnyScreen.AskOf(d.Key) == "link:discord")
                {
                    Btn("link:discord", bx, y, bw * 0.62f, rowH, "CONFIRM: OPEN BROWSER", true);
                    Btn("ask:", bx + bw * 0.65f, y, bw * 0.35f, rowH, "CANCEL");
                }
                else Btn("ask:link:discord", bx, y, bw, rowH, "OPEN DISCORD IN BROWSER");
            }
            y += rowH + gap;
            Label("LOG", y);
            Text(b, font, HelpLink.LogDir, x0, y + (rowH - px * 0.75f) / 2, px * 0.75f, Muted, false, cw);
            y += rowH + gap;

            // footer
            Fill(b, 0, H - footH, W, footH, Panel);
            Fill(b, 0, H - footH, W, Math.Max(1, H * 0.002f), Line);
            float fpx = footH * 0.45f;
            string tip = v.Status != "" ? v.Status.ToUpperInvariant() : "CLICK  CHOOSE     SET ALL SCREENS TO OS  ASKS FIRST - SCREENS KEEP THEIR OLD TEXT     RIGHT CLICK  BACK";
            Text(b, font, tip, W / 2, H - footH + (footH - fpx) / 2, fpx, v.Status != "" ? Warn : Muted, true, W * 0.94f);
        }

        public override void Icon(IDrawBatch b, float x, float y, float s, ColorSRGB c, ColorSRGB hole)
        {
            // a monitor on a stand
            Fill(b, x, y + s * 0.05f, s, s * 0.62f, c);
            Fill(b, x + s * 0.1f, y + s * 0.15f, s * 0.8f, s * 0.42f, hole);
            Fill(b, x + s * 0.42f, y + s * 0.67f, s * 0.16f, s * 0.18f, c);
            Fill(b, x + s * 0.2f, y + s * 0.85f, s * 0.6f, s * 0.12f, c);
        }
    }
}
