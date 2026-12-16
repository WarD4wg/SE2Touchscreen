using System.Text.Json;

namespace SE2Touchscreen;

/// <summary>
/// Plain logic, no game types: a touchscreen on ANY LCD surface whose Content is set to "Themed UI".
/// Where each screen sits comes from the block models: the screen glass rectangle of every vanilla LCD surface,
/// in the block's own frame, keyed by LCD definition + surface index (embedded screens.json). The aim is a ray
/// against that exact plane, so it stays right from any viewing position.
/// The panel itself is built from the block (BlockPanel.cs); this holds the aim, the touch targets and pages.
/// </summary>
internal static class AnyScreen
{
    // ---------------- screen geometry ----------------

    /// <summary>A screen rectangle: top-left corner P0 and the edges U (to top-right) and V (to bottom-left), block frame, metres.</summary>
    internal sealed class Cal
    {
        public double[] P0 { get; set; } = new double[3];
        public double[] U { get; set; } = new double[3];
        public double[] V { get; set; } = new double[3];
        public string? Source { get; set; }
        /// <summary>The part of the render target this glass really shows, as texture UV [u0, u1, v0, v1] (v up). Vanilla
        /// "Terminal" panels show only the middle 60% of a square picture: we draw inside that window. P0/U/V are then
        /// the window's rectangle, not the whole target's.</summary>
        public double[]? Win { get; set; }
        /// <summary>The same picture on more panels of the block (a battery has four terminals): their rectangles.</summary>
        public List<Cal>? More { get; set; }
    }

    private static Dictionary<string, Cal> _cals = new();
    private static readonly object Gate = new();

    public static string CalKey(Guid lcdDef, int surface) => $"{lcdDef}#{surface}";

    /// <summary>
    /// Loads the screen rectangles measured from the block models (embedded screens.json, made by
    /// ExpandedOverhaul_tools\eo_screens_build.py), then screens.user.json from the settings folder on top, if present.
    /// </summary>
    public static void Init(string dir)
    {
        try
        {
            using var s = typeof(AnyScreen).Assembly.GetManifestResourceStream("SE2Touchscreen.screens.json");
            if (s != null) _cals = JsonSerializer.Deserialize<Dictionary<string, Cal>>(s) ?? new();
        }
        catch (Exception ex) { SE2Core.Log.Write($"embedded screens.json unreadable: {ex.Message}"); }
        try
        {
            var user = Path.Combine(dir, "screens.user.json");
            if (File.Exists(user))
                foreach (var kv in JsonSerializer.Deserialize<Dictionary<string, Cal>>(File.ReadAllText(user)) ?? new())
                    _cals[kv.Key] = kv.Value;
        }
        catch (Exception ex) { SE2Core.Log.Write($"screens.user.json unreadable: {ex.Message}"); }
        SE2Core.Log.Write($"Screen rectangles loaded: {_cals.Count}");
    }

    public static Cal? CalOf(string calKey) { lock (Gate) return _cals.TryGetValue(calKey, out var c) ? c : null; }

    /// <summary>Ray (block frame) against a screen rectangle: (u, v) in 0..1 from the top-left, or null when it misses.</summary>
    public static (double U, double V, double K)? Hit(Cal c, double[] o, double[] d, double maxDist)
    {
        if (c.More is { Count: > 0 } more)
        {
            (double U, double V, double K)? best = Hit1(c, o, d, maxDist);
            foreach (var m in more) if (Hit1(m, o, d, maxDist) is { } h && (best == null || h.K < best.Value.K)) best = h;
            return best;
        }
        return Hit1(c, o, d, maxDist);
    }

    private static (double U, double V, double K)? Hit1(Cal c, double[] o, double[] d, double maxDist)
    {
        var n = Cross(c.U, c.V);
        double dn = Dot(d, n);
        if (Math.Abs(dn) < 1e-9) return null;
        double k = Dot(Sub(c.P0, o), n) / dn;
        if (k <= 0 || k > maxDist) return null;
        var p = new[] { o[0] + d[0] * k, o[1] + d[1] * k, o[2] + d[2] * k };
        var r = Sub(p, c.P0);
        double u = Dot(r, c.U) / Dot(c.U, c.U), v = Dot(r, c.V) / Dot(c.V, c.V);
        return u is >= 0 and <= 1 && v is >= 0 and <= 1 ? (u, v, k) : null;
    }

    /// <summary>
    /// the LCD's own Orientation setting rotates the picture on the glass (0..3 = 0/90/180/270 degrees).
    /// Turns a point on the glass (unrotated u, v) into a point on the picture we drew.
    /// </summary>
    public static (double U, double V) Unrotate(int quarterTurns, double u, double v) => (quarterTurns & 3) switch
    {
        1 => (1 - v, u),   // 23c: in game the turn runs the other way (23b had the pointer flipped both ways)
        2 => (1 - u, 1 - v),
        3 => (v, 1 - u),
        _ => (u, v),
    };

    private static double[] Sub(double[] a, double[] b) => new[] { a[0] - b[0], a[1] - b[1], a[2] - b[2] };
    private static double Dot(double[] a, double[] b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
    private static double[] Cross(double[] a, double[] b) => new[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] };

    // ---------------- aim, buttons, pages ----------------

    /// <summary>A touch target in 0..1 screen units; the renderer lays these out each draw.</summary>
    public readonly record struct Btn(string Id, double X, double Y, double W, double H);

    private static readonly Dictionary<string, Btn[]> Layouts = new();
    private static readonly Dictionary<string, string> Tabs = new();
    private static string? _aimKey;          // screen under the crosshair ("entity#surface")
    private static double[]? _aimPos;        // that block's world position
    private static int _aimSurface;          // which of the block's screens

