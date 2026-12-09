using Keen.Game2.Simulation.GameSystems.Ownership;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Lcd;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Production.ItemConverters;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.ResourceDistribution.Resources;
using Keen.Game2.Simulation.WorldObjects.Items;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Library.Utils;
using SE2Core;
using static Keen.Game2.Simulation.WorldObjects.CubeBlocks.Production.ItemConverters.ItemConverterComponent;

namespace SE2Touchscreen.Game;

/// <summary>
/// Proof 23, server side: "Themed: Info" - a dashboard of tiles (CARGO, PRODUCTION, ITEM COUNT) set up on the screen.
/// The layout lives in the surface's unused Text field (saves with the world, like the time clock). Each tile is
/// refreshed on its own clock (production every second, inventories every few seconds), so many info screens on a
/// grid do not all re-read everything every scan - the "spread the work" idea from SE1's Automatic LCDs.
/// </summary>
internal static partial class Hooks
{
    private sealed class InfoLayout
    {
        public const string Header = "EO_INFO v1";
        public bool Full;
        public bool Set;   // a layout mode was chosen (an empty screen first asks WIDGETS / FULLSCREEN)
        public List<InfoTile> Tiles = new();

        public static InfoLayout Parse(string? text)
        {
            var d = new InfoLayout();
            if (text == null || !text.StartsWith(Header)) return d;
            foreach (var line in text.Split('\n'))
            {
                int eq = line.IndexOf('=');
                if (eq < 0) continue;
                string k = line[..eq].Trim(), v = line[(eq + 1)..].Trim();
                if (k == "full") { d.Full = v == "1"; d.Set = true; }
                else if (k == "tile")
                {
                    var p = v.Split(';');
                    if (p.Length < 6) continue;
                    var items = new List<(string, double)>();
                    if (p.Length > 6)
                        foreach (var it in p[6].Split(',', StringSplitOptions.RemoveEmptyEntries))
                        {
                            var kv = it.Split(':');
                            items.Add((kv[0], kv.Length > 1 && double.TryParse(kv[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var t) ? t : 0));
                        }
                    int.TryParse(p[1], out int w); int.TryParse(p[2], out int h);
                    d.Tiles.Add(new InfoTile(p[0], Math.Clamp(w, 1, 4), Math.Clamp(h, 1, 2), p[3], p[4], p[5], items, p.Length > 7 ? p[7] : "", p.Length > 8 ? p[8] : ""));
                }
            }
            // Rikki: no FULLSCREEN mode (no opened widget, no first-run WIDGETS / FULLSCREEN chooser): an old fullscreen
            // screen becomes widgets, its one tile FULL width, so its right-click menu works like everywhere else
            if (d.Full && d.Tiles.Count > 0) d.Tiles = new() { d.Tiles[0] with { W = 4 } };
            d.Full = false;
            d.Set = true;
            return d;
        }

        public string Serialize()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append(Header).Append('\n').Append("full=").Append(Full ? "1" : "0").Append('\n');
            foreach (var t in Tiles)
                sb.Append("tile=").Append(t.Kind).Append(';').Append(t.W).Append(';').Append(t.H).Append(';').Append(Clean(t.Search)).Append(';')
                  .Append(Clean(t.Type)).Append(';').Append(t.Flags).Append(';')
                  .Append(string.Join(",", t.Items.Select(i => i.Id + ":" + i.Target.ToString(System.Globalization.CultureInfo.InvariantCulture)))).Append(';')
                  .Append(Clean(t.Title)).Append(';').Append(t.Vals.Replace(";", "")).Append('\n');
            return sb.ToString();
        }

        private static string Clean(string s) => new string(s.Where(c => c is not (';' or '\n' or '\r' or '=' or ',' or ':')).ToArray());
    }

    private static readonly (int W, int H)[] InfoSizes = { (1, 1), (2, 1), (2, 2), (3, 1), (3, 2), (4, 1), (4, 2) };

    private static InfoTile NewTile(string kind) => kind switch
    {
        "prod" => new InfoTile("prod", 2, 2, "", "", "idle", new()),
        "count" => new InfoTile("count", 2, 1, "", "", "quota,bar", new()),
        "power" => new InfoTile("power", 2, 2, "", "", "", new()),
        "battery" => new InfoTile("battery", 2, 1, "", "", "fg", new()),   // C2
        "flow" => new InfoTile("flow", 2, 1, "", "", "fg", new()),
        "clock" => new InfoTile("clock", 1, 1, "", "", "", new()),
        "finder" => new InfoTile("finder", 2, 1, "", "", "", new()),   // FIND BY ITEM
        "twr" => new InfoTile("twr", 2, 1, "", "", "", new()),   // C3
        "gasprod" => new InfoTile("gasprod", 2, 1, "", "", "", new()),
        "flight" => new InfoTile("flight", 2, 1, "", "", "", new()),
        "alerts" => new InfoTile("alerts", 2, 1, "", "", "", new()),   // round 4
        "reserves" => new InfoTile("reserves", 2, 1, "", "", "fg", new()),
        "short" => new InfoTile("short", 2, 1, "", "", "", new()),
        "queue" => new InfoTile("queue", 2, 1, "", "", "", new()),
        "cmass" => new InfoTile("cmass", 2, 1, "", "", "", new()),
        "monitor" => new InfoTile("monitor", 2, 1, "", "", "pick", new()),
        "docked" => new InfoTile("docked", 2, 1, "", "", "", new()),
        "notice" => new InfoTile("notice", 2, 1, "", "", "", new()),
        "gas" => new InfoTile("gas", 2, 1, "", "", "", new()),
        "damage" => new InfoTile("damage", 2, 1, "", "", "", new()),
        "switch" or "door" or "conn" or "battmode" or "tankmode" or "light" => new InfoTile(kind, 2, 1, "", "", "", new()),   // C1 controls
        "mjob" or "mneeds" => new InfoTile(kind, 2, 1, "", "", "", new()),   // THIS MACHINE
        "msrc" or "mmode" or "mqueue" => new InfoTile(kind, 2, 1, "", "", "blist", new()),
        "mpick" => new InfoTile(kind, 4, 2, "", "", "blist,per3", new()),
        "mpower" => new InfoTile(kind, 1, 1, "", "", "", new()),
        _ => new InfoTile("cargo", 2, 1, "", "", "bar", new()),
    };

