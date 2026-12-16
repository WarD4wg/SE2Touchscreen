using System.Text.Json;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Lcd;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Production.ItemConverters;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.ResourceDistribution.Resources;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Components;
using SE2Core;

namespace SE2Touchscreen.Game;

/// <summary>
/// Production screen manager. A production block with several screens works like a cockpit: its
/// biggest OS screen is the MAIN display (the machine page + SCREENS), the others (the keyboard strip) show widgets
/// only, set up from SCREENS. THIS MACHINE widgets act on the block the screen is on (else the nearest machine on the
/// grid): ACTIVE RECIPE, REQUIREMENTS, SOURCE PRIORITY, MODE, POWER.
/// SAVE AS DEFAULT (SCREENS, on a machine) stores that block's widget screens and source priority lists for its
/// block type; a machine of that type that was never set up uses them.
/// </summary>
internal static partial class Hooks
{
    /// <summary>A production block (anything with an item converter).</summary>
    private static bool IsMachineBlock(Entity e) => Find<ItemConverterComponent>(e) != null && Find<CubeBlockComponent>(e) != null;

    /// <summary>THIS BLOCK widgets act on the screen's own block only (a gravity generator must not borrow the
    /// smelter next door).</summary>
    private static Entity? MachineOfScreen(Entity lcd) => IsMachineBlock(lcd) ? lcd : null;

    /// <summary>The key defaults are saved under: the block's type and how many screens it has.</summary>
    private static string MachineTypeKey(Entity e)
    {
        int n = Find<LcdMultiPanelComponent>(e)?.SurfaceCount ?? 0;
        return $"{BlockRow(e).Type}#{n}";
    }

    // ---------------------------------------------------------------- widget data (server)

    private static InfoTileData MachineTile(Session server, Entity lcd, InfoTile t)
    {
        var rows = new List<InfoMachine>();
        if (t.Kind == "mpower" && !IsMachineBlock(lcd))
        {
            // any block with a power switch: on / off and whether it is working
            if (Find<PowerableBlockComponent>(lcd) is { } pb)
            {
                var row = BlockRow(lcd);
                rows.Add(new InfoMachine(row.Name, null, null, 0, pb.Enabled ? "ON" : "OFF", pb.Enabled ? 0 : 1, "power", !pb.Enabled ? "STANDBY" : row.Working ? "WORKING" : "NOT WORKING"));
            }
            else rows.Add(new InfoMachine("NO POWER SWITCH", null, null, 0, "", 3, "none"));
            return new InfoTileData(1, 0, new(), rows, new());
        }
        var m = MachineOfScreen(lcd);
        if (m == null || Find<ItemConverterComponent>(m) is not { } conv)
        {
            rows.Add(new InfoMachine("NOT A PRODUCTION BLOCK", null, null, 0, "REMOVE THIS WIDGET", 3, "none"));
            return new InfoTileData(0, 0, new(), rows, new());
        }
        var job = JobOf(m);
        return t.Kind switch
        {
            "mjob" => JobTile(m, conv, job),
            "mneeds" => NeedsTile(m, job),
            "msrc" => SourcesTile(m, conv, job),
            "mpick" => PickerTile(m, conv, job),
            "mqueue" => QueueTile(m, conv, job),
            "mmode" => ModeTile(job),
            "mpower" => MachinePowerTile(m, job),
            _ => new InfoTileData(1, 0, new(), new(), new()),
        };
    }