    /// <summary>Send a request from the aimed screen (or the screen being typed into) to the server. It names
    /// the local player and the screen pressed, so the answer comes back to that screen.</summary>
    private static void Enq(PanelRequest r, int? surface = null, string? blockKey = null)
    {
        string pressed = (surface == null ? _aimKey : _typingKey) ?? "";
        r.Surface = surface ?? _aimSurface;
        r.Key = blockKey ?? _aimBlockKey;
        // a cockpit's main display editing another screen of the block - the edit goes to that screen
        if (r is InfoRequest && ManagedTarget(surface == null ? _aimKey : _typingKey) is int t) r.Surface = t;
        ScreenRequests.Send(r, pressed);
    }

    // ---------------- a cockpit's main display manages the block's other screens ----------------

    private static readonly Dictionary<string, int> Targets = new();
    /// <summary>The screen (surface index) the main display at <paramref name="key"/> last picked in its SCREENS app.</summary>
    public static int? TargetOf(string key) { lock (Gate) return Targets.TryGetValue(key, out var t) ? t : null; }
    public static void SetTarget(string key, int surface) { lock (Gate) Targets[key] = surface; }
    /// <summary>The screen the main display at <paramref name="key"/> is editing right now (its SCREENS app open), else null.</summary>
    public static int? ManagedTarget(string? key)
    {
        if (key == null) return null;
        lock (Gate) return Tabs.TryGetValue(key, out var tab) && tab == "app:screens" && Targets.TryGetValue(key, out var t) ? t : null;
    }

    private static int SurfaceOfKey(string? key) => key != null && key.LastIndexOf('#') is int h and >= 0 && int.TryParse(key[(h + 1)..], out int n) ? n : 0;
    private static double _u = -1, _v = -1;
    private static string? _hover;
    private static int _version = 1;

    private static int _global = 1;

    /// <summary>What a screen's picture depends on locally. Pointer moves, hovers, page changes and typing
    /// only change the screen being aimed at / typed into, so the other screens (a station can run 40+) don't
    /// redraw every time the pointer moves. Server data changes come in per screen (BlockPanel.SigOf).</summary>
    public static int VersionFor(string key)
    {
        lock (Gate) return unchecked(_global * 397 + (key == _aimKey || key == _typingKey ? _version : 0) + ScreenRequests.VersionOf(key, StatusKeep) * 7919);
    }

    /// <summary>Render side: the buttons just drawn on this screen.</summary>
    public static void SetLayout(string key, Btn[] buttons, bool snap = false)
    {
        lock (Gate)
        {
            Layouts[key] = buttons;
            if (snap) SnapKeys.Add(key); else SnapKeys.Remove(key);
        }
    }

    // A screen's view state (page, menu, scroll, search...) is kept per screen key. A key belongs to one block object,
    // so a removed or unloaded block's screens are never ticked again: their state is dropped once a screen has not
    // been seen for ForgetMs. A screen out of sight that long opens fresh (its saved setup is in the LCD text, not here).
    private static readonly Dictionary<string, long> LastSeen = new();
    private const long ForgetMs = 10 * 60 * 1000, SweepMs = 30 * 1000;
    private static long _nextSweep;

    /// <summary>Render side, every tick of a themed screen: it still exists.</summary>
    public static void Seen(string key)
    {
        lock (Gate)
        {
            long now = Environment.TickCount64;
            LastSeen[key] = now;
            if (now < _nextSweep) return;
            _nextSweep = now + SweepMs;
            var gone = LastSeen.Where(kv => now - kv.Value > ForgetMs).Select(kv => kv.Key).ToList();
            foreach (var k in gone) Forget(k);
            if (gone.Count > 0) _global++;   // every screen draws again, so none is left without its buttons
        }
    }

    /// <summary>Drops everything kept for one screen.</summary>
    private static void Forget(string key)
    {
        LastSeen.Remove(key);
        Layouts.Remove(key); Tabs.Remove(key); Targets.Remove(key); SnapKeys.Remove(key); Picks.Remove(key);
        InfoPages.Remove(key); Asks.Remove(key); Folds.Remove(key); Pops.Remove(key); Menus.Remove(key); MenuScrolls.Remove(key);
        Filters.Remove(key); Searches.Remove(key);
        foreach (var k in Scrolls.Keys.Where(k => k == key || k.StartsWith(key + "|", StringComparison.Ordinal)).ToList()) Scrolls.Remove(k);
        foreach (var k in ScrollSplits.Keys.Where(k => k.StartsWith(key + "|", StringComparison.Ordinal)).ToList()) ScrollSplits.Remove(k);
        if (_typingKey == key) { _typingKey = null; _typeField = null; }
        ScreenRequests.Forget(key);
    }

    // small screens - the pointer snaps to the nearest button (within SnapReach of the screen) so tiny targets
    // don't need a pixel-perfect aim
    private static readonly HashSet<string> SnapKeys = new();
    private const double SnapReach = 0.10;

    public static string TabOf(string key) { lock (Gate) return Tabs.TryGetValue(key, out var t) ? t : BlockPanel.TabStatus; }

    private static string? HitButton(string key, double u, double v)
    {
        if (!Layouts.TryGetValue(key, out var bs)) return null;
        foreach (var b in bs)
            if (u >= b.X && u <= b.X + b.W && v >= b.Y && v <= b.Y + b.H) return b.Id;
        if (!SnapKeys.Contains(key)) return null;
        string? best = null; double bd = SnapReach;
        foreach (var b in bs)
        {
            double dx = Math.Max(Math.Max(b.X - u, 0), u - (b.X + b.W)), dy = Math.Max(Math.Max(b.Y - v, 0), v - (b.Y + b.H));
            double d = Math.Sqrt(dx * dx + dy * dy);
            if (d < bd) { bd = d; best = b.Id; }
        }
        return best;
    }

