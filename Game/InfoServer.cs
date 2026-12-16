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
        public bool Set;   // a layout mode was chosen (an empty screen first asks WIDGETS / FULLSCREEN)
        public bool Sided = true;   // Rikki 2026-12-16: each widget's side is saved (colr = RIGHT); older screens get it on first look
        public List<InfoTile> Tiles = new();

        public static InfoLayout Parse(string? text)
        {
            var d = new InfoLayout();
            if (text == null || !text.StartsWith(Header)) return d;
            d.Sided = false;   // saved text: Sided only with its sides=1 line
            bool full = false;
            foreach (var line in text.Split('\n'))
            {
                int eq = line.IndexOf('=');
                if (eq < 0) continue;
                string k = line[..eq].Trim(), v = line[(eq + 1)..].Trim();
                if (k == "full") full = v == "1";
                else if (k == "sides") d.Sided = v == "1";
                else if (k == "tile")
                {
                    var p = v.Split(';');
                    if (p.Length < 6) continue;
                    var items = new List<(string, double)>();
                    if (p.Length > 6)
                        foreach (var it in p[6].Split(',', StringSplitOptions.RemoveEmptyEntries))
                        {
                            int c = it.LastIndexOf(':');   // the mark is after the LAST colon: ids like sum:net hold one too
                            items.Add(c < 0 ? (it, 0) : (it[..c], double.TryParse(it[(c + 1)..], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var t) ? t : 0));
                        }
                    int.TryParse(p[1], out int w); int.TryParse(p[2], out int h);
                    d.Tiles.Add(OldFindByGrid(new InfoTile(p[0], Math.Clamp(w, 1, 4), Math.Clamp(h, 1, 2), p[3], p[4], p[5], items, p.Length > 7 ? p[7] : "", p.Length > 8 ? p[8] : "")));
                }
            }
            // Rikki: no FULLSCREEN mode (no opened widget, no first-run WIDGETS / FULLSCREEN chooser): an old fullscreen
            // screen becomes widgets, its one tile FULL width, so its right-click menu works like everywhere else
            if (full && d.Tiles.Count > 0) d.Tiles = new() { d.Tiles[0] with { W = 4 } };
            d.Set = true;
            return d;
        }

        public string Serialize()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append(Header).Append('\n');
            if (Sided) sb.Append("sides=1\n");
            foreach (var t in Tiles)
                sb.Append("tile=").Append(t.Kind).Append(';').Append(t.W).Append(';').Append(t.H).Append(';').Append(Clean(t.Search)).Append(';')
                  .Append(Clean(t.Type)).Append(';').Append(t.Flags).Append(';')
                  .Append(string.Join(",", t.Items.Select(i => i.Id + ":" + i.Target.ToString(System.Globalization.CultureInfo.InvariantCulture)))).Append(';')
                  .Append(Clean(t.Title)).Append(';').Append(t.Vals.Replace(";", "")).Append('\n');
            return sb.ToString();
        }

        private static string Clean(string s) => new string(s.Where(c => c is not (';' or '\n' or '\r' or '=' or ',' or ':')).ToArray());
    }

    /// <summary>Card 6: the old FIND BY GRID picked one part of the system (Search "~main", "~sub", "~docked" or a grid's
    /// name). Now INCLUDE picks the parts and FIND BY GRID makes a row per grid: an old one becomes BLOCK (a row per block,
    /// as it read) with the same parts included.</summary>
    private static InfoTile OldFindByGrid(InfoTile t)
    {
        if (!t.Has("fg")) return t;
        var n = t.WithFlag("fg", false) with { Search = "" };
        foreach (var f in t.Search switch { "~main" => new[] { "nosub" }, "~sub" => Array.Empty<string>(), _ => new[] { "dock", "mag" } })
            n = n.WithFlag(f, true);
        return n;
    }

    /// <summary>A new widget as its sheet starts it (WidgetKinds.cs): size and starting flags.</summary>
    private static InfoTile NewTile(string kind)
    {
        var k = WidgetKinds.Of(kind);
        return new InfoTile(k.Id, k.W, k.H, "", "", k.Flags, new());
    }

    /// <summary>Card 7: the one store of widget data. An entry is shared by every screen that shows the same widget (same
    /// settings) on the same grid for the same owner, so ten screens showing a ship's power read it once (multiplayer:
    /// many screens). It is stamped when the game was read: a widget is never older than its sheet's refresh time.</summary>
    private static readonly Dictionary<(object Scope, long Owner, string Sig), (long At, InfoTileData Data)> WidgetData = new();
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

    /// <summary>One widget's data, read from the game: each kind's reader (its sheet is in WidgetKinds.cs).</summary>
    private static InfoTileData ReadTile(Session server, Entity lcd, InfoTile t, Dictionary<string, double> quotas) => t.Kind switch
    {
        "prod" => ProdTile(server, lcd, t),
        "power" => PowerTile(lcd, t),   // proof 30
        "battery" or "flow" => BatteryTile(lcd, t),   // C2
        "clock" => new InfoTileData(0, 0, new(), new() { new InfoMachine("STATION TIME", null, null, 0, DateTime.Now.ToString(t.Has("h12") ? "h:mm tt" : "HH:mm", System.Globalization.CultureInfo.InvariantCulture).ToUpperInvariant(), 0, "time") }, new()),
        "notice" => new InfoTileData(0, 0, new(), new(), new()),
        "finder" => FinderTile(InventoryFor(lcd, t), t),
        "docked" => DockedTile(lcd, t),
        "twr" => TwrTile(lcd, t),
        "flight" => FlightTile(lcd, t),
        "alerts" => AlertsTile(server, lcd, t, quotas),
        "reserves" => ReservesTile(lcd, t),
        "short" => ShortTile(lcd, t, quotas),
        "queue" => QueueTile(server, lcd, t),
        "cmass" => CargoMassTile(lcd, t),
        "gasprod" => GasProdTile(lcd, t),
        "monitor" => MonitorTile(lcd, t),
        "gas" => GasTile(lcd, t),
        "damage" => DamageTile(lcd, t),
        _ when WidgetKinds.IsThisBlock(t.Kind) => MachineTile(server, lcd, t),
        _ when WidgetKinds.IsButtons(t.Kind) => ControlTile(lcd, t),
        "cargo" => InvTile(lcd, InventoryFor(lcd, t).Where(IsCargo).Concat(t.Has("tanks") ? TanksFor(lcd, t) : Enumerable.Empty<Entity>()).ToList(), t, quotas),
        _ => InvTile(lcd, InventoryFor(lcd, t), t, quotas),   // ITEM COUNT
    };

    private static PanelState ReadInfo(Session server, Entity lcd, LcdMultiPanelComponent panel, int surface) =>
        ReadPanel(lcd) with { Info = InfoOf(server, lcd, DashTextOf(lcd, surface, OsText.Parse(panel.GetSurfaceState(surface).Text))) };

    /// <summary>The dashboard for a screen (proof 23 Info screen, proof 24 OS Dashboard app): its tiles' data.</summary>
    private static InfoInfo InfoOf(Session server, Entity lcd, string layoutText)
    {
        var grid = Find<CubeBlockComponent>(lcd)?.Grid;
        string gridName = "GRID";
        try { if (grid != null) gridName = grid.DisplayName.EvaluateText(); } catch { }
        var layout = InfoLayout.Parse(layoutText);
        if (!CanUse(server, lcd)) return new InfoInfo(!layout.Set, new(), new(), gridName, true);

        _hubServer = server;   // card 6: each widget reads its own grids' blocks (BlockSource.cs)
        int itemVer = SystemItemVersion(lcd);

        var quotas = GridQuotas(lcd);   // proof 26: grid-wide item quotas
        string qsig = QuotaSig(quotas);
        long now = Environment.TickCount64;
        var data = layout.Tiles.Select(t => WidgetDataOf(server, lcd, t, quotas, WidgetKey(lcd, t, qsig, itemVer), now)).ToList();
        SweepWidgetData(now);
        return new InfoInfo(!layout.Set, layout.Tiles, data, gridName, false, quotas, layout.Sided);
    }

    /// <summary>A widget's data: from the store while younger than its refresh time, else read from the game now.</summary>
    private static InfoTileData WidgetDataOf(Session server, Entity lcd, InfoTile t, Dictionary<string, double> quotas,
        (object Scope, long Owner, string Sig) key, long now)
    {
        long every = WidgetKinds.Of(t.Kind).RefreshFor(t.Has("gauge") || t.Has("number"));   // proof 31b: gauges are live
        if (WidgetData.TryGetValue(key, out var c) && now - c.At < every) { _sharedHits++; return c.Data; }
        _sharedMisses++;
        long tk = System.Diagnostics.Stopwatch.GetTimestamp();
        InfoTileData d;
        try { d = ReadTile(server, lcd, t, quotas); }
        catch (Exception ex)
        {
            if (LoggedProd.Add("info:" + t.Kind)) Log.Write($"Proof 23: {t.Kind} tile failed: {ex.GetType().Name}: {ex.Message}");
            d = new InfoTileData(0, 0, new(), null, new());
        }
        Cost("widget " + t.Kind, tk);
        if (t.Kind != "count") d = d with { Series = RecordHistory(lcd, t, d) };   // proof 31: graphs take a point per game read
        WidgetData[key] = (now, d);
        return d;
    }

    /// <summary>Which stored data a screen's widget uses: its scope (the grid; the screen itself for a screen's own widgets
    /// and a cockpit's lift readings), the screen owner (what they may read), and the settings plus what must refresh it at
    /// once: the game's item events (step 1: version in the key; the timer stays, because hand moves such as taking cells
    /// out of a battery raise no event) and the grid's quotas.</summary>
    private static (object Scope, long Owner, string Sig) WidgetKey(Entity lcd, InfoTile t, string quotaSig, int itemVer)
    {
        var sheet = WidgetKinds.Of(t.Kind);
        bool items = t.Kind is "cargo" or "count" or "short" or "alerts" or "cmass";
        string sig = t.Sig() + (t.Kind is "count" or "short" or "alerts" ? quotaSig : "") + (items ? "|v" + itemVer : "");
        object scope = sheet.Share == WidgetShare.Screen || sheet.Share == WidgetShare.CockpitOwn && IsCockpit(lcd) ? lcd : (object?)Find<CubeBlockComponent>(lcd)?.Grid ?? lcd;
        long owner = 0;
        try { if (Find<OwnershipComponent>(lcd) is { } own) owner = (long)own.Owner; } catch { }
        return (scope, owner, sig);
    }

    private static string QuotaSig(Dictionary<string, double> quotas) => string.Join(",", quotas.Select(q => q.Key + q.Value));

    /// <summary>Drops entries nobody read for 30 s (widgets removed, settings changed, screens gone).</summary>
    private static void SweepWidgetData(long now)
    {
        if (now - _sharedSweepAt <= 30000) return;
        _sharedSweepAt = now;
        foreach (var k in WidgetData.Where(p => now - p.Value.At > 30000).Select(p => p.Key).ToList()) WidgetData.Remove(k);
    }

    /// <summary>Card 7 (Rikki 2026-12-15): after a press, every screen on this ship and the ships docked to it shows the new
    /// state at once: their stored widget data goes and they read again on the next scan (one read, shared).</summary>
    private static void WidgetsChanged(Entity pressed)
    {
        var grids = WalkSystem(pressed).Select(s => (object)s.G.Grid).ToHashSet();
        object? GridOf(Entity e) => Find<CubeBlockComponent>(e)?.Grid;
        bool Mine(Entity e) => e == pressed || GridOf(e) is { } g && grids.Contains(g);
        foreach (var k in WidgetData.Keys.Where(k => k.Scope is Entity e ? Mine(e) : grids.Contains(k.Scope)).ToList()) WidgetData.Remove(k);
        foreach (var s in _screenOrder) if (Mine(s.E)) s.DueMs = 0;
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

    private static bool Matches(Entity e, InfoTile t, out TermBlock row)
    {
        row = BlockRow(e);
        if (t.Type != "" && t.Kind is not ("count" or "finder") && !row.Type.Equals(t.Type, StringComparison.OrdinalIgnoreCase)) return false;   // ITEM FINDER: Type is its item text
        return FindOk(e, t, row);
    }

    /// <summary>FIND BY (from the mockup), among the grids the widget INCLUDEs (card 6): GROUP = blocks in a block group
    /// whose name has the text ("" = any group); GRID and BLOCK = the block's name (or type) has the text.</summary>
    private static bool FindOk(Entity e, InfoTile t, TermBlock row)
    {
        // a group can hold blocks of other grids (one made on the main grid with sub grid blocks): look in every grid's
        if (t.Has("fr")) return SystemOf(e).Any(s => GroupBlocks(s.G.Grid, t.Search).Contains(e));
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
        bool byItem = !t.Has("fgrid") && !t.Has("fr");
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
        // DOCKED SHIPS is about docked ships, so it reads them whatever INCLUDE says (old saves have no dock flag)
        var ships = GridsFor(lcd, t.WithFlag("dock", true).WithFlag("mag", true)).Where(s => s.L == Link.Docked).Select(s => s.G).OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList();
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
    private static InfoTileData InvTile(Entity lcd, List<Entity> blocks, InfoTile t, Dictionary<string, double> quotas)
    {
        var types = t.Kind == "count" ? new List<string>() : blocks.Select(b => BlockRow(b).Type).Where(x => x != "").Distinct().OrderBy(x => x).ToList();
        var hit = blocks.Where(b => Matches(b, t, out _)).ToList();
        var counted = CountedOf(lcd, hit, t);   // SELECT: ticked rows only (a ship row brings its blocks)
        var invs = hit.Where(b => !IsTank(b) && counted.Contains(b)).SelectMany(InventoriesOf).ToList();   // tanks are not part of the cargo total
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
        var perBlock = new Dictionary<Entity, InfoMachine>();
        var held = new Dictionary<Entity, (double Cur, double Max, string Unit)>();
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
            perBlock[b] = CargoRow(BlockRow(b).Name, bc, bm, unit, BlockId(b));
            held[b] = (bc, bm, unit);
        }
        // a ship or group row: what its blocks hold together (tanks in litres stay out of a mass sum)
        InfoMachine Sum(List<Entity> bs)
        {
            var kg = bs.Select(b => held[b]).Where(h => h.Unit == "KG").ToList();
            return CargoRow("", kg.Sum(h => h.Cur), kg.Sum(h => h.Max), "KG");
        }
        var rows = IsTree(t) ? TreeOf(lcd, t, perBlock, Sum) : perBlock.Values.OrderByDescending(r => r.Progress).ToList();
        return new InfoTileData(hit.Count, total, new(), rows, types);
    }

    /// <summary>One CARGO row: how full, "NN%", amber past 90%.</summary>
    private static InfoMachine CargoRow(string name, double cur, double max, string unit, string id = "")
    {
        double f = max > 0 ? cur / max : 0;
        return new InfoMachine(name, null, null, f, $"{f * 100:0}%", f > 0.9 ? 1 : 0, id, $"{Amount(cur)} / {Amount(max)} {unit}");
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
        var mine = ConvertersFor(lcd, t);   // card 6: the widget's grids
        var types = mine.Select(b => BlockRow(b).Type).Where(x => x != "").Distinct().OrderBy(x => x).ToList();
        var perBlock = new Dictionary<Entity, InfoMachine>();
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
            perBlock[e] = new InfoMachine(row.Name, item, product, job.Recipe != null ? job.Progress : 0, state, level, BlockId(e));
        }
        // a ship or group row: how many of its machines are making something, coloured by the worst
        InfoMachine Sum(List<Entity> bs)
        {
            var ms = bs.Select(b => perBlock[b]).ToList();
            int busy = ms.Count(m => m.Level == 0);
            return new InfoMachine("", null, null, (double)busy / ms.Count, $"{busy} / {ms.Count} WORKING", ms.Min(m => m.Level));
        }
        var rows = IsTree(t) ? TreeOf(lcd, t, perBlock, Sum)
            : perBlock.Values.OrderBy(r => r.Level).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
        return new InfoTileData(perBlock.Count, 0, new(), rows, types);
    }

    /// <summary>The settings that choose one of a group (action:i:choice): the choice as the screen sends it -> its flag.</summary>
    private static readonly Dictionary<string, (Func<string, string> Flag, string[] Group)> OneOfActions = new()
    {
        ["vis"] = (s => s, InfoTile.Looks),                                                       // proof 31b: VISUAL list / gauge / graph
        ["bmode"] = (s => s == "each" ? "bEach" : s == "one" ? "bOne" : "", InfoTile.ButtonModes),  // BUTTONS: EACH BLOCK / PER GROUP / ONE BUTTON
        ["jlook"] = (s => s == "line" ? "jline" : s == "icon" ? "jicon" : "", InfoTile.JobLooks),   // ACTIVE RECIPE: LINE / CARD / ICON
        ["plook"] = (s => s == "choose" ? "pchoose" : "", InfoTile.PickLooks),                     // PRODUCT PICKER: BUTTONS / CHOOSE
        ["blook"] = (s => s == "list" ? "blist" : s == "compact" ? "bcomp" : "", InfoTile.ButtonLooks), // buttons: TILES / LIST / COMPACT
        ["range"] = (s => s, InfoTile.Ranges),                                                    // proof 31b: graph window live (2 min) / 15 min / 1 h
        ["gh"] = (s => s, InfoTile.GraphHeights),                                                 // card 4: graph HEIGHT 1 / 2 / 3 / FULL
        ["side"] = (s => s == "right" ? "colr" : "", InfoTile.ColumnLooks),                       // COLUMN LEFT / RIGHT (Rikki 2026-12-16)
    };

    /// <summary>Sets one grid-wide quota (0 = none) and saves the list on the screen and the grid.</summary>
    private static void SetQuota(Entity lcd, OsText os, Dictionary<string, double> q, string key, double next)
    {
        if (next > 0) q[key] = next; else q.Remove(key);
        string qs = QuotaText(q);
        os.SetSection("quotas", qs);
        SaveQuotasOnGrid(lcd, qs);
    }

    /// <summary>Edits from the screen: action:i:rest (i = the widget). Actions: layout, add:kind, del:i, size:i, swap:i:j, pin:sides,
    /// search:i:text, type:i:+1|-1, flag:i:name, item:i:id (toggle), tgt:i:id:delta, the one-of choices above, reset.</summary>
    private static void HandleInfo(Session server, Entity lcd, string action)
    {
        bool pin = action.StartsWith("pin:");   // sent by the screen itself when it is looked at: never answers
        if (TaggedSurface(lcd) is not { } ts || (byte)ts.Lcd.GetSurfaceState(ts.Surface).Content != Skins.Offered) { if (!pin) Answer("Not an info screen"); return; }
        if (!CanUse(server, lcd)) { if (!pin) Answer("Biometrics not recognised"); return; }
        _hubServer = server;   // card 6: a grid row's HIDE reads the screen's system
        var os = OsText.Parse(ts.Lcd.GetSurfaceState(ts.Surface).Text);   // proof 24: the layout is the screen's [dash] section
        var d = InfoLayout.Parse(DashTextOf(lcd, ts.Surface, os));   // a machine screen not set up yet starts from its default
        var p = action.Split(':', 4);
        int i = p.Length > 1 && int.TryParse(p[1], out var ii) ? ii : -1;
        bool ok = i >= 0 && i < d.Tiles.Count;
        InfoTile? t = ok ? d.Tiles[i] : null;
        string rest = p.Length > 2 ? string.Join(":", p.Skip(2)) : "";   // everything after the widget (ids hold colons)
        switch (p[0])
        {
            case "layout":
                d.Set = true;   // the first set-up's choice (FULLSCREEN is gone: always widgets)
                break;
            case "add" when p.Length > 1:
                d.Tiles.Add(NewTile(p[1]));
                d.Set = true;
                Answer("Tile added");
                break;
            case "del" when ok:
                d.Tiles.RemoveAt(i); Answer("Tile removed"); break;
            case var a when ok && p.Length > 2 && OneOfActions.TryGetValue(a, out var oneOf):   // a choice of one look / mode
                d.Tiles[i] = t!.WithOneOf(oneOf.Flag(p[2]), oneOf.Group);
                break;
            case "size" when ok:
            {
                // proof 26g: only the width is chosen; height follows the rows. Step 1: WIDTH = quarters of the screen,
                // and a new width drops a set PER ROW so the values follow the width again
                d.Tiles[i] = t!.WithOneOf("", InfoTile.PerRows) with { W = t.W % 4 + 1 };
                Answer("Width " + WidthLabel(d.Tiles[i].W));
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
                        "col" => (val.Length == 6 ? val : "", e.Parts, e.Name, e.Style),
                        "on" when val.Length == 1 => (e.Col, (e.Parts == "" ? InfoTile.AllParts : e.Parts.Replace("-", "")) is var on0 && on0.Contains(val[0]) ? on0 : on0 + val, e.Name, e.Style),
                        // step 4: SCALE (C / Z) and WARN ZONES (H / L / N) - one letter of each kind
                        "scale" when val is "C" or "Z" => (e.Col, ((e.Parts == "" ? InfoTile.AllParts : e.Parts).Replace("C", "").Replace("Z", "") + val), e.Name, e.Style),
                        // zones go in lower case: upper case L / N are SHOW's leader and number (choosing a zone wiped them)
                        "zone" when val is "H" or "L" or "N" => (e.Col, ((e.Parts == "" ? InfoTile.AllParts : e.Parts).Replace("H", "").Replace("h", "").Replace("l", "").Replace("n", "") + val.ToLowerInvariant()), e.Name, e.Style),
                        "off" when val.Length == 1 => (e.Col, (e.Parts == "" ? InfoTile.AllParts : e.Parts).Replace(val, "").Replace("-", "") is { Length: > 0 } left ? left : "-", e.Name, e.Style),   // "-" = nothing shown
                        // card 4: the value's own LOOK ("" = the widget's again)
                        "style" when val is "" or "r" or "g" or "n" or "k" => (e.Col, e.Parts, e.Name, val),
                        "gh" when val is "1" or "2" or "3" or "f" => (e.Col, e.Parts, e.Name, "k" + val),   // card 4: one graph's HEIGHT
                        _ => e,
                    });
                d.Tiles[i] = nt;
                break;
            }
            case "vname" when ok && p.Length > 2:
            {
                // vname:i:key:text (typed in the menu); empty = the value's own name again
                string nm = p.Length > 3 ? new string(p[3].Trim().Where(c => c is not ('/' or '|' or ';')).ToArray()) : "";
                d.Tiles[i] = t!.WithVal(InfoTile.Key(p[2]), e => (e.Col, e.Parts, nm.ToUpperInvariant(), e.Style));
                Answer(nm == "" ? "Name reset" : "Renamed");
                break;
            }
            case "setw" when ok && p.Length > 2 && int.TryParse(p[2], out int nw) && nw is >= 1 and <= 4:   // step 2: WIDTH chips
            {
                d.Tiles[i] = t!.WithOneOf("", InfoTile.PerRows) with { W = nw };
                break;
            }
            case "per" when ok && p.Length > 2 && int.TryParse(p[2], out int per):   // step 1: PER ROW (0 = follow the width)
            {
                d.Tiles[i] = t!.WithOneOf("per" + per, InfoTile.PerRows);
                break;
            }
            case "swap" when ok && p.Length > 2 && int.TryParse(p[2], out int j) && j >= 0 && j < d.Tiles.Count:
            {
                // EDIT LAYOUT UP / DOWN: trade places with the widget above / below in its column (the screen chose which)
                (d.Tiles[i], d.Tiles[j]) = (d.Tiles[j], d.Tiles[i]);
                break;
            }
            case "find" when ok && p.Length > 2:   // FIND BY: grid / r group / b block (the text starts empty)
            {
                d.Tiles[i] = t!.WithOneOf("f" + p[2], InfoTile.FindBys) with { Search = "" };
                break;
            }
            case "press" when ok && p.Length > 2:   // C1: a controls widget's button
                if (WidgetKinds.IsThisBlock(t!.Kind)) PressMachine(server, lcd, t, rest);
                else PressControl(server, lcd, t!, rest);
                break;
            case "tick" when ok && p.Length > 2:   // SELECT: tick / untick one block (target 1 = ticked)
            {
                d.Tiles[i] = t!.WithTicked(rest, !t.IsTicked(rest));   // hiding is left as it is
                break;
            }
            case "ffind" when ok:   // ITEM FINDER: the item text (kept in Type)
                d.Tiles[i] = t! with { Type = new string(rest.Where(c => c is not (';' or ',' or ':' or '=' or '\n' or '\r')).ToArray()).Trim() }; break;
            case "note" when ok:   // NOTICE BOARD text
                d.Tiles[i] = t! with { Search = NoteEscape(rest) }; break;
            case "search" when ok:
                d.Tiles[i] = t! with { Search = rest }; break;
            case "type" when ok && p.Length > 2:
            {
                var types = WidgetData.TryGetValue(WidgetKey(lcd, t!, QuotaSig(GridQuotas(lcd)), SystemItemVersion(lcd)), out var c) ? c.Data.Types : new();
                int k = types.FindIndex(x => x.Equals(t!.Type, StringComparison.OrdinalIgnoreCase)) + 1;   // 0 = all
                int n = types.Count + 1;
                k = ((k + (p[2] == "-1" ? -1 : 1)) % n + n) % n;
                d.Tiles[i] = t! with { Type = k == 0 ? "" : types[k - 1] };
                break;
            }
            case "flag" when ok && p.Length > 2:
            {
                d.Tiles[i] = t!.WithFlag(p[2], !t.Has(p[2]));   // a LOOK flag turns the other looks off
                break;
            }
            case "unhide" when ok:   // the menu's SHOW n HIDDEN: every hidden row / button shows again
                d.Tiles[i] = t!.UnhideAll();
                break;
            case "item" when ok && p.Length > 2:
            {
                // HIDE / SHOW one row (a look choice: a hidden row still counts, its tick stays)
                bool hide = !t!.IsHidden(rest);   // ids like sum:net hold a colon
                d.Tiles[i] = t.WithHidden(rest, hide);   // each row on its own: a ship's rows keep their own marks
                break;
            }
            case "tgt" when ok && p.Length > 3:
            {
                // proof 26: quotas are grid-wide (every screen on the grid shares them; later the auto-queue reads them)
                double delta = double.TryParse(p[3], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var dv) ? dv : 0;
                var q = GridQuotas(lcd);
                double next = Math.Max(0, (q.TryGetValue(p[2], out var cur) ? cur : 0) + delta);
                SetQuota(lcd, os, q, p[2], next);
                d.Tiles[i] = t!.WithHidden(p[2], false);   // a quota also un-hides it here
                Answer(next > 0 ? $"Grid quota {Amount(next)}" : "No quota");
                break;
            }
            case "title" when ok:
                {
                    // the mockup: an empty name = no header (title, rule and sub line go; the widget is just its content)
                    string nt = rest.Trim();
                    d.Tiles[i] = t!.WithFlag("nohead", nt == "") with { Title = nt };
                    Answer(nt == "" ? "No name: no header" : "Renamed");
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
                SetQuota(lcd, os, q, qk, next);
                Answer(p[0] == "qmax" ? (next > 0 ? $"Grid max {Amount(next)}" : "No max") : next > 0 ? $"Grid quota {Amount(next)}" : "No quota");
                break;
            }
            case "reset":
                d = new InfoLayout(); Answer("Screen cleared"); break;
            case "pin" when p.Length > 1:
            {
                // a screen saved before COLUMN, just laid out the old way (where the columns were lowest): save the side
                // each widget landed on ("LRL..."), so heights never move one across again (Rikki 2026-12-16). A machine
                // screen's default stays a default; a screen that showed another layout saves nothing.
                if (os.Section("dash") == "" || d.Sided || p[1].Length != d.Tiles.Count) return;
                for (int k = 0; k < d.Tiles.Count; k++) d.Tiles[k] = d.Tiles[k].WithOneOf(p[1][k] == 'R' ? "colr" : "", InfoTile.ColumnLooks);
                d.Sided = true;
                break;
            }
            default: return;
        }
        var state = ts.Lcd.GetSurfaceState(ts.Surface);
        os.SetSection("dash", d.Set || d.Tiles.Count > 0 ? d.Serialize() : "");
        state.Text = os.Serialize();
        ts.Lcd.SetSurfaceState(ts.Surface, in state);
        Log.Write($"Proof 23: info screen '{BlockRow(lcd).Name}': {action} -> {d.Tiles.Count} tile(s)");
    }
}