    /// <summary>ACTIVE RECIPE.</summary>
    private static InfoTileData JobTile(Entity m, ItemConverterComponent conv, ProdInfo job)
    {
        var rows = new List<InfoMachine>();
        bool on = Find<PowerableBlockComponent>(m)?.Enabled ?? true;
        // ACTIVE RECIPE: the job ("job": time left in Product, the status word in State), how many of it wait
        // ("count") and the jobs after it ("next.k"); the screen picks what to show (LAYOUT, SHOW)
        string? item = job.RecipeOut ?? job.AssignedItem ?? job.NextItem;
        string product = job.Recipe ?? job.Assigned ?? job.Next ?? (job.AssignMode ? "NOTHING ASSIGNED" : "NO JOB");
        bool making = job.Recipe != null && job.Crafting;
        string missing = MissingInput(m, job);
        var (st, lv) = !on ? ("OFF", 3)
            : making ? ("MAKING", 0)
            : item != null ? (missing != "" ? "NEED " + missing : "WAITING FOR INPUTS", 1)
            : ("IDLE", 3);
        rows.Add(new InfoMachine(product, item, making ? MTime(job.SecondsLeft) : "", job.Recipe != null ? job.Progress : 0, st, lv, "job",
            job.Assigned != null ? "ASSIGNED" : job.Recipe != null ? "CURRENT JOB" : job.Next != null ? "NEXT IN QUEUE" : ""));
        var queue = QueueOf(m, playerOnly: true).Select(q => (Item: q.Recipe.Outputs.Length > 0 ? q.Recipe.Outputs[0].Item.Guid.ToString() : null, q.Recipe, q.Times)).ToList();
        int waiting = queue.Where(q => q.Item != null && q.Item == item).Sum(q => q.Times);
        if (waiting > 0) rows.Add(new InfoMachine("QUEUED", item, null, 0, $"x{waiting}", 3, "count"));
        var groups = GroupsOf(conv);
        int k = 0;
        foreach (var q in queue.Skip(making ? 1 : 0).Take(3))
        {
            int gi = GroupIndexOf(conv, q.Recipe);
            rows.Add(new InfoMachine(gi >= 0 ? groups[gi].Name : "?", q.Item, null, 0, $"x{q.Times}", 3, "next." + k++));
        }
        rows.AddRange(ProductRows(m, conv, job));   // for the product pop-up (a click on the big icon)
        return new InfoTileData(1, 0, new(), rows, new());
    }

    /// <summary>INPUTS NEEDED: what the job needs and what the grid holds.</summary>
    private static InfoTileData NeedsTile(Entity m, ProdInfo job)
    {
        var rows = new List<InfoMachine>();
        var stock = GridStock(m);
        foreach (var n in job.Needs ?? new())
        {
            double have = Guid.TryParse(n.ItemId, out var g) && stock.TryGetValue(g, out var h) ? h : 0;
            rows.Add(new InfoMachine(n.Name, n.ItemId, null, n.Amount > 0 ? Math.Clamp(have / n.Amount / 10, 0, 1) : 1,
                $"HAVE {Amount(have)}  //  NEED {Amount(n.Amount)}", have >= n.Amount ? 0 : 2, "in." + n.ItemId));
        }
        if (rows.Count == 0) rows.Add(new InfoMachine("NOTHING TO MAKE", null, null, 0, "", 3, "none"));
        return new InfoTileData(1, 0, new(), rows, new());
    }

    /// <summary>SOURCES: where the product's input comes from, in the order tried.</summary>
    private static InfoTileData SourcesTile(Entity m, ItemConverterComponent conv, ProdInfo job)
    {
        var rows = new List<InfoMachine>();
        var g = ProductGroup(m, conv, job);
        if (g == null) { rows.Add(new InfoMachine("NO PRODUCT", null, null, 0, "CHOOSE ONE FIRST", 3, "none")); return new InfoTileData(1, 0, new(), rows, new()); }
        if (g.Sources.Count < 2) { rows.Add(new InfoMachine(SourceName(g.Sources[0]), SourceKey(g.Sources[0]).ToString(), null, 0, "ONLY SOURCE", 0, "none")); return new InfoTileData(1, 0, new(), rows, new()); }
        var order = SourceOrder(m, g, out bool custom);
        var use = ChooseSource(m, g, out _);
        var stock = GridStock(m);
        int k = 0;
        foreach (var r in order)
        {
            k++;
            bool inUse = r == use, has = HasStock(r, stock);
            string extra = ExtrasOf(r);
            rows.Add(new InfoMachine($"{k}. {SourceName(r)}", SourceKey(r).ToString(), g.Name, 0,
                inUse ? "IN USE" : has ? "IN STOCK" : "NONE", inUse ? 0 : has ? 3 : 2, "src." + SourceKey(r).ToString("N"),
                $"YIELD {YieldOf(r) * 100:0}%" + (extra != "" ? "  ·  + " + extra.ToUpperInvariant() : "")));
        }
        if (custom) rows.Add(new InfoMachine("DEFAULT ORDER", null, null, 0, "RESET", 3, "reset", "BEST YIELD FIRST"));
        return new InfoTileData(order.Count, 0, new(), rows, new(), g.Name.ToUpperInvariant());
    }

    /// <summary>PRODUCT PICKER.</summary>
    private static InfoTileData PickerTile(Entity m, ItemConverterComponent conv, ProdInfo job)
    {
        var rows = new List<InfoMachine>();
        // PRODUCT PICKER: one button per product (LAYOUT BUTTONS), or one CHOOSE button that opens the product
        // pop-up (LAYOUT CHOOSE); both read the same rows
        rows.AddRange(ProductRows(m, conv, job));
        if (rows.Count == 1) rows.Add(new InfoMachine("NO RECIPES", null, null, 0, "", 3, "none"));
        return new InfoTileData(rows.Count, 0, new(), rows, new(), job.AssignMode ? "ASSIGN MODE  ·  CLICK TO ASSIGN" : "QUEUE MODE  ·  CLICK TO ADD ONE");
    }