    private static string _aimBlockKey = "", _typeBlockKey = "";
    private static long _movedAt;
    private static double _dotU = -1, _dotV = -1;

    public static void SetAim(string? key, double[]? blockPos, double u, double v, string blockKey = "")
    {
        lock (Gate)
        {
            if (blockPos != null) _aimBlockKey = blockKey;
            string? hover = key == null || u < 0 ? null : HitButton(key, u, v);
            _aimPos = blockPos;
            _aimSurface = SurfaceOfKey(key);
            // a new screen or button redraws at once. The cursor only moving redraws nothing unless the debug dot is on
            // (then at most 10 times a second): strafing moved it every frame and a big screen repainted every frame
            long now = Environment.TickCount64;
            bool redraw = key != _aimKey || hover != _hover
                          || Tuning.Current.DebugCursorDot && (Math.Abs(u - _dotU) > 0.004 || Math.Abs(v - _dotV) > 0.004) && now - _movedAt >= 100;
            _aimKey = key; _u = u; _v = v; _hover = hover;   // always current, so a click or menu opens where the player looks
            if (redraw) { _movedAt = now; _dotU = u; _dotV = v; _version++; }
        }
    }

    // where the player looks from (world), for reading / redrawing only the screens in view
    private static double[]? _camPos, _camFwd;
    public static void SetCamera(double[] pos, double[] fwd) { lock (Gate) { _camPos = pos; _camFwd = fwd; } }
    public static (double[] Pos, double[] Fwd)? Camera() { lock (Gate) return _camPos == null ? null : (_camPos, _camFwd!); }

    /// <summary>Is this world position roughly in view and near enough that its picture matters now?</summary>
    public static bool InView(double[] p, double near = 4, double far = 40)
    {
        double[]? c, f;
        lock (Gate) { c = _camPos; f = _camFwd; }
        if (c == null || f == null) return true;
        double dx = p[0] - c[0], dy = p[1] - c[1], dz = p[2] - c[2], d = Math.Sqrt(dx * dx + dy * dy + dz * dz);
        if (d < near) return true;
        if (d > far) return false;
        return (dx * f[0] + dy * f[1] + dz * f[2]) / d > 0.5;   // ~60 degrees off centre: about the game's view
    }

    public static bool OnScreen(string key) { lock (Gate) return key == _aimKey && _u >= 0; }

    /// <summary>Product picker per screen: null = closed, else "open". What a tile does follows the
    /// machine's MODE (tile ids: "pick:tile:i" in queue mode, "pick:as:i[:on]" in assign mode).</summary>
    private static readonly Dictionary<string, string> Picks = new();
    public static string? PickOf(string key) { lock (Gate) return Picks.TryGetValue(key, out var p) ? p : null; }

    /// <summary>Info screen page per screen: "" = the dashboard, "layout" = arranging, "add" = ADD APP,
    /// "set:i" / "new:i" = a widget's settings.</summary>
    private static readonly Dictionary<string, string> InfoPages = new();

    /// <summary>A button that asks first. "ask:&lt;id&gt;" arms &lt;id&gt; on this screen (the screen then shows a
    /// confirm button with that id); "ask:" or any other press disarms it.</summary>
    private static readonly Dictionary<string, string> Asks = new();
    public static string? AskOf(string key) { lock (Gate) return Asks.TryGetValue(key, out var a) ? a : null; }

    /// <summary>Ship and group rows folded shut in a widget's settings tree, per screen ("fold:&lt;row id&gt;" toggles
    /// one). A view choice like the scroll: not saved, gone when the page changes.</summary>
    private static readonly Dictionary<string, HashSet<string>> Folds = new();
    public static bool IsFolded(string key, string rowId) { lock (Gate) return Folds.TryGetValue(key, out var f) && f.Contains(rowId); }

    /// <summary>The product pop-up per screen: which widget's product grid is open over the dashboard.
    /// A view choice like the folds: not saved. "info:pop:open:i" opens it; CLOSE or a right click off its tiles closes it.</summary>
    private static readonly Dictionary<string, int> Pops = new();
    public static int? PopOf(string key) { lock (Gate) return Pops.TryGetValue(key, out var p) ? p : null; }
    public static string InfoPageOf(string key) { lock (Gate) return InfoPages.TryGetValue(key, out var p) ? p : ""; }

    /// <summary>The right-click menu on a dashboard widget - which widget, and where the pointer was (screen
    /// fractions). It stays open while you use it; a click off it or another right click closes it.
    /// Its buttons are "info:m:" + the id they act as.</summary>
    /// K: what was right-clicked - "" the widget, "*title" its header, else one value's key.
    private static readonly Dictionary<string, (int I, double U, double V, string K)> Menus = new();
    private static readonly Dictionary<string, int> MenuScrolls = new();   // settings scrolled past at the menu's top
    public static int MenuScrollOf(string key) { lock (Gate) return MenuScrolls.TryGetValue(key, out var s) ? s : 0; }
    public static void SetMenuScroll(string key, int s) { lock (Gate) MenuScrolls[key] = s; }
    public static (int I, double U, double V, string K)? MenuOf(string key) { lock (Gate) return Menus.TryGetValue(key, out var m) ? m : null; }

    private static void InfoPage(string key, string page)
    {
        Menus.Remove(key); Pops.Remove(key);
        InfoPages[key] = page;
        Searches.Remove(key); Scrolls.Remove(key); Folds.Remove(key);
        if (_typingKey == key) { _typingKey = null; _typeField = null; }
        _version++;
    }

