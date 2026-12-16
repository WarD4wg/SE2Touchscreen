namespace SE2Touchscreen;

// Plain logic, no game types: a panel built from what the block has. The server reads the block
// (power switch, working state, inventories, production queue, component list) into a PanelState; the client
// draws whichever pages apply and sends requests back (toggle power, remove a queue entry).

internal sealed record PanelItem(string Id, string Name, double Amount);
internal sealed record PanelInventory(string Label, double Fill, List<PanelItem> Items);
internal sealed record PanelQueueEntry(string ItemId, string Name, int Times, bool Running)
{
    /// <summary>A machine's assigned product is the queue entry the plugin keeps at least this many crafts long (the
    /// game has no saved per-block setting for it; Game\ProductionServer.cs keeps it topped up).</summary>
    public const int AssignMinTimes = 9000;
    public bool Assigned => Times >= AssignMinTimes;
}

internal sealed record PanelState(
    string Name,
    bool HasPowerSwitch, bool Enabled, bool Working, bool Functional,
    string? Activity, string? Problem,
    List<PanelInventory> Inventories,
    List<PanelQueueEntry>? Queue,
    List<string> Parts,
    ProdInfo? Prod = null,
    TermInfo? Term = null,
    InfoInfo? Info = null,
    OsInfo? Os = null,
    Dictionary<string, IAppData>? Apps = null,
    bool Merges = false)
{
    // Merges: the block is a machine with a product that has 2+ recipes (recipe merger). Only then does ADD APP
    // offer SOURCE PRIORITY; vanilla recipes have one source per product.
    /// <summary>Everything the screen shows, as one string: a change means a redraw.</summary>
    public string Signature() =>
        $"{Name}|{HasPowerSwitch}{Enabled}{Working}{Functional}|{Activity}|{Problem}|" +
        string.Join(";", Inventories.Select(i => $"{i.Label}:{i.Fill:F2}:" + string.Join(",", i.Items.Select(x => $"{x.Id}={x.Amount:F1}")))) + "|" +
        (Queue == null ? "-" : string.Join(",", Queue.Select(q => $"{q.ItemId}x{q.Times}{q.Running}"))) + "|" + string.Join(",", Parts) + "|" + Prod?.Sig() + "|" + Term?.Sig() + "|" + Info?.Sig() + "|" + Os?.Sig() + "|" +
        (Apps == null ? "-" : string.Join(";", Apps.OrderBy(a => a.Key).Select(a => a.Key + "=" + a.Value.Sig()))) + (Merges ? "|M" : "");
}

// ---- Info screen (Themed: Info) - a dashboard of tiles set up on the screen itself ----