    /// <summary>QUEUE.</summary>
    private static InfoTileData QueueTile(Entity m, ItemConverterComponent conv, ProdInfo job)
    {
        var rows = new List<InfoMachine>();
        // QUEUE: the player's one-off jobs, in order; click = take one off
        var groups = GroupsOf(conv);
        int n = 0;
        foreach (var (r, times) in QueueOf(m, playerOnly: true))
        {
            if (times >= AssignMinTimes) continue;
            int gi = GroupIndexOf(conv, r);
            string nm = gi >= 0 ? groups[gi].Name : "?";
            rows.Add(new InfoMachine(nm, r.Outputs.Length > 0 ? r.Outputs[0].Item.Guid.ToString() : null, null, 0, "x" + times, n == 0 && job.Crafting ? 0 : 3, $"q.{gi}.{n}",
                n == 0 && job.Crafting ? "RUNNING  ·  CLICK = REMOVE ONE" : "CLICK = REMOVE ONE"));
            n++;
        }
        if (rows.Count == 0) rows.Add(new InfoMachine(job.AssignMode ? "ASSIGN MODE" : "QUEUE EMPTY", null, null, 0, "", 3, "none", job.AssignMode ? "NO ONE-OFF JOBS" : "ADD JOBS WITH THE PRODUCT PICKER"));
        return new InfoTileData(n, 0, new(), rows, new(), $"{n} JOB(S)");
    }

    /// <summary>MODE: QUEUE / ASSIGN, and REQUESTS.</summary>
    private static InfoTileData ModeTile(ProdInfo job)
    {
        var rows = new List<InfoMachine>();
        rows.Add(new InfoMachine("MODE", null, null, 0, job.AssignMode ? "ASSIGN" : "QUEUE", job.AssignMode ? 1 : 0, "mode",
            job.AssignMode ? "ONE PRODUCT, NONSTOP" : "ONE-OFF JOBS"));
        if (!job.AssignMode) rows.Add(new InfoMachine("REQUESTS", null, null, 0, job.RequestsOn ? "ON" : "OFF", job.RequestsOn ? 0 : 1, "req",
            job.RequestsOn ? "OTHER MACHINES MAY QUEUE HERE" : "PERSONAL USE ONLY"));
        return new InfoTileData(1, 0, new(), rows, new());
    }

    /// <summary>POWER on a machine: on / off and what it is doing.</summary>
    private static InfoTileData MachinePowerTile(Entity m, ProdInfo job)
    {
        var rows = new List<InfoMachine>();
        bool on = Find<PowerableBlockComponent>(m)?.Enabled ?? true;
        string name = BlockRow(m).Name;
        string state = !on ? "STANDBY" : job.Crafting ? "WORKING" : (job.RecipeOut ?? job.AssignedItem ?? job.NextItem) != null ? "WAITING" : "IDLE";
        rows.Add(new InfoMachine(name, null, null, 0, on ? "ON" : "OFF", on ? 0 : 1, "power", state));
        return new InfoTileData(1, 0, new(), rows, new());
    }

    /// <summary>The product pop-up's rows (PRODUCT PICKER and ACTIVE RECIPE): "cur" = what the machine makes now - the
    /// assigned product in ASSIGN mode, else the running or next job - then one row per product ("p.N", State = x queued
    /// or ASSIGNED). Product holds the mode (ASSIGN / QUEUE): a pick in ASSIGN mode closes the pop-up.</summary>
    private static List<InfoMachine> ProductRows(Entity m, ItemConverterComponent conv, ProdInfo job)
    {
        string mode = job.AssignMode ? "ASSIGN" : "QUEUE";
        string? curName = job.AssignMode ? job.Assigned : job.Recipe ?? job.Next;
        string? curItem = job.AssignMode ? job.AssignedItem : job.RecipeOut ?? job.NextItem;
        var rows = new List<InfoMachine> { new(curName ?? "CHOOSE PRODUCT", curItem, mode, 0, curName != null ? (job.AssignMode ? "ASSIGNED" : "IN QUEUE") : "", curName != null ? 0 : 3, "cur") };
        var queued = QueuedPerGroup(m, conv);
        foreach (var r in RecipesOf(m))
        {
            bool isA = r.Index == job.AssignedIndex;
            int qn = queued.TryGetValue(r.Index, out var c) ? c : 0;
            string st = job.AssignMode ? (isA ? "ASSIGNED" : "") : qn > 0 ? "x" + qn : "";
            rows.Add(new InfoMachine(r.Name, r.ItemId, mode, 0, st, isA || qn > 0 ? 0 : 3, "p." + r.Index,
                r.Sources > 1 ? "FROM " + r.Source.ToUpperInvariant() : r.Inputs.ToUpperInvariant()));
        }
        return rows;
    }
    /// <summary>The first input of the job that the grid does not hold enough of ("" = none short).</summary>
    private static string MissingInput(Entity m, ProdInfo job)
    {
        if (job.Needs is not { Count: > 0 } needs) return "";
        var stock = GridStock(m);
        foreach (var n in needs)
            if ((Guid.TryParse(n.ItemId, out var g) && stock.TryGetValue(g, out var h) ? h : 0) < n.Amount) return n.Name.ToUpperInvariant();
        return "";
    }