    // per-tile cache: (layout signature, when read, data)
    private static readonly Dictionary<((Entity, int) Lcd, int Tile), (string Sig, long At, InfoTileData Data)> InfoCache = new();
    private static readonly Dictionary<(Entity, int), int> InfoTileCounts = new();
    /// <summary>Tile data shared by every screen that shows the same widget (same settings) on the same grid for the same
    /// owner: ten screens showing a ship's power read it once (multiplayer: many screens).</summary>
    private static readonly Dictionary<(object Scope, long Owner, string Sig), (long At, InfoTileData Data)> SharedTiles = new();
    private static long _sharedSweepAt;
    private static int _sharedHits, _sharedMisses;

    /// <summary>Server read cost per part (logged with the minute line): where a screen read spends its time.</summary>
    private static readonly Dictionary<string, (double Ms, int N)> ReadCost = new();
    private static void Cost(string part, long t0)
    {
        double ms = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        var c = ReadCost.TryGetValue(part, out var v) ? v : default;
        ReadCost[part] = (c.Ms + ms, c.N + 1);
    }
    private static string CostReport()
    {
        string s = string.Join(", ", ReadCost.OrderByDescending(p => p.Value.Ms).Take(10).Select(p => $"{p.Key} {p.Value.Ms:F0} ms/{p.Value.N}"));
        s += $"; shared widget data {_sharedHits} reused, {_sharedMisses} read";
        ReadCost.Clear(); _sharedHits = 0; _sharedMisses = 0;
        return s;
    }

    private static PanelState ReadInfo(Session server, Entity lcd, LcdMultiPanelComponent panel, int surface) =>
        ReadPanel(lcd) with { Info = InfoOf(server, lcd, DashTextOf(lcd, surface, OsText.Parse(panel.GetSurfaceState(surface).Text))) };

    /// <summary>The dashboard for a screen (proof 23 Info screen, proof 24 OS Dashboard app): its tiles' data.</summary>
    private static InfoInfo InfoOf(Session server, Entity lcd, string layoutText)
    {
        var grid = Find<CubeBlockComponent>(lcd)?.Grid;
        string gridName = "GRID";
        try { if (grid != null) gridName = grid.DisplayName.EvaluateText(); } catch { }
        var layout = InfoLayout.Parse(layoutText);
        if (!CanUse(server, lcd)) return new InfoInfo(layout.Full, !layout.Set, new(), new(), new(), gridName, true);

        // step 1: storage blocks of the screen's system, from the data hub (no world-wide search)
        _hubServer = server;
        var invBlocks = SystemInventory(lcd);
        int itemVer = SystemItemVersion(lcd);

        var quotas = GridQuotas(lcd);   // proof 26: grid-wide item quotas
        string qsig = string.Join(",", quotas.Select(q => q.Key + q.Value));
        long now = Environment.TickCount64;
        var data = new List<InfoTileData>();
        for (int i = 0; i < layout.Tiles.Count; i++)
        {
            var t = layout.Tiles[i];
            bool items = t.Kind is "cargo" or "count" or "short" or "alerts" or "cmass";
            long every = t.Kind is "clock" or "twr" ? 1000 : t.Kind is "flight" or "queue" or "cmass" ? (t.Kind == "flight" ? 500 : 1000) : t.Kind is "alerts" or "reserves" ? 2000 : (t.Has("gauge") || t.Has("number") || IsControlKind(t.Kind) || IsMachineKind(t.Kind)) ? 500 : t.Kind == "prod" ? 1000 : t.Kind is "power" or "gas" or "battery" or "flow" or "gasprod" or "monitor" ? 2000 : 3000;   // proof 31b: gauges are live
            // step 1: the game's item events (version in the sig) refresh a tile at once; the timer stays, because hand
            // moves (taking cells out of a battery) raise no event
            string sig = t.Sig() + (t.Kind is "count" or "short" or "alerts" ? qsig : "") + (items ? "|v" + itemVer : "");
            if (InfoCache.TryGetValue((Sk(lcd), i), out var c) && c.Sig == sig && now - c.At < every) { data.Add(c.Data); continue; }
            InfoTileData d;
            // shared between screens: the grid (a cockpit's own lift readings are its own), and the screen owner's access
            object scope = t.Kind is "twr" or "flight" or "cmass" && IsCockpit(lcd) || t.Kind is "notice" || IsMachineKind(t.Kind) ? lcd : (object?)grid ?? lcd;
            long owner = 0;
            try { if (Find<OwnershipComponent>(lcd) is { } own) owner = (long)own.Owner; } catch { }
            var shareKey = (scope, owner, sig);
            if (SharedTiles.TryGetValue(shareKey, out var sh) && now - sh.At < every) { d = sh.Data; _sharedHits++; }
            else
            {
            long tk = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                d = t.Kind == "prod" ? ProdTile(server, lcd, t)
                  : t.Kind == "power" ? PowerTile(lcd, t)   // proof 30
                  : t.Kind is "battery" or "flow" ? BatteryTile(lcd, t)   // C2
                  : t.Kind == "clock" ? new InfoTileData(0, 0, new(), new() { new InfoMachine("STATION TIME", null, null, 0, DateTime.Now.ToString(t.Has("h12") ? "h:mm tt" : "HH:mm", System.Globalization.CultureInfo.InvariantCulture).ToUpperInvariant(), 0, "time") }, new())
                  : t.Kind == "notice" ? new InfoTileData(0, 0, new(), new(), new())
                  : t.Kind == "finder" ? FinderTile(invBlocks, t)
                  : t.Kind == "docked" ? DockedTile(lcd, t)
                  : t.Kind == "twr" ? TwrTile(lcd, t)
                  : t.Kind == "flight" ? FlightTile(lcd, t)
                  : t.Kind == "alerts" ? AlertsTile(server, lcd, t, quotas)
                  : t.Kind == "reserves" ? ReservesTile(lcd, t)
                  : t.Kind == "short" ? ShortTile(lcd, t, quotas)
                  : t.Kind == "queue" ? QueueTile(server, lcd, t)
                  : t.Kind == "cmass" ? CargoMassTile(lcd, t)
                  : t.Kind == "gasprod" ? GasProdTile(lcd, t)
                  : t.Kind == "monitor" ? MonitorTile(lcd, t)
                  : t.Kind == "gas" ? GasTile(lcd, t)
                  : t.Kind == "damage" ? DamageTile(lcd, t)
                  : IsMachineKind(t.Kind) ? MachineTile(server, lcd, t)
                  : IsControlKind(t.Kind) ? ControlTile(lcd, t)
                  : InvTile(t.Kind == "cargo" ? invBlocks.Where(IsCargo).Concat(t.Has("tanks") ? SystemTanks(lcd) : Enumerable.Empty<Entity>()).ToList() : invBlocks, t, quotas);
            }
            catch (Exception ex)
            {
                if (LoggedProd.Add("info:" + t.Kind)) Log.Write($"Proof 23: {t.Kind} tile failed: {ex.GetType().Name}: {ex.Message}");
                d = new InfoTileData(0, 0, new(), null, new());
            }
            Cost("widget " + t.Kind, tk);
            _sharedMisses++;
            SharedTiles[shareKey] = (now, d);
            }
            if (t.Kind != "count") d = d with { Series = RecordHistory(lcd, t, d) };   // proof 31: graphs
            InfoCache[(Sk(lcd), i)] = (sig, now, d);
            data.Add(d);
        }
        // a screen that lost widgets drops their cache (checked only when its count went down: no world-wide key scan)
        var sk0 = Sk(lcd);
        if (InfoTileCounts.TryGetValue(sk0, out int had) && had > layout.Tiles.Count)
            for (int k = layout.Tiles.Count; k < had; k++) InfoCache.Remove((sk0, k));
        InfoTileCounts[sk0] = layout.Tiles.Count;
        if (now - _sharedSweepAt > 30000)
        {
            _sharedSweepAt = now;
            foreach (var k in SharedTiles.Where(p => now - p.Value.At > 30000).Select(p => p.Key).ToList()) SharedTiles.Remove(k);
        }