/// <summary>One tile as saved: kind (cargo / prod / count), size in grid cells, block filter, show flags, counted items (id -> target).</summary>
internal sealed record InfoTile(string Kind, int W, int H, string Search, string Type, string Flags, List<(string Id, double Target)> Items, string Title = "",
                                string Vals = "")
{
    // Flags and Vals are parsed once per saved string and shared (draws ask Has / ValMap many times a frame). Keyed by
    // the string itself, not kept in the record: a record's fields take part in its equality and are copied by "with".
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<string, HashSet<string>> FlagSets = new();
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<string, Dictionary<string, (string Col, string Parts, string Name, string Style)>> ValMaps = new();
    public bool Has(string flag) => FlagSets.GetValue(Flags, s => new HashSet<string>(s.Split(','))).Contains(flag);
    /// <summary>A SHOW field's state: one that is on by default is saved as a flag only when turned off.</summary>
    public bool FieldOn(string flag, bool onByDefault) => onByDefault ? !Has(flag) : Has(flag);

    // ---- flags that come in groups - one of the group at a time ----
    public static readonly string[] Looks = { "gauge", "number", "graph" };   // none = LIST
    public static readonly string[] ButtonLooks = { "blist", "bcomp" };      // none = TILES
    public static readonly string[] JobLooks = { "jline", "jicon" };         // none = CARD (ACTIVE RECIPE)
    public static readonly string[] PickLooks = { "pchoose" };              // none = BUTTONS (PRODUCT PICKER)
    public static readonly string[] ButtonModes = { "bEach", "bOne" };       // none = PER GROUP
    public static readonly string[] Ranges = { "rlive", "r1h" };             // none = 15 MIN
    public static readonly string[] FindBys = { "fgrid", "fr" };             // none = BLOCK (GRID = a row per grid)
    // INCLUDE - which parts of the system a widget reads besides its own grid: sub grids
    // (rotor / hinge / piston) unless nosub; docked (connector) and mag-locked ships only with dock / mag (off by
    // default); a grid left out takes the grids hanging from it along (BlockSource.cs)
    public static readonly string[] PerRows = { "per1", "per2", "per3", "per4", "per5", "per6" };   // none = follow the width
    public static readonly string[] GraphHeights = { "gh2", "gh3", "ghfull" };   // none = 1 (FULL = the screen's height)
    // COLUMN - the side of the dashboard a widget stays on; none = LEFT (a full-width widget spans both)
    public static readonly string[] ColumnLooks = { "colr" };
    public bool OnRight => Has("colr");
    /// <summary>Turns <paramref name="chosen"/> on and the rest of its group off ("" = the whole group off).</summary>
    public InfoTile WithOneOf(string chosen, string[] group)
    {
        var fl = Flags.Split(',', StringSplitOptions.RemoveEmptyEntries).Where(f => !group.Contains(f)).ToList();
        if (group.Contains(chosen)) fl.Add(chosen);
        return this with { Flags = string.Join(",", fl) };
    }
    /// <summary>One flag on or off; a LOOK flag turned on turns the other looks off.</summary>
    public InfoTile WithFlag(string flag, bool on)
    {
        if (on && Looks.Contains(flag)) return WithOneOf(flag, Looks);
        var fl = Flags.Split(',', StringSplitOptions.RemoveEmptyEntries).Where(f => f != flag).ToList();
        if (on) fl.Add(flag);
        return this with { Flags = string.Join(",", fl) };
    }

    // ---- a row's two marks, kept apart. HIDDEN is a look choice (right-click menu): the
    // row is not drawn but still counts. TICKED is a data choice (SELECT on the settings page): with SELECT on, only
    // ticked rows count. Saved per row in Items as one number: -1 hidden, 1 ticked, 3 both (old saves: -1 and 1). ----
    private double MarkOf(string id) => Items.FirstOrDefault(z => z.Id == id).Target;
    private static bool HiddenMark(double m) => m < 0 || m == 3;
    private static bool TickedMark(double m) => m is 1 or 3;
    public bool IsHidden(string id) => HiddenMark(MarkOf(id));
    public bool IsTicked(string id) => TickedMark(MarkOf(id));
    public IEnumerable<string> HiddenIds => Items.Where(z => HiddenMark(z.Target)).Select(z => z.Id);
    public IEnumerable<string> TickedIds => Items.Where(z => TickedMark(z.Target)).Select(z => z.Id);
    /// <summary>SELECT is on (only for kinds whose sheet offers it): only ticked rows count and show.</summary>
    public bool Selecting => Has("pick") && WidgetKinds.Of(Kind).Has(WidgetOption.Select);
    /// <summary>Whether a row counts toward the widget's totals. Hiding never changes this.</summary>
    public bool Counts(string id) => !Selecting || IsTicked(id);
    public InfoTile WithHidden(string id, bool hidden) => WithMarks(id, hidden, IsTicked(id));
    public InfoTile WithTicked(string id, bool ticked) => WithMarks(id, IsHidden(id), ticked);
    /// <summary>SHOW n HIDDEN: every hidden row shows again; ticks stay.</summary>
    public InfoTile UnhideAll() => this with { Items = Items.Where(z => !(z.Target < 0)).Select(z => z.Target == 3 ? (z.Id, 1.0) : z).ToList() };
    private InfoTile WithMarks(string id, bool hidden, bool ticked)
    {
        double m = hidden && ticked ? 3 : hidden ? -1 : ticked ? 1 : 0;
        var items = Items.ToList();
        int k = items.FindIndex(z => z.Id == id);
        if (m == 0) { if (k >= 0) items.RemoveAt(k); }
        else if (k >= 0) items[k] = (id, m);
        else items.Add((id, m));
        return this with { Items = items };
    }
    public string Sig() => $"{Kind}{W}{H}{Search}{Type}{Flags}{Title}{Vals}" + string.Join(",", Items.Select(i => $"{i.Id}={i.Target}"));

    // ---- per-value settings (right click one value): colour, what it shows, its own name ----
    // Vals = "key/colour/parts/name/style|key/...": colour = 6 hex digits ("" = the theme's), parts = the letters that are ON
    // (T name, N number, U unit, P %, B bar, D dial; "" = the default: all but %), name "" = its own, style = the value's own
    // LOOK (r row, g gauge, n number, k graph; "" = the widget's LOOK). "*title" = the header.
    public const string AllParts = "TNUBDL";   // L = the dotted leader from a list name to its value   // the default parts (% is off until asked for, like the mockup)
    /// <summary>A value's key: its row id or name, with the characters the save format uses taken out.</summary>
    public static string Key(string raw) => new string(raw.Replace(':', '.').Where(c => c is not (';' or '\n' or '\r' or '=' or ',' or '/' or '|')).ToArray());
    /// <summary>Each value's own settings by key. Shared and cached: read it, never change it (WithVal copies it).</summary>
    public IReadOnlyDictionary<string, (string Col, string Parts, string Name, string Style)> ValMap() => ValMaps.GetValue(Vals, ParseVals);
    private static Dictionary<string, (string Col, string Parts, string Name, string Style)> ParseVals(string vals)
    {
        var m = new Dictionary<string, (string, string, string, string)>();
        foreach (var e in vals.Split('|', StringSplitOptions.RemoveEmptyEntries))
        {
            var f = e.Split('/');
            if (f[0] != "") m[f[0]] = (f.Length > 1 ? f[1] : "", f.Length > 2 ? f[2] : "", f.Length > 3 ? f[3] : "", f.Length > 4 ? f[4] : "");
        }
        return m;
    }
    public bool Shows(string key, char part) => (ValMap().TryGetValue(key, out var e) && e.Parts != "" ? e.Parts : AllParts).Contains(part);
    public uint? ColorOf(string key) => ValMap().TryGetValue(key, out var e) && e.Col.Length == 6 && uint.TryParse(e.Col, System.Globalization.NumberStyles.HexNumber, null, out var c) ? c : null;
    // SCALE and WARN ZONES ride in the same letters: C = centred (- 0 +), Z = from zero (else: centred when the
    // reading is signed); H = high is bad (centred: far from zero), L = low is bad (centred: near zero), N = no zones
    // (else the app's own default, below)
    private static readonly Dictionary<string, char> ZoneDefaults = new() { ["sum.use"] = 'H', ["sum.bat"] = 'L' };
    private string PartsOf(string key) => ValMap().TryGetValue(key, out var e) ? e.Parts : "";
    public bool Centred(string key, string reading) { var p = PartsOf(key); return p.Contains('C') || !p.Contains('Z') && reading.TrimStart().StartsWith('-') || !p.Contains('Z') && !p.Contains('C') && reading.TrimStart().StartsWith('+'); }
    // zones are saved lower case (h / l / n): upper case L and N are the leader and the number of SHOW
    public char ZoneOf(string key) { var p = PartsOf(key); return p.Contains('h') || p.Contains('H') ? 'H' : p.Contains('l') ? 'L' : p.Contains('n') ? 'N' : ZoneDefaults.TryGetValue(key, out var z) ? z : 'N'; }
    public string? NameOf(string key) => ValMap().TryGetValue(key, out var e) && e.Name != "" ? e.Name : null;
    /// <summary>A graph shows here - the widget's LOOK, or one value's own - so the screen needs the history.</summary>
    public bool WantsHistory => Has("graph") || ValMap().Values.Any(e => e.Style.StartsWith('k'));
    /// <summary>The value's own LOOK (r row, g gauge, n number, k graph), or null = the widget's.</summary>
    public char? StyleOf(string key) => ValMap().TryGetValue(key, out var e) && e.Style.Length > 0 ? e.Style[0] : null;
    /// <summary>A graph value's own HEIGHT ("k2" = 2; 4 = FULL), else null (the widget's HEIGHT).</summary>
    public int? GraphHeightOf(string key) => ValMap().TryGetValue(key, out var e) && e.Style.Length > 1
        ? e.Style[1] switch { '2' => 2, '3' => 3, 'f' => 4, _ => 1 } : null;
    public InfoTile WithVal(string key, Func<(string Col, string Parts, string Name, string Style), (string Col, string Parts, string Name, string Style)> change)
    {
        var m = new Dictionary<string, (string Col, string Parts, string Name, string Style)>(ValMap());
        var cur = m.TryGetValue(key, out var e) ? e : ("", "", "", "");
        var nx = change(cur);
        if (nx.Parts.Length == AllParts.Length && nx.Parts.All(AllParts.Contains)) nx.Parts = "";
        if (nx == ("", "", "", "")) m.Remove(key); else m[key] = nx;
        return this with { Vals = string.Join("|", m.Select(kv => $"{kv.Key}/{kv.Value.Col}/{kv.Value.Parts}/{kv.Value.Name}" + (kv.Value.Style != "" ? "/" + kv.Value.Style : ""))) };
    }
}
/// <summary>A production machine row on a PRODUCTION tile. Level: 0 working, 1 waiting, 2 problem, 3 off / idle.</summary>
internal sealed record InfoMachine(string Name, string? ItemId, string? Product, double Progress, string State, int Level, string Id = "", string Detail = "")
{
    /// <summary>A total row ("sum:..."), not one block's: always shown and counted, never hidden or ticked.</summary>
    public bool IsTotal => IsTotalId(Id);
    public static bool IsTotalId(string id) => id.StartsWith("sum:", StringComparison.Ordinal);
}
/// <summary>What a tile shows right now (server side, refreshed per tile kind).</summary>
internal sealed record InfoTileData(int Blocks, double Fill, List<PanelItem> Items, List<InfoMachine>? Machines, List<string> Types, string Summary = "",
                                   List<(string Name, float[] Vals)>? Series = null)
{
    public string Sig() => $"{Blocks}{Fill:F2}{Summary}{Series?.Sum(s => s.Vals.Length + (s.Vals.Length > 0 ? s.Vals[^1] : 0)):F3}" + string.Join(",", Items.Select(i => $"{i.Id}={i.Amount:F0}")) + "|" +
                           string.Join(",", (Machines ?? new()).Select(m => $"{m.Name}{m.Progress:F2}{m.State}")) + "|" + Types.Count;
}
/// <summary>The Info screen: its widgets and each one's data; Empty = never set up (it asks how to lay itself out).</summary>
/// Quotas: the grid's wanted amount per item (id -> amount), shared by every screen on the grid.
internal sealed record InfoInfo(bool Empty, List<InfoTile> Tiles, List<InfoTileData> Data, string Grid, bool Locked,
                                Dictionary<string, double>? Quotas = null, bool Sided = false) : IAppData
{
    /// <summary>Sided: the layout saves each widget's side (COLUMN); a screen saved before that is laid out the old way.</summary>
    public string Sig() => $"{Empty}{Locked}{Sided}{Grid}|" + string.Join(";", Tiles.Select(t => t.Sig())) + "|" + string.Join(";", Data.Select(d => d.Sig())) + "|" +
        (Quotas == null ? "" : string.Join(",", Quotas.OrderBy(q => q.Key).Select(q => $"{q.Key}={q.Value}")));
}
// ---- the screen OS - one system per grid, apps dropped in as single files (Game/OsApps.cs) ----