    private static readonly Dictionary<string, long> PinsSent = new();   // key|sides -> when sent (sent again after 5 s)
    /// <summary>A screen saved before COLUMN was just laid out: if it is the one being looked at, ask the server (once per
    /// layout) to save the side each widget landed on ("LRL...").</summary>
    public static void PinSides(string key, string sides)
    {
        lock (Gate)
        {
            if (key != _aimKey || _aimPos == null) return;
            long now = Environment.TickCount64;
            if (PinsSent.TryGetValue(key + "|" + sides, out long at) && now - at < 5000) return;   // not taken yet: try again later
            PinsSent[key + "|" + sides] = now;
            Enq(new InfoRequest(_aimPos, "pin:" + sides));
        }
    }

    /// <summary>A screen with no widgets: the pins it sent are forgotten (new widgets get pinned again).</summary>
    public static void ForgetPins(string key)
    {
        lock (Gate) foreach (var k in PinsSent.Keys.Where(s => s.StartsWith(key + "|", StringComparison.Ordinal)).ToList()) PinsSent.Remove(k);
    }

    /// <summary>Where a widget ends up after an arranging press (swap:i:j -> j), else null.</summary>
    private static int? MovedTo(string act) =>
        act.Split(':') is { Length: > 2 } a && a[0] == "swap" && int.TryParse(a[2], out int j) ? j : null;

    /// <summary>Info screen presses: local page changes, or edits sent to the server ("info:do:&lt;action&gt;").</summary>
    private static void PressInfo(string key, string id, int amount)
    {
        string cur = InfoPages.TryGetValue(key, out var c) ? c : "";
        bool editing = cur == "layout" || cur.StartsWith("layout:");
        if (id.StartsWith("info:type:"))
        {
            // click a field to type into it (search:i, title:i, quota:i:item); click it again to finish
            string field = id[10..];
            bool same = _typingKey == key && _typeField == field;
            CommitField();
            if (same) _typingKey = null;
            else { _typingKey = key; _typeField = field; _typeBuf = ""; _caretBack = 0; _typeDirty = false; _typePos = _aimPos; _typeBlockKey = _aimBlockKey; }
            _version++;
            return;
        }
        if (id == "info:layout") { InfoPage(key, editing ? "" : "layout"); return; }
        if (id == "info:back") { InfoPage(key, cur == "add:l" ? "layout" : ""); return; }
        if (id.StartsWith("info:page:")) { InfoPage(key, id[10..]); return; }
        if (id.StartsWith("info:zoom:")) return;   // a widget's own area: right click opens its menu, a left click does nothing
        if (id.StartsWith("info:v:")) return;   // a value: right click for its menu; a left click does nothing
        if (id == "info:placed") { InfoPage(key, ""); return; }
        if (id.StartsWith("info:done:")) { InfoPage(key, ""); return; }   // DONE: back to the dashboard
        if (id.StartsWith("info:tgt:"))
        {
            Enq(new InfoRequest(_aimPos!, $"tgt:{id[9..]}:{amount}"));
            return;
        }
        if (id.StartsWith("info:do:"))
        {
            string act = id[8..];
            // THIS BLOCK product picker / queue buttons take the Ctrl / Shift amount (x10 / x100 / x1000)
            if (amount > 1 && act.StartsWith("press:") && act.Split(':') is { Length: 3 } pk && (pk[2].StartsWith("p.") || pk[2].StartsWith("q."))) act += ".n" + amount;
            Enq(new InfoRequest(_aimPos!, act));
            if (Menus.TryGetValue(key, out var mnu))
            {
                // from the right-click menu: stay on the dashboard; the menu follows a moved widget, closes on remove
                if (act.StartsWith("del:") || act.StartsWith("item:")) Menus.Remove(key);
                else if (MovedTo(act) is int mj) Menus[key] = mnu with { I = mj };
                _version++;
                SetStatus("...");
                return;
            }
            // ADD APP: the new widget's settings open next (add:kind:index); DONE there places it
            if (act.StartsWith("add:")) InfoPage(key, act.Split(':') is { Length: 3 } ad && int.TryParse(ad[2], out int ni) ? "new:" + ni : cur == "add:l" ? "layout" : "");
            else if (act.StartsWith("del:")) InfoPage(key, "layout");
            else if (MovedTo(act) is int mi) InfoPage(key, "layout:" + mi);   // the selection follows the widget
            else if (act.StartsWith("layout:") && cur == "") InfoPage(key, "add");   // first set-up: chose WIDGETS / FULLSCREEN, now pick a tile
            else if (act == "reset") InfoPage(key, "");
            SetStatus("...");
        }
    }

    /// <summary>Opening or closing the picker starts its search / category / scroll fresh (shared with the grid list).</summary>
    private static void ResetPickView(string key) { Searches.Remove(key); Filters.Remove(key); Scrolls.Remove(key); if (_typingKey == key) _typingKey = null; }
    private static void ClosePick(string key) { if (Picks.Remove(key)) ResetPickView(key); _version++; }

    /// <summary>A press on the product pop-up: open it, close it, or a product ("a:" in ASSIGN mode: the pick closes it,
    /// "q:" in QUEUE mode: it stays open to add more). A product goes the THIS BLOCK press way, with the Ctrl / Shift amount.</summary>
    private static void PressPop(string key, string what, int amount)
    {
        if (what.StartsWith("open:") && int.TryParse(what[5..], out int wi)) { Pops[key] = wi; Scrolls.Remove(key + "|pop"); Menus.Remove(key); }
        else if (what == "close") Pops.Remove(key);
        else if (PopProduct(what) is { } press)
        {
            int c = press.IndexOf(":p.", StringComparison.Ordinal);
            Enq(new InfoRequest(_aimPos!, ProductPress(press[..c], press[(c + 3)..], false, amount)));
            if (what[0] == 'a') Pops.Remove(key);
        }
        _version++;
    }