    /// <summary>ACTIVE RECIPE's SHOW parts (switched off and on like other widgets' parts). Default on =
    /// the flag turns it off.</summary>
    internal static readonly (string Label, string Flag, bool Default)[] JobParts =
        { ("ICON", "noicon", true), ("TXT", "notxt", true), ("BAR", "nobar", true), ("%", "nopct", true), ("TIME", "notime", true),
          ("STATUS", "nostat", true), ("#", "jcount", false), ("NEXT", "nonext", true) };
    internal static bool JobShows(InfoTile t, string flag) => JobParts.First(f => f.Flag == flag) is var f && t.FieldOn(flag, f.Default);

    private static string MTime(double s) => s >= 3600 ? $"{(int)s / 3600}:{(int)s / 60 % 60:00}:{(int)s % 60:00}" : $"{(int)s / 60}:{(int)s % 60:00}";

    /// <summary>The Ctrl / Shift amount a press carries (".n10" on the end of its id), 1 without.</summary>
    private static int PressAmount(string id)
    {
        int k = id.LastIndexOf(".n", StringComparison.Ordinal);
        return k > 0 && int.TryParse(id[(k + 2)..], out int n) ? Math.Clamp(n, 1, 1000) : 1;
    }

    /// <summary>How many one-off crafts wait per product group (the player's jobs only).</summary>
    private static Dictionary<int, int> QueuedPerGroup(Entity m, ItemConverterComponent conv)
    {
        var d = new Dictionary<int, int>();
        foreach (var (r, times) in QueueOf(m, playerOnly: true))
        {
            if (times >= AssignMinTimes) continue;
            int gi = GroupIndexOf(conv, r);
            if (gi >= 0) d[gi] = (d.TryGetValue(gi, out var c) ? c : 0) + times;
        }
        return d;
    }

    /// <summary>The product the machine is on: assigned, else running, else next in the queue.</summary>
    private static RecipeGroup? ProductGroup(Entity m, ItemConverterComponent conv, ProdInfo job)
    {
        string? item = job.AssignedItem ?? job.RecipeOut ?? job.NextItem;
        if (item == null || !Guid.TryParse(item, out var g)) return null;
        return GroupsOf(conv).FirstOrDefault(x => x.Item == g);
    }

    /// <summary>press:i:id on a THIS MACHINE widget: the button as a machine action (MachineActions.cs).</summary>
    private static void PressMachine(Session server, Entity lcd, InfoTile t, string id)
    {
        if (id == "power" && !IsMachineBlock(lcd)) { MachineAct(server, lcd, id, () => TogglePower(lcd)); return; }
        var m = MachineOfScreen(lcd);
        if (m == null || Find<ItemConverterComponent>(m) is not { } conv) { Answer("Not a production block"); return; }
        MachineAct(server, m, id, () => id switch
        {
            "power" => TogglePower(m),
            "mode" => SetMode(m, !AssignMode(m)),
            "req" => ToggleRequests(m),
            "reset" => ProductGroup(m, conv, JobOf(m)) is { } g0 ? SetSourceOrder(m, conv, g0, null) : "",
            _ when id.StartsWith("p.") && int.TryParse(id.Split('.')[1], out int pi) => PressProduct(m, pi, PressAmount(id)),
            _ when id.StartsWith("q.") && int.TryParse(id.Split('.')[1], out int qi) => RemoveJobs(m, qi, PressAmount(id)),
            _ when id.StartsWith("src.") && Guid.TryParse(id[4..], out var key) && ProductGroup(m, conv, JobOf(m)) is { } g => SourceToTop(m, g, key),
            _ => "",
        });
    }

    // ---------------------------------------------------------------- default layouts