/// <summary>What an OS app sends to the screen. Its Sig joins the panel signature (a change redraws the screen).</summary>
internal interface IAppData { string Sig(); }

/// <summary>The OS around the apps: this screen's pinned home app ("" = the block's own HOME), the grid's style,
/// whether this block is a plain LCD (only those get custom homes), which apps it shows, and the grid's screens
/// (how many LCDs, how many still not running the OS).</summary>
internal sealed record OsInfo(string Home, string Style, bool IsLcd, List<string> Apps, int GridLcds, int GridLcdsOff, bool SetUp) : IAppData
{
    public string Sig() => $"{Home}|{Style}|{IsLcd}|{string.Join(",", Apps)}|{GridLcds}|{GridLcdsOff}|{SetUp}";
}

internal sealed record InfoRequest(double[] Pos, string Action) : PanelRequest(Pos);


/// <summary>A production machine's current job (the machine page and the THIS MACHINE widgets). Inventories / queue /
/// power come from the machine's own PanelState; this adds the job, its recipes and the ASSIGN state.</summary>
internal sealed record ProdInfo(bool NoMachine, string? Recipe, List<string> RecipeIn, string? RecipeOut,
                                double Progress, double SecondsLeft, double RecipeSeconds, bool Crafting, List<ProdRecipe>? Recipes = null,
                                string? Assigned = null, string? AssignedItem = null, int AssignedIndex = -1,
                                List<ProdInput>? Needs = null, bool RequestsOn = true,
                                bool AssignMode = false, string? Next = null, string? NextItem = null)
{
    public static readonly ProdInfo None = new(true, null, new(), null, 0, 0, 0, false);
    private static int SrcSig(List<ProdRecipe>? rs)
    {
        if (rs == null) return 0;
        int h = 17;
        foreach (var r in rs) if (r.Sources > 1) h = h * 31 + r.Source.GetHashCode() + (r.Locked ? 1 : 0);
        return h;
    }
    public string Sig() => $"{NoMachine}{Recipe}:{string.Join(",", RecipeIn)}>{RecipeOut}:{Progress:F2}:{SecondsLeft:F0}:{Crafting}:{Recipes?.Count}:{SrcSig(Recipes)}:{Assigned}:{AssignedIndex}:{Needs?.Count}:{RequestsOn}:{AssignMode}:{NextItem}";
}
/// <summary>One input of a recipe: item, its name and how many one craft takes.</summary>
internal sealed record ProdInput(string ItemId, string Name, double Amount);
/// <summary>A recipe the machine can make (terminal PRODUCTION tab); Index is its place in the machine's recipe list.</summary>
/// Recipe merger: one entry per product. Sources = how many recipes make it; Source = the one in use (input name,
/// "" when there is only one); Locked = the player chose it (else AUTO); Extra = by-products of that source.
internal sealed record ProdRecipe(int Index, string Name, string? ItemId, string Category, string Inputs, List<ProdInput>? In = null,
                                  int Sources = 1, string Source = "", bool Locked = false, string Extra = "");