    /// <summary>A right click while the product pop-up is open: Ctrl on a product takes it off the queue (the amount
    /// without Ctrl), any other right click on the pop-up does nothing, off it the pop-up closes.</summary>
    private static void AltPop(string key, string? id, int amount)
    {
        string? press = id != null && id.StartsWith("info:pop:") ? PopProduct(id[9..]) : null;
        bool ctrl = amount is 10 or 1000;
        if (press != null && ctrl)
        {
            int n = amount / 10, c = press.IndexOf(":p.", StringComparison.Ordinal);
            Enq(new InfoRequest(_aimPos!, ProductPress(press[..c], press[(c + 3)..], true, n)));
            SetStatus("Removing from queue");
            return;
        }
        // any other right click, on the pop-up or beside it, closes it
        Pops.Remove(key); _version++;
    }

    /// <summary>The server action for a THIS BLOCK product press: "press:i:p.N" (make it) or "press:i:q.N" (take it off the
    /// queue), n times (".nX" when more than one).</summary>
    private static string ProductPress(string widget, string product, bool remove, int n) =>
        $"press:{widget}:{(remove ? "q." : "p.")}{product}" + (n > 1 ? ".n" + n : "");

    /// <summary>A pop-up product id ("a:i:p.N" / "q:i:p.N") as its THIS BLOCK press ("i:p.N"); null for anything else.</summary>
    private static string? PopProduct(string what) => what.Length > 2 && what[0] is 'a' or 'q' && what[1] == ':' && what.Contains(":p.") ? what[2..] : null;

    /// <summary>Right click on a screen: on a queue-mode tile removes <paramref name="amount"/>; on the
    /// assigned product (tile or job card) unassigns; anywhere else it is "back": stops typing, closes the picker,
    /// or returns to this block's home.</summary>
    public static void PressAlt(string key, int amount)
    {
        lock (Gate)
        {
            if (key != _aimKey || _u < 0 || _aimPos == null) return;
            var id = _hover;
            if (id != null && id.StartsWith("ask:")) id = id[4..];   // ASK FIRST buttons carry ask: - right click is the same button
            if (_typingKey != null) { _typingKey = null; _typeField = null; _version++; return; }   // cancel, nothing saved
            if (Pops.ContainsKey(key)) { AltPop(key, id, amount); return; }
            // right click closes an open menu, or opens one on a dashboard widget
            if (Menus.Remove(key)) { Asks.Remove(key); _version++; return; }
            // Ctrl held (amount 10 / 1000: Ctrl is the x10 key) = remove; the amount is what the same click without Ctrl adds
            bool ctrl = amount is 10 or 1000;
            int removeN = ctrl ? amount / 10 : amount;
            if (AltOnWidget(key, id, ctrl, removeN, _aimPos)) return;
            if (AltOnTile(key, id, amount, removeN, _aimPos)) return;
            AltBack(key, id, _aimPos);
        }
    }

    /// <summary>Right click on a dashboard widget: opens its menu (the widget, a button or one value); Ctrl + right click on a
    /// THIS MACHINE product takes it off the queue. False = not on a widget.</summary>
    private static bool AltOnWidget(string key, string? id, bool ctrl, int removeN, double[] pos)
    {
        if (id != null && id.StartsWith("info:zoom:") && int.TryParse(id[10..], out int wi) && InfoPageOf(key) == "")
        {
            Menus[key] = (wi, _u, _v, ""); MenuScrolls.Remove(key); Asks.Remove(key); _version++;
            return true;
        }
        // Ctrl + right click on a THIS MACHINE product = take it off the queue (plain right
        // click stays the button's menu)
        if (ctrl && id != null && id.StartsWith("info:do:press:") && id[14..].Split(':', 2) is { Length: 2 } rp && rp[1].StartsWith("p.") && InfoPageOf(key) == "")
        {
            Enq(new InfoRequest(pos, ProductPress(rp[0], rp[1][2..], true, removeN)));
            SetStatus("Removing from queue");
            return true;
        }
        // C1: right click on a control button = that button's menu (its key is the block id's)
        if (id != null && id.StartsWith("info:do:press:") && id[14..].Split(':', 2) is { Length: 2 } pb && int.TryParse(pb[0], out int pi) && InfoPageOf(key) == "")
        {
            Menus[key] = (pi, _u, _v, InfoTile.Key(pb[1])); MenuScrolls.Remove(key); Asks.Remove(key); _version++;
            return true;
        }
        if (id != null && id.StartsWith("info:v:") && id[7..].Split(':', 2) is { Length: 2 } vv && int.TryParse(vv[0], out int vi) && InfoPageOf(key) == "")
        {
            Menus[key] = (vi, _u, _v, vv[1]); MenuScrolls.Remove(key); Asks.Remove(key); _version++;   // one value's (or the header's) menu
            return true;
        }
        return false;
    }

    /// <summary>Right click on a picker tile or a quota: the step back (AUTO source, one fewer, a lower quota).</summary>
    private static bool AltOnTile(string key, string? id, int amount, int removeN, double[] pos)
    {
        if (id != null && id.StartsWith("pick:src:"))
        {
            Enq(new TermRequest(pos, $"src:{id[9..]}:auto"));   // recipe merger: right click = back to AUTO
            return true;
        }
        if (id != null && id.StartsWith("pick:tile:"))
        {
            Enq(new TermRequest(pos, $"unrec:{id[10..]}:{removeN}"));   // right click or Ctrl + right click: the same
            return true;
        }
        if (id != null && id.StartsWith("info:tgt:"))
        {
            Enq(new InfoRequest(pos, $"tgt:{id[9..]}:{-amount}"));
            return true;
        }
        return false;
    }