        // every item on the grid (the ITEM COUNT picker) - only needed while a count tile exists
        var all = new List<PanelItem>();
        // (proof 25: the ITEM COUNT picker now lists the tile's own items - no grid-wide list needed)
        List<string>? grids = null;
        try { grids = SystemNow(lcd).Select(s => s.G.Name).Where(n => n != "").Distinct().ToList(); } catch { }
        return new InfoInfo(layout.Full, !layout.Set, layout.Tiles, data, all, gridName, false, quotas, grids);
    }

    private static IEnumerable<InventoryComponent> InventoriesOf(Entity e) => e.Components.OfType<InventoryComponent>();

    /// <summary>Proof 26d: a block's id for hiding it on a list - its corner cell on the grid (saves with the world,
    /// stays the same when the ship moves).</summary>
    private static string BlockId(Entity e)
    {
        try { if (Find<CubeBlockComponent>(e) is { } cb) { var mn = cb.AABB.Min; return $"b{mn.X}_{mn.Y}_{mn.Z}"; } } catch { }
        return "";
    }

    /// <summary>Proof 26h: gas tanks (hydrogen / oxygen) - resource containers whose block type says TANK.</summary>
    private static bool IsTank(Entity e) => IsPowerStore(e) && BlockRow(e).Type.ToUpperInvariant().Contains("TANK");

    /// <summary>Proof 26b: batteries and tanks hold their cells / gas in an inventory too - they are not storage.</summary>
    private static bool IsPowerStore(Entity e) => e.Components.Any(c => c.GetType().Name.StartsWith("ResourceContainer"));
    /// <summary>CARGO STATS: storage only - no machines (their in / out inventories), no batteries or tanks.</summary>
    private static bool IsCargo(Entity e)
    {
        if (IsPowerStore(e) || e.Components.Any(c => c is ItemConverterComponent)) return false;
        string ty = BlockRow(e).Type.ToUpperInvariant();   // proof 26f: storage only - weapons, reactors, vending, connectors hold items too
        return ty.Contains("CARGO") || ty.Contains("CONTAINER") || ty.Contains("LOCKER") || ty.Contains("STORAGE") || ty.Contains("CONNECTOR");
    }

    /// <summary>Proof 26b: an item's category from the game's own item type (ITEM COUNT filter and grouping).</summary>
    internal static readonly string[] ItemCats = { "ORE", "INGOTS", "COMPONENTS", "CONSUMABLES", "ITEMS", "OTHER" };
    private static readonly Dictionary<string, string> CatCache = new();
    internal static string ItemCat(string id)
    {
        lock (CatCache)
        {
            if (CatCache.TryGetValue(id, out var c)) return c;
            c = "OTHER";
            try
            {
                if (Guid.TryParse(id, out var g) && Singleton<DefinitionManager>.Instance.TryGetDefinition<ItemDefinition>(g, out var def))
                {
                    var ty = def.Type;
                    c = (ty & ItemTypes.Ore) != 0 ? "ORE" : (ty & ItemTypes.Material) != 0 ? "INGOTS" : (ty & ItemTypes.Component) != 0 ? "COMPONENTS"
                      : (ty & ItemTypes.Consumable) != 0 ? "CONSUMABLES" : (ty & ItemTypes.Item) != 0 ? "ITEMS" : "OTHER";
                }
            }
            catch { }
            return CatCache[id] = c;
        }
    }

    /// <summary>SELECT: only the ticked blocks count toward a widget's totals. The rows still list every match, so its
    /// settings can tick more (the widget itself draws only the ticked rows).</summary>
    private static bool Counts(Entity b, InfoTile t)
    {
        if (!t.Has("pick") || t.Kind == "count") return true;
        string id = BlockId(b);
        return t.Items.Any(z => z.Id == id && z.Target > 0);
    }

    private static bool Matches(Entity e, InfoTile t, out TermBlock row)
    {
        row = BlockRow(e);
        if (t.Type != "" && t.Kind is not ("count" or "finder") && !row.Type.Equals(t.Type, StringComparison.OrdinalIgnoreCase)) return false;   // ITEM FINDER: Type is its item text
        return FindOk(e, t, row);
    }

    /// <summary>FIND BY (from the mockup): GRID = blocks on the named grid of the system ("" = every connected grid);
    /// GROUP = blocks in a block group whose name has the text ("" = any group); BLOCK = name (or type) has the text.</summary>
    private static bool FindOk(Entity e, InfoTile t, TermBlock row)
    {
        if (t.Has("fg"))
        {
            if (t.Search == "") return true;
            // WHICH GRID: THIS GRID (the screen's own), SUB GRIDS (on rotors / hinges / pistons), DOCKED (by connector)
            if (t.Search.StartsWith("~"))
                return LinkOf(e) is { } lk && t.Search switch { "~main" => lk == Link.Main, "~sub" => lk == Link.Sub, "~docked" => lk == Link.Docked, _ => true };
            string gn = "";
            try { gn = Find<CubeBlockComponent>(e)?.Grid?.DisplayName.EvaluateText() ?? ""; } catch { }
            return gn.Equals(t.Search, StringComparison.OrdinalIgnoreCase);
        }
        if (t.Has("fr")) return Find<CubeBlockComponent>(e)?.Grid is { } g && GroupBlocks(g, t.Search).Contains(e);
        return t.Search == "" || row.Name.Contains(t.Search, StringComparison.OrdinalIgnoreCase) || row.Type.Contains(t.Search, StringComparison.OrdinalIgnoreCase);
    }

    private static readonly Dictionary<(object Grid, string Text), (long At, HashSet<Entity> Set)> GroupCache = new();
    /// <summary>The blocks of a grid's block groups whose name has the text (sub groups included), cached 3 s.</summary>
    private static HashSet<Entity> GroupBlocks(CubeGridComponent g, string text)
    {
        long now = Environment.TickCount64;
        if (GroupCache.TryGetValue((g, text), out var c) && now - c.At < 3000) return c.Set;
        if (GroupCache.Count > 200) GroupCache.Clear();
        var set = new HashSet<Entity>();
        void Walk(GridGroup gr, bool take)
        {
            bool hit = take || text == "" || (gr.DisplayName ?? "").Contains(text, StringComparison.OrdinalIgnoreCase);
            if (hit) foreach (var b in gr.Blocks) if (b != null) set.Add(b);
            foreach (var sub in gr.SubGroups) Walk(sub, hit);
        }
        try { if (g.Entity.TryGet<CubeGridGroupsComponent>() is { } gc) foreach (var r in gc.RootGroups) Walk(r, false); } catch { }
        GroupCache[(g, text)] = (now, set);
        return set;
    }

    /// <summary>BUTTONS PER GROUP: each block group (sub groups included) whose name has the text, with its blocks.</summary>
    private static List<(string Name, HashSet<Entity> Blocks)> GroupsOf(CubeGridComponent g, string text)
    {
        var list = new List<(string Name, HashSet<Entity> Blocks)>();
        HashSet<Entity> Walk(GridGroup gr)
        {
            var set = new HashSet<Entity>();
            foreach (var b in gr.Blocks) if (b != null) set.Add(b);
            foreach (var sub in gr.SubGroups) set.UnionWith(Walk(sub));
            string n = gr.DisplayName ?? "";
            if (text == "" || n.Contains(text, StringComparison.OrdinalIgnoreCase)) list.Add((n, set));
            return set;
        }
        try { if (g.Entity.TryGet<CubeGridGroupsComponent>() is { } gc) foreach (var r in gc.RootGroups) Walk(r); } catch { }
        return list;
    }

    /// <summary>C2 ITEM FINDER: where items whose name has the text are - one row per item and block, most first.</summary>
    private static InfoTileData FinderTile(List<Entity> blocks, InfoTile t)
    {
        // FIND BY ITEM: the name box is the item text, every block is searched; GRID / GROUP: everything in them
        // (older widgets kept the text in Type)
        var rows = new List<InfoMachine>();
        bool byItem = !t.Has("fg") && !t.Has("fr");
        string text = byItem ? (t.Search != "" ? t.Search : t.Type) : "";
        int n = 0;
        foreach (var b in blocks)
        {
            TermBlock row;
            if (byItem) row = BlockRow(b);
            else if (!Matches(b, t, out row)) continue;
            n++;
            var here = new Dictionary<Guid, (string Name, double Amount)>();
            foreach (var inv in InventoriesOf(b))
                foreach (var s in inv.Items)
                {
                    if (s.Definition == null) continue;
                    string nm = DefName(s.Definition);
                    if (text != "" && !nm.Contains(text, StringComparison.OrdinalIgnoreCase)) continue;
                    var g = s.Definition.Guid;
                    here[g] = here.TryGetValue(g, out var c) ? (c.Name, c.Amount + (double)s.Amount) : (nm, (double)s.Amount);
                }
            foreach (var kv in here)
                rows.Add(new InfoMachine(kv.Value.Name, kv.Key.ToString(), null, kv.Value.Amount, row.Name, 0, BlockId(b) + "." + kv.Key.ToString("N")[..8], Amount(kv.Value.Amount)));
        }
        rows = rows.OrderBy(r => r.Name).ThenByDescending(r => r.Progress).Take(60).ToList();
        return new InfoTileData(n, 0, new(), rows, new(), rows.Count == 0 ? "NOT FOUND" : "");
    }

    /// <summary>C2 DOCKED SHIPS: each ship docked by connector - its name, then POWER (battery %), HYDROGEN and OXYGEN
    /// (tank fill), ICE and AMMO (amounts aboard). SHOW chips leave any of them out (flags nopwr / noh2 / noo2 / noice /
    /// noammo). Rows: the ship (id ship.KEY), then its values indented (id ship.KEY.pwr ..., Product = the ship).</summary>
    private static InfoTileData DockedTile(Entity lcd, InfoTile t)
    {
        var rows = new List<InfoMachine>();
        var ships = SystemNow(lcd).Where(s => s.L == Link.Docked).Select(s => s.G).OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var g in ships)
        {
            string ship = g.Name.ToUpperInvariant(), sid = "ship." + InfoTile.Key(ship);
            double bc = 0, bm = 0;
            var gas = new Dictionary<string, (double Cur, double Max)>();
            foreach (var b in g.Functional)
            {
                if (b.Components.OfType<ResourceContainerComponent>().FirstOrDefault() is not { } rc) continue;
                double cur = 0, max = 0;
                try { cur = (double)rc.CurrentChargeValue; max = (double)rc.MaxChargeValue; } catch { }
                if (!IsTank(b)) { bc += cur; bm += max; continue; }
                string gn = ResName(rc).ToUpperInvariant();
                string key = gn.Contains("HYDRO") ? "h2" : gn.Contains("OXY") ? "o2" : "";
                if (key == "") continue;
                var x = gas.TryGetValue(key, out var gv) ? gv : (0, 0);
                gas[key] = (x.Cur + cur, x.Max + max);
            }
            double ice = 0, ammo = 0;
            foreach (var b in g.Functional.Concat(g.Inventory).Distinct())
                foreach (var inv in InventoriesOf(b))
                    foreach (var st in inv.Items)
                    {
                        if (st.Definition == null) continue;
                        string nm = DefName(st.Definition).ToUpperInvariant();
                        if ((st.Definition.Type & ItemTypes.Ore) != 0 && nm.Contains("ICE")) ice += (double)st.Amount;
                        else if (nm.Contains("AMMO") || nm.Contains("MAGAZINE") || nm.Contains("ROUNDS") || nm.Contains("SHELL") || nm.Contains("MISSILE"))
                        {
                            ammo += (double)st.Amount;
                            if (LoggedRes.Add("ammo:" + nm)) Log.Write($"C2 docked: counting '{nm}' as AMMO");
                        }
                    }
            rows.Add(new InfoMachine(ship, null, ship, 0, "", 3, sid));
            void Val(string k, string label, double frac, string state, int lv, string detail, bool hasBar) =>
                rows.Add(new InfoMachine("  " + label, null, ship, hasBar ? frac : -1, state, lv, sid + "." + k, detail));
            if (!t.Has("nopwr"))
            {
                double f = bm > 0 ? bc / bm : 0;
                Val("pwr", "POWER", f, bm > 0 ? $"{f * 100:0}%" : "NONE", bm > 0 && f < 0.15 ? 1 : bm > 0 ? 0 : 3, bm > 0 ? $"{Short(bc)} / {Short(bm)}" : "", true);
            }
            foreach (var (k, label, flag) in new[] { ("h2", "HYDROGEN", "noh2"), ("o2", "OXYGEN", "noo2") })
            {
                if (t.Has(flag)) continue;
                var gv = gas.TryGetValue(k, out var y) ? y : (0, 0);
                double f = gv.Max > 0 ? gv.Cur / gv.Max : 0;
                Val(k, label, f, gv.Max > 0 ? $"{f * 100:0}%" : "NO TANKS", gv.Max > 0 && f < 0.15 ? 1 : gv.Max > 0 ? 0 : 3, gv.Max > 0 ? $"{Amount(gv.Cur)} / {Amount(gv.Max)} L" : "", true);
            }
            if (!t.Has("noice")) Val("ice", "ICE", 0, Amount(ice), ice > 0 ? 0 : 1, "", false);
            if (!t.Has("noammo")) Val("ammo", "AMMO", 0, Amount(ammo), ammo > 0 ? 0 : 1, "", false);
        }
        return new InfoTileData(ships.Count, 0, new(), rows, new(), ships.Count == 0 ? "NOTHING DOCKED" : $"{ships.Count} DOCKED");
    }

    private static List<PanelItem> Totals(IEnumerable<InventoryComponent> invs)
    {
        var sum = new Dictionary<Guid, (string Name, double Amount)>();
        foreach (var inv in invs)
            foreach (var s in inv.Items)
            {
                if (s.Definition == null) continue;
                var g = s.Definition.Guid;
                if (sum.TryGetValue(g, out var cur)) sum[g] = (cur.Name, cur.Amount + (double)s.Amount);
                else
                {
                    string n = DefName(s.Definition);
                    sum[g] = (n, (double)s.Amount);
                }
            }
        return sum.Select(kv => new PanelItem(kv.Key.ToString(), kv.Value.Name, kv.Value.Amount)).ToList();
    }

    /// <summary>CARGO / ITEM COUNT: matching blocks' inventories - fill by mass (weighted by each inventory's max), item totals.</summary>
    private static InfoTileData InvTile(List<Entity> blocks, InfoTile t, Dictionary<string, double> quotas)
    {
        var types = t.Kind == "count" ? new List<string>() : blocks.Select(b => BlockRow(b).Type).Where(x => x != "").Distinct().OrderBy(x => x).ToList();
        var hit = blocks.Where(b => Matches(b, t, out _)).ToList();
        var invs = hit.Where(b => !IsTank(b) && Counts(b, t)).SelectMany(InventoriesOf).ToList();   // tanks are not part of the cargo total; SELECT: ticked only
        double cur = 0, max = 0, ratioSum = 0;
        foreach (var inv in invs)
        {
            double fill = 0, mass = 0;
            try { fill = (double)inv.GetFillRatio(); } catch { }
            try { mass = inv.DynamicMass; } catch { }
            ratioSum += fill;
            if (fill > 0.0001) { cur += mass; max += mass / fill; }
        }
        // empty inventories have no measurable max: fall back to the plain average when nothing holds anything
        double total = max > 0 ? cur / max : invs.Count > 0 ? ratioSum / invs.Count : 0;
        var items = Totals(invs);
        if (t.Kind == "count")
        {
            // proof 25: every item in the matching blocks, plus targeted items there are none of. Hidden ones are still
            // sent (target -1 in the tile) so its settings can list them; the tile itself leaves them out.
            var have = items.ToDictionary(i => i.Id, i => i);
            foreach (var (id, q) in quotas) if (q > 0 && !id.StartsWith("max.") && !have.ContainsKey(id)) have[id] = new PanelItem(id, NameOfItem(id), 0);   // wanted, none here
            // proof 26b: TYPE on a count tile is the item category (ORE, INGOTS, ...); items come grouped by category
            string cat = ItemCats.Contains(t.Type) ? t.Type : "";   // an older tile may still hold a block type: show all
            types = ItemCats.Where(c => have.Keys.Any(id => ItemCat(id) == c)).ToList();
            if (cat != "" && !types.Contains(cat)) types.Add(cat);
            items = have.Values.Where(i => cat == "" || ItemCat(i.Id) == cat)
                .OrderBy(i => Array.IndexOf(ItemCats, ItemCat(i.Id))).ThenBy(i => i.Name).ToList();
            return new InfoTileData(hit.Count, total, items, null, types);
        }
        // proof 26: CARGO STATS - each container and how full it is (rows reuse InfoMachine: name, fill, "NN%")
        var rows = new List<InfoMachine>();
        foreach (var b in hit)
        {
            double f = 0, bc = 0, bm = 0;
            string unit = "KG";
            if (IsTank(b) && b.Components.OfType<ResourceContainerComponent>().FirstOrDefault() is { } rc)
            {
                // proof 26h: a tank - how much gas it holds
                try { bc = (double)rc.CurrentChargeValue; bm = (double)rc.MaxChargeValue; } catch { }
                f = bm > 0 ? bc / bm : 0; unit = "L";
            }
            else
                foreach (var inv in InventoriesOf(b))
                {
                    try { var ms = inv.Mass; bc += (double)ms.Current; bm += (double)ms.Max; } catch { }
                }
            if (!IsTank(b)) f = bm > 0 ? bc / bm : 0;
            rows.Add(new InfoMachine(BlockRow(b).Name, null, null, f, $"{f * 100:0}%", f > 0.9 ? 1 : 0, BlockId(b), $"{Amount(bc)} / {Amount(bm)} {unit}"));
        }
        rows.Sort((a, b) => b.Progress.CompareTo(a.Progress));
        return new InfoTileData(hit.Count, total, new(), rows, types);
    }

    private static string NameOfItem(string id)
    {
        try
        {
            if (Guid.TryParse(id, out var g) && Singleton<DefinitionManager>.Instance.TryGetDefinition<ItemDefinition>(g, out var def)) return DefName(def);
        }
        catch { }
        return "?";
    }

    /// <summary>PRODUCTION: every matching machine on the grid - its product, progress and a state word.</summary>
    private static InfoTileData ProdTile(Session server, Entity lcd, InfoTile t)
    {
        var grid = Find<CubeBlockComponent>(lcd)?.Grid;
        _hubServer = server;
        var mine = SystemConverters(lcd);   // step 1: the hub
        var types = mine.Select(b => BlockRow(b).Type).Where(x => x != "").Distinct().OrderBy(x => x).ToList();
        var rows = new List<InfoMachine>();
        foreach (var e in mine)
        {
            if (!Matches(e, t, out var row)) continue;
            var job = JobOf(e);
            string? product = job.Recipe ?? job.Assigned ?? job.Next;
            string? item = job.RecipeOut ?? job.AssignedItem ?? job.NextItem;
            string problem = "";
            if (e.Data.TryGet<RecipeFailureReasonData>(out var f) && f.FailureReason != FailureReasons.None)
                problem = f.FailureReason.ToString().ToUpperInvariant().Replace(", ", " / ")
                    .Replace("MISSINGITEMS", "MISSING ITEMS").Replace("INVENTORYFULL", "OUTPUT FULL").Replace("MISSINGRESOURCE", "NO POWER");
            var (state, level) = !row.Functional ? ("DAMAGED", 2)
                : row.Enabled == false ? ("OFF", 3)
                : job.Recipe != null && job.Crafting ? ($"{job.Progress * 100:0}%", 0)
                : product != null ? (problem != "" ? "WAITING: " + problem : "WAITING", 1)
                : ("IDLE", 3);
            if (level == 3 && !t.Has("idle")) continue;
            rows.Add(new InfoMachine(row.Name, item, product, job.Recipe != null ? job.Progress : 0, state, level, BlockId(e)));
        }
        rows.Sort((a, b) => a.Level != b.Level ? a.Level.CompareTo(b.Level) : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return new InfoTileData(rows.Count, 0, new(), rows, types);
    }

    /// <summary>Edits from the screen. Actions: layout:full|widgets, add:kind, del:i, size:i, move:i:+1|-1,
    /// search:i:text, type:i:+1|-1, flag:i:name, item:i:id (toggle), tgt:i:id:delta, reset.</summary>
    private static void HandleInfo(Session server, Entity lcd, string action)
    {
        if (TaggedSurface(lcd) is not { } ts || (byte)ts.Lcd.GetSurfaceState(ts.Surface).Content is not (Skins.Info or Skins.Terminal)) { AnyScreen.SetStatus("Not an info screen"); return; }
        if (!CanUse(server, lcd)) { AnyScreen.SetStatus("Biometrics not recognised"); return; }
        var os = OsText.Parse(ts.Lcd.GetSurfaceState(ts.Surface).Text);   // proof 24: the layout is the screen's [dash] section
        var d = InfoLayout.Parse(DashTextOf(lcd, ts.Surface, os));   // a machine screen not set up yet starts from its default
        var p = action.Split(':', 4);
        int i = p.Length > 1 && int.TryParse(p[1], out var ii) ? ii : -1;
        bool ok = i >= 0 && i < d.Tiles.Count;
        InfoTile? t = ok ? d.Tiles[i] : null;
        switch (p[0])
        {
            case "layout":
                d.Full = false; d.Set = true;   // FULLSCREEN is gone: always widgets
                break;
            case "add" when p.Length > 1:
                if (d.Full && d.Tiles.Count > 0) d.Tiles[0] = NewTile(p[1]); else d.Tiles.Add(NewTile(p[1]));
                d.Set = true;
                AnyScreen.SetStatus("Tile added");
                break;
            case "del" when ok:
                d.Tiles.RemoveAt(i); AnyScreen.SetStatus("Tile removed"); break;
            case "vis" when ok && p.Length > 2:   // proof 31b: VISUAL list / gauge / graph
            {
                var fl = t!.Flags.Split(',', StringSplitOptions.RemoveEmptyEntries).Where(f => f is not ("gauge" or "graph" or "number")).ToList();
                if (p[2] is "gauge" or "graph" or "number") fl.Add(p[2]);
                d.Tiles[i] = t with { Flags = string.Join(",", fl) };
                break;
            }
            case "bmode" when ok && p.Length > 2:   // BUTTONS: EACH BLOCK / PER GROUP / ONE BUTTON
            {
                var fl = t!.Flags.Split(',', StringSplitOptions.RemoveEmptyEntries).Where(f => f is not ("bEach" or "bOne")).ToList();
                if (p[2] == "each") fl.Add("bEach"); else if (p[2] == "one") fl.Add("bOne");
                d.Tiles[i] = t with { Flags = string.Join(",", fl) };
                break;
            }
            case "blook" when ok && p.Length > 2:   // buttons: TILES / LIST / COMPACT
            {
                var fl = t!.Flags.Split(',', StringSplitOptions.RemoveEmptyEntries).Where(f => f is not ("blist" or "bcomp")).ToList();
                if (p[2] == "list") fl.Add("blist"); else if (p[2] == "compact") fl.Add("bcomp");
                d.Tiles[i] = t with { Flags = string.Join(",", fl) };
                break;
            }
            case "range" when ok && p.Length > 2:   // proof 31b: graph window live (2 min) / 15 min / 1 h
            {
                var fl = t!.Flags.Split(',', StringSplitOptions.RemoveEmptyEntries).Where(f => f is not ("rlive" or "r1h")).ToList();
                if (p[2] is "rlive" or "r1h") fl.Add(p[2]);
                d.Tiles[i] = t with { Flags = string.Join(",", fl) };
                break;
            }
            case "size" when ok:
            {
                // proof 26g: only the width is chosen; height follows the rows. Step 1: WIDTH = quarters of the screen,
                // and a new width drops a set PER ROW so the values follow the width again
                var fl = t!.Flags.Split(',', StringSplitOptions.RemoveEmptyEntries).Where(f => PerRowSet(t with { Flags = f }) == 0).ToList();
                d.Tiles[i] = t with { W = t.W % 4 + 1, Flags = string.Join(",", fl) };
                AnyScreen.SetStatus("Width " + WidthLabel(d.Tiles[i].W));
                break;
            }
            case "val" when ok && p.Length > 3:
            {
                // step 3: per-value settings from the right-click menu - val:i:key1,key2:col=hex | on=X | off=X
                var keys = p[2].Split(',', StringSplitOptions.RemoveEmptyEntries);
                int eq = p[3].IndexOf('=');
                string f = eq < 0 ? p[3] : p[3][..eq], val = eq < 0 ? "" : p[3][(eq + 1)..];
                var nt = t!;
                foreach (var k in keys)
                    nt = nt.WithVal(InfoTile.Key(k), e => f switch
                    {
                        "col" => (val.Length == 6 ? val : "", e.Parts, e.Name),
                        "on" when val.Length == 1 => (e.Col, (e.Parts == "" ? InfoTile.AllParts : e.Parts.Replace("-", "")) is var on0 && on0.Contains(val[0]) ? on0 : on0 + val, e.Name),
                        // step 4: SCALE (C / Z) and WARN ZONES (H / L / N) - one letter of each kind
                        "scale" when val is "C" or "Z" => (e.Col, ((e.Parts == "" ? InfoTile.AllParts : e.Parts).Replace("C", "").Replace("Z", "") + val), e.Name),
                        // zones go in lower case: upper case L / N are SHOW's leader and number (choosing a zone wiped them)
                        "zone" when val is "H" or "L" or "N" => (e.Col, ((e.Parts == "" ? InfoTile.AllParts : e.Parts).Replace("H", "").Replace("h", "").Replace("l", "").Replace("n", "") + val.ToLowerInvariant()), e.Name),
                        "off" when val.Length == 1 => (e.Col, (e.Parts == "" ? InfoTile.AllParts : e.Parts).Replace(val, "").Replace("-", "") is { Length: > 0 } left ? left : "-", e.Name),   // "-" = nothing shown
                        _ => e,
                    });
                d.Tiles[i] = nt;
                break;
            }
            case "vname" when ok && p.Length > 2:
            {
                // vname:i:key:text (typed in the menu); empty = the value's own name again
                string nm = p.Length > 3 ? new string(p[3].Trim().Where(c => c is not ('/' or '|' or ';')).ToArray()) : "";
                d.Tiles[i] = t!.WithVal(InfoTile.Key(p[2]), e => (e.Col, e.Parts, nm.ToUpperInvariant()));
                AnyScreen.SetStatus(nm == "" ? "Name reset" : "Renamed");
                break;
            }
            case "setw" when ok && p.Length > 2 && int.TryParse(p[2], out int nw) && nw is >= 1 and <= 4:   // step 2: WIDTH chips
            {
                var fl = t!.Flags.Split(',', StringSplitOptions.RemoveEmptyEntries).Where(f => PerRowSet(t with { Flags = f }) == 0).ToList();
                d.Tiles[i] = t with { W = nw, Flags = string.Join(",", fl) };
                break;
            }
            case "per" when ok && p.Length > 2 && int.TryParse(p[2], out int per):   // step 1: PER ROW (0 = follow the width)
            {
                var fl = t!.Flags.Split(',', StringSplitOptions.RemoveEmptyEntries).Where(f => PerRowSet(t with { Flags = f }) == 0).ToList();
                if (per is >= 1 and <= 6) fl.Add("per" + per);
                d.Tiles[i] = t with { Flags = string.Join(",", fl) };
                break;
            }
            case "move" when ok && p.Length > 2:
            {
                int j = Math.Clamp(i + (p[2] == "-1" ? -1 : 1), 0, d.Tiles.Count - 1);
                (d.Tiles[i], d.Tiles[j]) = (d.Tiles[j], d.Tiles[i]);
                break;
            }
            case "find" when ok && p.Length > 2:   // FIND BY: g grid / r group / b block name (the text starts empty)
            {
                var fl = t!.Flags.Split(',', StringSplitOptions.RemoveEmptyEntries).Where(f => f is not ("fg" or "fr")).ToList();
                if (p[2] is "g" or "r") fl.Add("f" + p[2]);
                d.Tiles[i] = t with { Flags = string.Join(",", fl), Search = "" };
                break;
            }
            case "press" when ok && p.Length > 2:   // C1: a controls widget's button
                if (IsMachineKind(t!.Kind)) PressMachine(server, lcd, t, string.Join(":", p.Skip(2)));
                else PressControl(lcd, t!, string.Join(":", p.Skip(2)));
                break;
            case "tick" when ok && p.Length > 2:   // SELECT: tick / untick one block (target 1 = ticked)
            {
                string id = string.Join(":", p.Skip(2));
                var items = t!.Items.ToList();
                int k = items.FindIndex(x => x.Id == id);
                if (k >= 0 && items[k].Target > 0) items.RemoveAt(k); else if (k >= 0) items[k] = (id, 1); else items.Add((id, 1));
                d.Tiles[i] = t with { Items = items };
                break;
            }
            case "ffind" when ok:   // ITEM FINDER: the item text (kept in Type)
                d.Tiles[i] = t! with { Type = new string((p.Length > 2 ? string.Join(":", p.Skip(2)) : "").Where(c => c is not (';' or ',' or ':' or '=' or '\n' or '\r')).ToArray()).Trim() }; break;
            case "note" when ok:   // NOTICE BOARD text
                d.Tiles[i] = t! with { Search = NoteEscape(p.Length > 2 ? string.Join(":", p.Skip(2)) : "") }; break;
            case "search" when ok:
                d.Tiles[i] = t! with { Search = p.Length > 2 ? string.Join(":", p.Skip(2)) : "" }; break;
            case "type" when ok && p.Length > 2:
            {
                var types = InfoCache.TryGetValue((Sk(lcd), i), out var c) ? c.Data.Types : new();
                int k = types.FindIndex(x => x.Equals(t!.Type, StringComparison.OrdinalIgnoreCase)) + 1;   // 0 = all
                int n = types.Count + 1;
                k = ((k + (p[2] == "-1" ? -1 : 1)) % n + n) % n;
                d.Tiles[i] = t! with { Type = k == 0 ? "" : types[k - 1] };
                break;
            }
            case "flag" when ok && p.Length > 2:
            {
                var fl = t!.Flags.Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();
                if (!fl.Remove(p[2]))
                {
                    fl.Add(p[2]);
                    if (p[2] == "gauge") fl.Remove("graph");   // proof 31: one display style at a time
                    if (p[2] == "graph") fl.Remove("gauge");
                }
                d.Tiles[i] = t with { Flags = string.Join(",", fl) };
                break;
            }
            case "unhide" when ok:   // the menu's SHOW n HIDDEN: every hidden row / button shows again
                d.Tiles[i] = t! with { Items = t.Items.Where(x => x.Target >= 0).ToList() };
                break;
            case "item" when ok && p.Length > 2:
            {
                // proof 25: ITEM COUNT shows every item; this hides / shows one (hidden = target -1)
                var items = t!.Items.ToList();
                int k = items.FindIndex(x => x.Id == p[2]);
                if (k >= 0 && items[k].Target < 0) items.RemoveAt(k);
                else if (k >= 0) items[k] = (p[2], -1);
                else items.Add((p[2], -1));
                d.Tiles[i] = t with { Items = items };
                break;
            }
            case "tgt" when ok && p.Length > 3:
            {
                // proof 26: quotas are grid-wide (every screen on the grid shares them; later the auto-queue reads them)
                double delta = double.TryParse(p[3], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var dv) ? dv : 0;
                var q = GridQuotas(lcd);
                double next = Math.Max(0, (q.TryGetValue(p[2], out var cur) ? cur : 0) + delta);
                if (next > 0) q[p[2]] = next; else q.Remove(p[2]);
                string qs = QuotaText(q);
                os.SetSection("quotas", qs);
                SaveQuotasOnGrid(lcd, qs);
                var items = t!.Items.Where(x => !(x.Id == p[2] && x.Target < 0)).ToList();   // a quota also un-hides it here
                d.Tiles[i] = t with { Items = items };
                AnyScreen.SetStatus(next > 0 ? $"Grid quota {Amount(next)}" : "No quota");
                break;
            }
            case "title" when ok:
                {
                    // the mockup: an empty name = no header (title, rule and sub line go; the widget is just its content)
                    string nt = p.Length > 2 ? string.Join(":", p.Skip(2)).Trim() : "";
                    var tf = t!.Flags.Split(',', StringSplitOptions.RemoveEmptyEntries).Where(f => f != "nohead").ToList();
                    if (nt == "") tf.Add("nohead");
                    d.Tiles[i] = t with { Title = nt, Flags = string.Join(",", tf) };
                    AnyScreen.SetStatus(nt == "" ? "No name: no header" : "Renamed");
                }
                break;
            case "quota" when ok && p.Length > 3:
            case "qmax" when ok && p.Length > 3:
            case "qstep" when ok && p.Length > 3:
            {
                // proof 26b: a typed quota (absolute) or a wheel notch (qstep +1 / -1; the step follows the size: 1, 10, 100...)
                // QUOTA MIN = the item's id; MAX (from a counter's menu) = "max." + id, in the same grid-wide list
                var q = GridQuotas(lcd);
                string qk = p[0] == "qmax" ? "max." + p[2] : p[2];
                double cur = q.TryGetValue(qk, out var cq) ? cq : 0, next;
                double.TryParse(p[3], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var val);
                if (p[0] is "quota" or "qmax") next = Math.Max(0, Math.Round(val));
                else
                {
                    double basis = val > 0 ? cur : cur - 1;
                    double step = basis < 10 ? 1 : Math.Pow(10, Math.Floor(Math.Log10(basis)));
                    next = Math.Max(0, cur + Math.Sign(val) * step);
                }
                if (next > 0) q[qk] = next; else q.Remove(qk);
                string qs = QuotaText(q);
                os.SetSection("quotas", qs);
                SaveQuotasOnGrid(lcd, qs);
                AnyScreen.SetStatus(p[0] == "qmax" ? (next > 0 ? $"Grid max {Amount(next)}" : "No max") : next > 0 ? $"Grid quota {Amount(next)}" : "No quota");
                break;
            }
            case "reset":
                d = new InfoLayout(); AnyScreen.SetStatus("Screen cleared"); break;
            default: return;
        }
        var state = ts.Lcd.GetSurfaceState(ts.Surface);
        os.SetSection("dash", d.Set || d.Tiles.Count > 0 ? d.Serialize() : "");
        state.Text = os.Serialize();
        ts.Lcd.SetSurfaceState(ts.Surface, in state);
        foreach (var k in InfoCache.Keys.Where(k => k.Lcd == Sk(lcd)).ToList()) InfoCache.Remove(k);   // re-read now
        Log.Write($"Proof 23: info screen '{BlockRow(lcd).Name}': {action} -> {d.Tiles.Count} tile(s), {(d.Full ? "fullscreen" : "widgets")}");
    }
}