/// <summary>The F menu on a screen on a screen - block list of the LCD's grid, and the
/// selected block's page built from the game's own block detail models.</summary>
internal sealed record TermInfo(string Grid, List<TermBlock> Blocks, string? Selected, string? BlockName, List<TermSection> Sections, bool Locked,
                                string HostType = "", List<TermSection>? Host = null, List<TermMachine>? Machines = null, bool ScreenOff = false)
{
    public string Sig() => $"{Grid}|{Selected}|{Locked}|{HostType}|{ScreenOff}|" + string.Join(";", Blocks.Select(b => $"{b.Key}{b.Name}{b.Working}{b.Enabled}")) + "|" +
        Secs(Sections) + "|" + Secs(Host) + "|" + string.Join(";", (Machines ?? new()).Select(m => $"{m.Key}{m.Recipe}{m.Progress:F2}{m.Queue}{m.Working}"));
    private static string Secs(List<TermSection>? l) => l == null ? "-" : string.Join(";", l.Select(s => s.Title + ":" + string.Join(",", s.Opts.Select(o => $"{o.Id}={o.Value}"))));
}
/// <summary>A production machine on the screen's grid (PRODUCTION tab of a screen that is not itself a machine).</summary>
internal sealed record TermMachine(string Key, string Name, string? Recipe, double Progress, double SecondsLeft, int Queue, bool Working);
internal sealed record TermBlock(string Key, string Name, string Type, bool Working, bool Functional, bool? Enabled);
internal sealed record TermSection(string Title, List<TermOpt> Opts);
/// <summary>One option row. Kind: toggle, number (Fill 0..1 when it has a range), enum, button, info.</summary>
internal sealed record TermOpt(string Id, string Label, string Kind, string Value, double Fill);