    /// <summary>Right click anywhere else: back one step (a page, the assigned product, the picker, an armed button, home).</summary>
    private static void AltBack(string key, string? id, double[] pos)
    {
        if (InfoPages.TryGetValue(key, out var ip) && ip != "")
        {
            // back one step: settings -> dashboard; selected -> edit layout -> dashboard
            InfoPage(key, ip.StartsWith("layout:") || ip == "add:l" ? "layout" : "");
            return;
        }
        if (id != null && (id == "pick:open:a" || id.StartsWith("pick:as:") && id.EndsWith(":on")))
        {
            Enq(new TermRequest(pos, "unassign"));
            return;
        }
        if (Picks.ContainsKey(key)) { ClosePick(key); return; }
        if (Asks.Remove(key)) { _version++; return; }
        if (Tabs.TryGetValue(key, out var t) && t != "home" && t != BlockPanel.TabStatus)
        {
            if (t == "app:screens") _global++;
            Tabs[key] = BlockPanel.TabStatus; Scrolls.Remove(key); _version++;   // home (the pinned app on an LCD)
        }
    }

    public static void Press(string key, int amount = 1)
    {
        lock (Gate)
        {
            if (key != _aimKey || _u < 0 || _aimPos == null) return;
            var id = _hover;
            // a press in the right-click menu acts as the id it carries; a press anywhere else closes the menu
            bool inMenu = id != null && id.StartsWith("info:m:");
            if (inMenu) id = id![7..];
            if (_typingKey != null && id != "filt:search" && !(id?.StartsWith("info:type:") ?? false))
            {
                CommitField();   // a press anywhere else saves what was typed
                _typingKey = null;
            }
            if (!inMenu && Menus.Remove(key)) { Asks.Remove(key); _version++; return; }
            if (id == null) return;
            if (id.StartsWith("info:pop:")) { PressPop(key, id[9..], amount); return; }
            if (id.StartsWith("ask:")) { if (id.Length > 4) Asks[key] = id[4..]; else Asks.Remove(key); _version++; return; }
            if (Asks.Remove(key)) _version++;   // any other press disarms (the confirm button itself goes on below)
            if (id.StartsWith("link:")) { HelpLink.Open(id[5..]); return; }   // HELP link confirm: local only, never sent to the server
            if (id.StartsWith("fold:"))
            {
                var f = Folds.TryGetValue(key, out var fs) ? fs : Folds[key] = new();
                if (!f.Remove(id[5..])) f.Add(id[5..]);
                _version++; return;
            }
            if (id.StartsWith("info:")) { PressInfo(key, id, amount); return; }
            if (id.StartsWith("pick:")) { PressPick(key, id, amount, _aimPos); return; }
            PressTerminal(key, id, _aimPos);
        }
    }

    /// <summary>The product picker: open / close / category are local; queue tiles add (amount from Ctrl/Shift), assign
    /// tiles assign and close.</summary>
    private static void PressPick(string key, string id, int amount, double[] pos)
    {
        // product picker: open / close / category are local; queue tiles add (amount from Ctrl/Shift),
        // assign tiles assign and close
        if (id.StartsWith("pick:open")) { if (!Picks.ContainsKey(key)) { Picks[key] = "open"; ResetPickView(key); } _version++; }
        else if (id == "pick:close") ClosePick(key);
        else if (id is "pick:cat:next" or "pick:cat:prev")
        {
            var (fi, bad) = Filters.TryGetValue(key, out var f) ? f : (0, false);
            Filters[key] = (fi + (id == "pick:cat:next" ? 1 : -1), bad);
            Scrolls.Remove(key); _version++;
        }
        else if (id.StartsWith("pick:src:")) Enq(new TermRequest(pos, $"src:{id[9..]}"));   // recipe merger: next source
        else if (id.StartsWith("pick:tile:")) Enq(new TermRequest(pos, $"rec:{id[10..]}:{amount}"));
        else if (id.StartsWith("pick:as:"))
        {
            string idx = id[8..].Split(':')[0];
            if (!id.EndsWith(":on")) Enq(new TermRequest(pos, "assign:" + idx));
            ClosePick(key);
        }
    }