    /// <summary>The widget layout a machine screen shows: its own [dash] section, else the default saved for its block
    /// type, else a starter layout (power, active recipe, source priority) - only on a machine's widget screens.</summary>
    private static string DashTextOf(Entity e, int surface, OsText os)
    {
        string own = os.Section("dash");
        if (own != "" || IsCockpit(e) || Find<LcdMultiPanelComponent>(e) is not { } lcd) return own;
        int main = CockpitMain(e, lcd);
        if (main < 0) return own;
        if (MachineDefaults.DashFor(MachineTypeKey(e), surface) is { } saved) return saved;
        // the main display is the block's HOME: a machine gets the whole machine page as widgets
        if (main == surface) return IsMachineBlock(e) ? StarterMain : own;
        if (!IsMachineBlock(e)) return StarterBlockDash;
        // SOURCE PRIORITY only where there is a choice of source (vanilla recipes: one source per product)
        return Find<ItemConverterComponent>(e) is { } conv && HasMergedRecipes(conv) ? StarterDash : StarterDashOneSource;
    }

    private const string StarterMain = "EO_INFO v1\nfull=0\ntile=mjob;2;1;;;;;;\ntile=mmode;2;1;;;blist;;;\ntile=mpick;4;2;;;blist,per3;;;\ntile=mqueue;2;1;;;blist;;;\ntile=mneeds;2;1;;;;;;\n";
    private const string StarterBlockDash = "EO_INFO v1\nfull=0\ntile=mpower;2;1;;;;;;\n";
    private const string StarterDash = "EO_INFO v1\nfull=0\ntile=mpower;1;1;;;blist;;;\ntile=mjob;2;1;;;;;;\ntile=msrc;1;1;;;blist;;;\n";
    private const string StarterDashOneSource = "EO_INFO v1\nfull=0\ntile=mpower;1;1;;;blist;;;\ntile=mjob;2;1;;;;;;\n";

    /// <summary>SCREENS > SAVE AS DEFAULT: this machine's widget screens and source priority lists become the default
    /// for every machine of its type that was never set up.</summary>
    private static string SaveMachineDefault(Entity e)
    {
        if (IsCockpit(e) || Find<LcdMultiPanelComponent>(e) is not { } lcd) return "Not on cockpits";
        int main = CockpitMain(e, lcd);
        if (main < 0) return "Only on a block with a keyboard screen";
        var dash = new Dictionary<string, string>();
        for (int i = 0; i < lcd.SurfaceCount; i++)
        {
            var st = lcd.GetSurfaceState(i);   // the main display too: its home is widgets now
            if (!IsOsContent((byte)st.Content)) continue;
            dash[i.ToString()] = DashTextOf(e, i, OsText.Parse(st.Text));
        }
        var prefs = MergePrefs(e);
        string merge = MergeText(prefs);
        string key = MachineTypeKey(e);
        MachineDefaults.Save(key, dash, merge);
        Log.Write($"Machine defaults: saved '{key}' - {dash.Count} screen(s), {prefs.Count} priority list(s)");
        return $"Default saved for every {BlockRow(e).Type}";
    }

    /// <summary>Defaults per machine type, in %APPDATA%\SpaceEngineers2\Touchscreen\machine-defaults.json (the server's
    /// file in multiplayer). Loaded once; written on SAVE AS DEFAULT.</summary>
    internal static class MachineDefaults
    {
        private sealed class Entry { public Dictionary<string, string> Dash { get; set; } = new(); public string Merge { get; set; } = ""; }
        private static Dictionary<string, Entry>? _all;
        private static string PathOf => DataFolder.Path("machine-defaults.json");

        private static Dictionary<string, Entry> All()
        {
            if (_all != null) return _all;
            try { _all = File.Exists(PathOf) ? JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllText(PathOf)) : null; }
            catch (Exception ex) { Log.Write($"Machine defaults: {PathOf} unreadable ({ex.Message}) - starting empty"); }
            return _all ??= new();
        }

        public static string? DashFor(string key, int surface) => All().TryGetValue(key, out var e) && e.Dash.TryGetValue(surface.ToString(), out var d) && d != "" ? d : null;
        public static string? MergeFor(string key) => All().TryGetValue(key, out var e) && e.Merge != "" ? e.Merge : null;

        public static void Save(string key, Dictionary<string, string> dash, string merge)
        {
            All()[key] = new Entry { Dash = dash, Merge = merge };
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(PathOf)!);
                File.WriteAllText(PathOf, JsonSerializer.Serialize(_all, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch (Exception ex) { Log.Write($"Machine defaults: could not write {PathOf}: {ex.Message}"); }
        }
    }
}