internal abstract record PanelRequest(double[] Pos) : ScreenRequest
{
    /// <summary>Which of the block's screens sent it (blocks can run the OS on several screens).</summary>
    public int Surface { get; set; }
    /// <summary>The block's grid + cell ("" = unknown) - finds the block even when the ship has moved.</summary>
    public string Key { get; set; } = "";
}
internal sealed record TermRequest(double[] Pos, string Action) : PanelRequest(Pos);
internal sealed record ClearQueueRequest(double[] Pos) : PanelRequest(Pos);
internal sealed record TogglePowerRequest(double[] Pos) : PanelRequest(Pos);
/// <summary>A door's own panel: open / close that door.</summary>
internal sealed record ToggleDoorRequest(double[] Pos) : PanelRequest(Pos);
internal sealed record DequeueRequest(double[] Pos, int Index, bool Running) : PanelRequest(Pos);

internal static class BlockPanel
{
    public const string TabStatus = "status", TabInventory = "inventory", TabQueue = "queue";

    private static readonly object Gate = new();
    /// <summary>What the server published last: every screen's state with a hash of its signature (made once here, so a
    /// screen checking for changes every frame compares two numbers), and the entries per (block key, surface).</summary>
    private static List<(double[] Pos, int Surface, string Key, PanelState State, int Sig)> _published = new();
    private static Dictionary<(string Key, int Surface), List<int>> _byKey = new();