    /// <summary>The terminal page: tabs, breadcrumbs, the SCREENS app, filters, and requests to the server.</summary>
    private static void PressTerminal(string key, string id, double[] pos)
    {
        if (id.StartsWith("tab:") || id.StartsWith("crumb:") || id == "term:home") ClosePick(key);
        if (id == "term:mode:assign" && !Picks.ContainsKey(key)) { Picks[key] = "open"; ResetPickView(key); }   // switching to ASSIGN: choose the product
        if (id == "term:mode:queue") ClosePick(key);
        if (id == "filt:search") { _typingKey = _typingKey == key ? null : key; _caretBack = 0; _version++; return; }
        if (id == "term:home")
        {
            // BLOCK: back to this screen's own block (closes a block opened from the grid list), on its home
            // page - for a plain LCD that is its pinned home app
            if (Tabs.TryGetValue(key, out var was) && was == "app:screens") _global++;
            Tabs[key] = BlockPanel.TabStatus; Scrolls.Remove(key); InfoPages.Remove(key); _version++;
            Enq(new TermRequest(pos, "back"));
            return;
        }
        if (id.StartsWith("crumb:"))
        {
            // breadcrumbs: grid -> grid list; type -> grid list searched for that type
            Tabs[key] = "cp"; Scrolls.Remove(key); Filters.Remove(key);
            if (id.StartsWith("crumb:type:")) Searches[key] = id[11..]; else Searches.Remove(key);
            _version++; return;
        }
        if (id.StartsWith("scr:") && int.TryParse(id[4..], out int scr))
        {
            // SCREENS app - pick which of the block's screens to edit (they redraw to show which)
            Targets[key] = scr; InfoPages.Remove(key); Scrolls.Remove(key); _global++; _version++; return;
        }
        if (id.StartsWith("tab:"))
        {
            bool scrWas = Tabs.TryGetValue(key, out var was) && was == "app:screens";
            Tabs[key] = id[4..]; Scrolls.Remove(key); InfoPages.Remove(key); _version++;
            if (scrWas || id == "tab:app:screens") _global++;
            return;
        }
        if (id.StartsWith("filt:"))
        {
            var (fi, bad) = Filters.TryGetValue(key, out var f) ? f : (0, false);
            Filters[key] = id switch { "filt:next" => (fi + 1, bad), "filt:prev" => (fi - 1, bad), _ => (fi, !bad) };
            Scrolls.Remove(key); _version++; return;
        }
        if (id.StartsWith("term:"))
        {
            if (id is "term:back" || id.StartsWith("term:sel:")) Scrolls.Remove(key);   // new page starts at the top
            if (id.StartsWith("term:sel:")) { Tabs[key] = "details"; _version++; }   // an opened block shows in the BLOCK view, on its CONTROL PANEL tab
            Enq(new TermRequest(pos, id[5..]));
            return;
        }
        if (id == "clear") { Enq(new ClearQueueRequest(pos)); SetStatus("Clearing queue"); return; }
        if (id == "power") { Enq(new TogglePowerRequest(pos)); SetStatus("Switching..."); return; }
        if (id == "door") { Enq(new ToggleDoorRequest(pos)); return; }
        if (id == "dq:run") { Enq(new DequeueRequest(pos, -1, true)); SetStatus("Cancelling current job"); return; }
        if (id.StartsWith("dq:") && int.TryParse(id[3..], out int i)) { Enq(new DequeueRequest(pos, i, false)); SetStatus("Removed from queue"); }
    }

    // ---------------- scrolling (mouse wheel) ----------------

    private static readonly Dictionary<string, int> Scrolls = new();
    private static readonly Dictionary<string, (int Type, bool Bad)> Filters = new();
    private static readonly Dictionary<string, string> Searches = new();
    private static string? _typingKey;

    // ---------------- typing (grid list search with the real keyboard) ----------------

    /// <summary>The screen being typed into, or null. The keyboard hook blocks movement while this is set.</summary>
    public static string? TypingKey { get { lock (Gate) return _typingKey; } }
    public static void StopTyping() { lock (Gate) { CommitField(); if (_typingKey != null) { _typingKey = null; _version++; } } }

    // an info field being typed: "search:i", "title:i" or "quota:i:item" (null = the grid list search)
    private static string? _typeField;
    private static string _typeBuf = "";
    private static bool _typeDirty;
    private static double[]? _typePos;
    /// <summary>The info field being typed on this screen, or null.</summary>
    public static string? TypeFieldOf(string key) { lock (Gate) return _typingKey == key ? _typeField : null; }
    public static string TypeBuf { get { lock (Gate) return _typeBuf; } }

    /// <summary>The text cursor, counted in characters back from the end (0 = after the last one); moved with the arrow keys.</summary>
    private static int _caretBack;

    /// <summary>Typed text as a screen shows it while typing: "_" after the end, or "|" where the cursor is.</summary>
    public static string WithCaret(string s)
    {
        int back;
        lock (Gate) back = Math.Min(_caretBack, s.Length);
        return back == 0 ? s + "_" : s.Insert(s.Length - back, "|");
    }

    /// <summary>The info field being typed, with its cursor.</summary>
    public static string TypeShown => WithCaret(TypeBuf);

    /// <summary>Left / right arrow while typing: move the text cursor one character.</summary>
    public static void MoveCaret(int by)
    {
        lock (Gate)
        {
            if (_typingKey == null) return;
            int len = _typeField != null ? _typeBuf.Length : Searches.TryGetValue(_typingKey, out var s) ? s.Length : 0;
            int back = Math.Clamp(_caretBack - by, 0, len);
            if (back == _caretBack) return;
            _caretBack = back;
            _version++;
        }
    }

    /// <summary>Text after one typed character at the cursor: '\b' deletes the character before it, '\x1b' clears all.</summary>
    private static string Edit(string s, char c, int max, Func<char, bool> allowed)
    {
        int at = s.Length - Math.Min(_caretBack, s.Length);
        if (c == '\x1b') { _caretBack = 0; return ""; }
        if (c == '\b') return at > 0 ? s.Remove(at - 1, 1) : s;
        return s.Length < max && allowed(c) ? s.Insert(at, c.ToString()) : s;
    }

    /// <summary>Send what was typed into an info field (only if something was typed), and stop typing into it.</summary>
    private static void CommitField()
    {
        if (_typeField == null) return;
        string f = _typeField;
        _typeField = null;
        if (!_typeDirty || _typePos == null) return;
        string act = f.StartsWith("quota:") ? $"{f}:{(_typeBuf == "" ? "0" : _typeBuf)}" : $"{f}:{_typeBuf}";
        Enq(new InfoRequest(_typePos, act), SurfaceOfKey(_typingKey), _typeBlockKey);
        SetStatus("...");
    }
    public static string SearchOf(string key) { lock (Gate) return Searches.TryGetValue(key, out var s) ? s : ""; }

    /// <summary>Typed characters ('\b' = backspace, '\x1b' = clear) go to the search text of the screen being typed into.</summary>
    public static void TypeChar(char c)
    {
        lock (Gate)
        {
            if (_typingKey == null) return;
            if (_typeField != null)
            {
                bool num = _typeField.StartsWith("quota:");
                string was = _typeBuf;
                _typeBuf = Edit(_typeBuf, c, num ? 9 : 32, ch => !num || char.IsDigit(ch));
                if (_typeBuf == was && c != '\x1b') return;
                _typeDirty = true;
                _version++;
                return;
            }
            string s = Searches.TryGetValue(_typingKey, out var cur) ? cur : "";
            s = Edit(s, c, 32, _ => true);
            Searches[_typingKey] = s;
            Scrolls.Remove(_typingKey);
            _version++;
        }
    }