    /// <summary>Server: the latest states of every themed block (world positions).</summary>
    public static void Publish(List<(double[] Pos, int Surface, string Key, PanelState State, int Sig)> states)
    {
        var next = states;
        var byKey = new Dictionary<(string, int), List<int>>();
        for (int i = 0; i < next.Count; i++)
            if (next[i].Key != "") (byKey.TryGetValue((next[i].Key, next[i].Surface), out var l) ? l : byKey[(next[i].Key, next[i].Surface)] = new()).Add(i);
        lock (Gate) { _published = next; _byKey = byKey; }
    }

    /// <summary>Client: the published entry for this screen. Matched by the block's grid + cell first (a moving ship's
    /// blocks are never where the last scan saw them; among same-key blocks the nearest wins), else by position.</summary>
    private static int Find(double[] pos, int surface, string key, double maxDist)
    {
        if (key != "" && _byKey.TryGetValue((key, surface), out var keyed))
        {
            int bestKeyed = keyed[0];
            for (int k = 1; k < keyed.Count; k++) if (DistSq(keyed[k], pos) < DistSq(bestKeyed, pos)) bestKeyed = keyed[k];
            return bestKeyed;
        }
        int best = -1; double bestD = maxDist * maxDist;
        for (int i = 0; i < _published.Count; i++)
            if (_published[i].Surface == surface && DistSq(i, pos) is var d && d <= bestD) { bestD = d; best = i; }
        return best;
    }

    private static double DistSq(int i, double[] pos)
    {
        var p = _published[i].Pos;
        double dx = p[0] - pos[0], dy = p[1] - pos[1], dz = p[2] - pos[2];
        return dx * dx + dy * dy + dz * dz;
    }

    public static PanelState? StateNear(double[] pos, int surface, string key = "", double maxDist = 0.6)
    {
        lock (Gate) { int i = Find(pos, surface, key, maxDist); return i < 0 ? null : _published[i].State; }
    }

    /// <summary>Client: a hash of the published state for this screen (changes when its data changes).</summary>
    public static int SigOf(double[] pos, int surface, string key = "", double maxDist = 0.6)
    {
        lock (Gate) { int i = Find(pos, surface, key, maxDist); return i < 0 ? 0 : _published[i].Sig; }
    }

    /// <summary>The pages this block has, in order.</summary>
    public static List<string> TabsOf(PanelState s)
    {
        var t = new List<string> { TabStatus };
        if (s.Inventories.Count > 0) t.Add(TabInventory);
        if (s.Queue != null) t.Add(TabQueue);
        return t;
    }

    public static string TabLabel(string tab) => tab switch { TabInventory => "INVENTORY", TabQueue => "QUEUE", _ => "STATUS" };

    /// <summary>One-word state for the header.</summary>
    public static (string Text, int Level) StatusWord(PanelState s) =>
        !s.Functional ? ("DAMAGED", 2)
        : s.HasPowerSwitch && !s.Enabled ? ("OFF", 1)
        : !s.Working ? ("NO POWER", 2)
        : ("ONLINE", 0);
}