    /// <summary>Grid list filter of this screen: type index (0 = all, wrapped by the renderer) and "problems only".</summary>
    public static (int Type, bool Bad) FilterOf(string key) { lock (Gate) return Filters.TryGetValue(key, out var f) ? f : (0, false); }

    /// <summary>Rows scrolled on this screen (the renderer clamps it to what exists).</summary>
    // ADD APP: the wheel left of this (0..1 across the screen) scrolls the categories ("key|cat"), right of it the apps
    private static readonly Dictionary<string, double> ScrollSplits = new();
    public static void SetScrollSplit(string key, double u) { lock (Gate) ScrollSplits[key] = u; }
    public static int ScrollOf(string key) { lock (Gate) return Scrolls.TryGetValue(key, out var s) ? s : 0; }

    // the renderer clamps the scroll to what it drew: no redraw for that (two views of one screen with different
    // heights clamped it back and forth, a redraw every frame - lag while scrolling)
    public static void SetScroll(string key, int rows) { lock (Gate) { if (ScrollOf(key) != rows) Scrolls[key] = rows; } }

    /// <summary>Wheel turned while aiming at a screen: scroll the aimed screen.</summary>
    /// <summary>Ctrl + wheel: adjust the option under the crosshair (row "term:row:<opt>:<kind>" or one of its buttons).</summary>
    public static void Adjust(int notches)
    {
        lock (Gate)
        {
            if (_aimKey == null || _u < 0 || _aimPos == null || notches == 0 || _hover == null) return;
            string? opt = null, kind = null;
            if (_hover.StartsWith("term:row:")) { int c = _hover.LastIndexOf(':'); opt = _hover[9..c]; kind = _hover[(c + 1)..]; }
            else if (_hover.StartsWith("term:opt:")) { int c = _hover.LastIndexOf(':'); opt = _hover[9..c]; kind = _hover[(c + 1)..] is "inc" or "dec" ? "number" : _hover[(c + 1)..] is "next" or "prev" ? "enum" : _hover[(c + 1)..] == "toggle" ? "toggle" : null; }
            if (opt == null) return;
            string? act = kind switch { "number" => notches > 0 ? "inc" : "dec", "enum" => notches > 0 ? "next" : "prev", "toggle" => "toggle", _ => null };
            if (act == null) return;
            int n = kind == "toggle" ? 1 : Math.Min(Math.Abs(notches), 5);
            for (int i = 0; i < n; i++) Enq(new TermRequest(_aimPos, $"opt:{opt}:{act}"));
        }
    }

    public static void Scroll(int notches)
    {
        lock (Gate)
        {
            if (_aimKey == null || _u < 0 || notches == 0) return;
            string? qh = _hover == null ? null : _hover.StartsWith("info:type:quota:") ? _hover[16..] : _hover.StartsWith("info:m:info:type:quota:") ? _hover[23..] : null;
            if (qh != null && _aimPos != null)
            {
                // wheel up raises the grid quota, down lowers it (the step grows with the number); also in a counter's menu
                for (int k = 0; k < Math.Min(Math.Abs(notches), 5); k++)
                    Enq(new InfoRequest(_aimPos, $"qstep:{qh}:{(notches < 0 ? 1 : -1)}"));
                return;
            }
            if (Pops.ContainsKey(_aimKey))
            {
                // the product pop-up scrolls its grid (the renderer clamps it)
                string pk = _aimKey + "|pop";
                Scrolls[pk] = Math.Max(0, (Scrolls.TryGetValue(pk, out var ps) ? ps : 0) + notches);
                _version++;
                return;
            }
            if (Menus.ContainsKey(_aimKey) && _hover != null && _hover.StartsWith("info:m:"))
            {
                // the wheel over the right-click menu scrolls its settings (the renderer clamps it)
                MenuScrolls[_aimKey] = Math.Max(0, (MenuScrolls.TryGetValue(_aimKey, out var ms) ? ms : 0) + Math.Sign(notches));
                _version++;
                return;
            }
            string sk2 = _aimKey;
            if (ScrollSplits.TryGetValue(_aimKey, out var split) && InfoPages.TryGetValue(_aimKey, out var pg) && pg.StartsWith("add") && _u < split)
                sk2 = _aimKey + "|cat";
            Scrolls[sk2] = Math.Max(0, (Scrolls.TryGetValue(sk2, out var s) ? s : 0) + notches);
            _version++;
        }
    }

    private static readonly TimeSpan StatusKeep = TimeSpan.FromSeconds(4);
    // this client's own feedback ("Switching..."), for the local player on the screen they aim at
    private static void SetStatus(string s) => ScreenRequests.Answer(_aimKey ?? "", ScreenRequests.LocalPlayer, s);

    public readonly record struct View(string Tab, string? Hover, double U, double V, string Status, int Version);

    public static View ViewFor(string key)
    {
        lock (Gate)
        {
            bool aimed = key == _aimKey;
            return new View(Tabs.TryGetValue(key, out var t) ? t : BlockPanel.TabStatus, aimed ? _hover : null,
                            aimed && Tuning.Current.DebugCursorDot ? _dotU : -1, aimed && Tuning.Current.DebugCursorDot ? _dotV : -1,
                            ScreenRequests.LineFor(key, ScreenRequests.LocalPlayer, StatusKeep), _version + ScreenRequests.VersionOf(key, StatusKeep));
        }
    }
}
