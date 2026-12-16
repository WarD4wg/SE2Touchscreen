using System.Runtime.CompilerServices;
using Keen.Game2.Simulation.GameSystems.Ownership;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.MechanicalBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Components;
using SE2Core;

namespace SE2Touchscreen.Game;

/// <summary>
/// WHICH BLOCKS a widget reads, in one place.
///  1. The screen's SYSTEM (SystemOf): its grid, then every grid joined to it, as a tree - each grid under the grid it
///     hangs from, with how it is joined: SUB GRID (rotor / hinge / piston), DOCKED (connector) or MAG PLATE (a locked
///     magnetic plate, on either ship). Walked once per grid per half second and shared by all its screens; each screen
///     then leaves out the grids it may not read (the game's own block permissions).
///  2. The grids the widget reads (GridsFor): its own, plus the parts its INCLUDE chips allow (SUB GRIDS, DOCKED,
///     MAG LOCKED); a grid left out takes the grids hanging from it along.
///  3. Their blocks, from the data hub (FunctionalFor / InventoryFor / ConvertersFor / TanksFor). The name filter and
///     FIND BY GROUP then pick among them (Matches).
///  4. The widget's rows (UnitsOf): FIND BY GRID = the ship tree, each grid a parent row with its blocks under it;
///     GROUP = the same tree, each grid with its groups and their blocks under them; BLOCK = a flat list of blocks.
/// </summary>
internal static partial class Hooks
{
    internal enum Link { Main, Sub, Docked }

    /// <summary>One grid of a system: how it is joined (Link, and Via as the screen says it), the grid it hangs from,
    /// and its key in a grid row's id ("~main" for the screen's own grid, so renaming the ship keeps its marks).</summary>
    internal sealed record SysGrid(HubGrid G, Link L, SysGrid? Parent, string Via, string Key);

    // the server is needed for the access check; set by the screen read and the settings actions
    [ThreadStatic] private static Session? _hubServer;

    // ---------------------------------------------------------------- 1. the system

    /// <summary>The screen's system: every grid joined to its grid that this screen may read. A grid left out takes the
    /// grids that hang from it along. Without the server (no access check possible): only the screen's own grid.</summary>
    private static List<SysGrid> SystemOf(Entity lcd)
    {
        var all = WalkSystem(lcd);
        if (_hubServer is not { } server) return all.Take(1).ToList();
        var kept = new HashSet<SysGrid>(ReferenceEqualityComparer.Instance);
        foreach (var s in all)   // parents come before the grids under them
        {
            if (s.Parent != null && !kept.Contains(s.Parent)) continue;
            if (s.Parent != null && !MayRead(server, s.G, lcd))
            {
                if (LoggedRes.Add("deny:" + s.G.Name)) Log.Write($"Block index: '{s.G.Name}' is joined but not shared - left out");
                continue;
            }
            kept.Add(s);
        }
        return all.Where(kept.Contains).ToList();
    }

    private static readonly ConditionalWeakTable<CubeGridComponent, StrongBox<(long At, List<SysGrid> Sys)>> SystemCache = new();

    /// <summary>Every grid joined to the screen's grid, whoever may read it: one walk per grid per half second.</summary>
    private static List<SysGrid> WalkSystem(Entity lcd)
    {
        if (HubOf(lcd) is not { } main) return new();
        var box = SystemCache.GetValue(main.Grid, _ => new StrongBox<(long, List<SysGrid>)>((0, new())));
        long now = Environment.TickCount64;
        if (now - box.Value.At < 500 && box.Value.At > Interlocked.Read(ref _joinsChangedMs)) return box.Value.Sys;
        var list = new List<SysGrid> { new(main, Link.Main, null, "THIS GRID", "~main") };
        var seen = new HashSet<CubeGridComponent> { main.Grid };
        var keys = new HashSet<string> { "~main" };
        var locks = PlateLocks();
        for (int i = 0; i < list.Count; i++)
        {
            var parent = list[i];
            foreach (var (grid, via) in JoinsOf(parent.G, locks))
            {
                if (!seen.Add(grid)) continue;
                var h = HubOf(grid);
                // anything joined beyond a docked ship counts as docked
                var link = parent.L == Link.Docked || via != "SUB GRID" ? Link.Docked : Link.Sub;
                list.Add(new SysGrid(h, link, parent, via, KeyFor(h.Name, keys)));
            }
        }
        box.Value = (now, list);
        return list;
    }

    /// <summary>The grids one grid is joined to, and how: its rotors, hinges, pistons and connectors, and every locked
    /// mag plate - its own, or another ship's plate locked onto it.</summary>
    private static List<(CubeGridComponent Grid, string Via)> JoinsOf(HubGrid h, List<(CubeGridComponent Plate, CubeGridComponent Locked)> locks)
    {
        var joins = new List<(CubeGridComponent, string)>();
        foreach (var m in h.Mechanical)
        {
            try
            {
                if (Find<MechanicalBlockComponent>(m) is { ConnectedEntity: { } other } mc && Find<CubeBlockComponent>(other)?.Grid is { } og)
                    joins.Add((og, mc is ConnectorComponent ? "DOCKED" : "SUB GRID"));
            }
            catch (Exception ex) { if (LoggedRes.Add("joinread")) Log.Write($"Reading a sub grid / dock join failed (logged once): {ex.GetType().Name}: {ex.Message}"); }
        }
        foreach (var (plate, locked) in locks)
        {
            if (plate == h.Grid) joins.Add((locked, "MAG PLATE"));
            else if (locked == h.Grid) joins.Add((plate, "MAG PLATE"));
        }
        return joins;
    }

    /// <summary>A grid's key in its row id: its name (a second grid of the same name gets ~2).</summary>
    private static string KeyFor(string name, HashSet<string> taken)
    {
        string k = InfoTile.Key(name.ToUpperInvariant());
        for (int n = 2; !taken.Add(k); n++) k = InfoTile.Key(name.ToUpperInvariant()) + "~" + n;
        return k;
    }

    /// <summary>Multiplayer access: another grid is read only when its blocks are usable (owner / faction / share). When
    /// the game has no permission data for it, deny rather than allow. With no player to check for (a server without a
    /// local player), the screen reads as its owner: only grids owned by the same player.</summary>
    private static bool MayRead(Session server, HubGrid other, Entity lcd)
    {
        var probe = other.Functional.FirstOrDefault() ?? other.Mechanical.FirstOrDefault();
        if (probe == null) return true;   // nothing on it worth reading
        if (Presser() == null) return OwnerOf(probe) is { } o && o != 0 && o == OwnerOf(lcd);
        return CanUse(server, probe);
    }

    /// <summary>Who owns a block: its own owner, else its grid's (null = no ownership data).</summary>
    private static long? OwnerOf(Entity block)
    {
        if (Find<OwnershipComponent>(block) is { } own && (long)own.Owner != 0) return (long)own.Owner;
        return Find<CubeBlockComponent>(block)?.Grid?.Entity is { } g && g.TryGet<OwnershipComponent>() is { } go ? (long)go.Owner : null;
    }

    private static int DepthOf(SysGrid s) { int d = 0; for (var p = s.Parent; p != null; p = p.Parent) d++; return d; }

    // ---------------------------------------------------------------- mag plates

    // A plate keeps its lock on its own side only, so a ship whose plate grabbed ours leaves nothing on our grid. Every
    // locked plate goes on one list: when its lock changes (the game's own lock update, hooked below), and when the hub
    // indexes the grid it is on.
    private static readonly HashSet<MagneticBlockComponent> LockedPlates = new();
    public static Feature MagPlateJoins = null!;

    private static void DeclareMagPlateJoins()
    {
        MagPlateJoins = Feature.Define("Mag plates join systems", f =>
            f.Postfix(typeof(MagneticBlockComponent), "OnUpdateLockedEntity", typeof(Hooks), nameof(PlateLockPostfix)));   // the only place IsLocked is set
    }

    private static void PlateLockPostfix(MagneticBlockComponent __instance)
    {
        if (Sessions.Server?.Scene is not { } sc || __instance.Entity.Scene != sc) return;   // the client's copy: not ours
        if (NotePlate(__instance)) JoinChanged(__instance.Entity);
    }

    /// <summary>Puts a plate on the locked list or takes it off; true when that changed.</summary>
    private static bool NotePlate(MagneticBlockComponent plate)
    {
        lock (LockedPlates)
        {
            try { return plate.IsLocked ? LockedPlates.Add(plate) : LockedPlates.Remove(plate); }
            catch { return LockedPlates.Remove(plate); }
        }
    }

    // ---------------------------------------------------------------- docking refreshes the screens at once

    // DOCKED SHIPS took seconds to show a ship that just docked (the system walk and the widget's own
    // data wait out their timers). When a connector (or rotor, piston, hinge) locks or unlocks, the game announces it on
    // both blocks: both ships' screens read again on the next scan. Mag plates do the same from their lock hook above.
    private static readonly System.Collections.Concurrent.ConcurrentQueue<Entity> JoinChanges = new();
    private static long _joinsChangedMs;
    public static Feature DockRefresh = null!;

    private static void DeclareDockRefresh()
    {
        DockRefresh = Feature.Define("Docking refreshes screens", f =>
            f.Prefix(typeof(MechanicalBlockComponent), "AnnounceConnections", typeof(Hooks), nameof(AnnounceConnectionsPrefix)));
    }

    // runs before the game announces a new or broken join: the block, the one it joins, and the one it just left
    private static void AnnounceConnectionsPrefix(MechanicalBlockComponent __instance, MechanicalBlockComponent? ____disconnectedCounterpart)
    {
        try
        {
            if (__instance.ConnectedEntity == null && ____disconnectedCounterpart == null) return;
            if (Sessions.Server?.Scene is not { } sc || __instance.Entity.Scene != sc) return;   // the client's copy: not ours
            JoinChanged(__instance.Entity);
            if (__instance.ConnectedEntity is { } other) JoinChanged(other);
            if (____disconnectedCounterpart != null) JoinChanged(____disconnectedCounterpart.Entity);
        }
        catch (Exception ex) { if (LoggedRes.Add("joinhook")) Log.Write($"Noting a dock / sub grid change failed (logged once): {ex.GetType().Name}: {ex.Message}"); }
    }

    private static void JoinChanged(Entity block)
    {
        Interlocked.Exchange(ref _joinsChangedMs, Environment.TickCount64);   // every system walk is stale now
        JoinChanges.Enqueue(block);
    }

    /// <summary>On the server tick: the screens on each changed block's system (as it is now) read again - once per grid,
    /// and at most ~2 ms a tick (a world loading re-joins every rotor and connector at once; the rest waits a tick).</summary>
    private static void DrainJoinChanges(Session server)
    {
        if (JoinChanges.IsEmpty) return;
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        var seen = new HashSet<object>();
        while (System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds < 2 && JoinChanges.TryDequeue(out var e))
        {
            if (e.Scene != server.Scene || !seen.Add((object?)Find<CubeBlockComponent>(e)?.Grid ?? e)) continue;
            try { WidgetsChanged(e); }
            catch (Exception ex) { if (LoggedRes.Add("joinchg")) Log.Write($"docked ships refresh failed: {ex.GetType().Name}: {ex.Message}"); }
        }
    }

    /// <summary>Every plate locked onto another grid: the plate's grid and the grid it holds. Gone or unlocked plates
    /// leave the list; a plate on rock or terrain holds no grid and joins nothing.</summary>
    private static List<(CubeGridComponent Plate, CubeGridComponent Locked)> PlateLocks()
    {
        var locks = new List<(CubeGridComponent, CubeGridComponent)>();
        lock (LockedPlates)
        {
            foreach (var p in LockedPlates.ToList())
            {
                try
                {
                    if (!p.IsLocked || Find<CubeBlockComponent>(p.Entity)?.Grid is not { } own) { LockedPlates.Remove(p); continue; }
                    if (LockedGrid(p.LockedEntity) is { } held && held != own) locks.Add((own, held));
                }
                catch { LockedPlates.Remove(p); }
            }
        }
        return locks;
    }

    /// <summary>The grid a plate holds: the locked entity is the grid itself, or one of its blocks.</summary>
    private static CubeGridComponent? LockedGrid(Entity? e) =>
        e == null ? null : e.TryGet<CubeGridComponent>() ?? Find<CubeBlockComponent>(e)?.Grid;

    // ---------------------------------------------------------------- 2-3. the widget's grids and their blocks

    /// <summary>The grids a widget reads: its own, plus each joined grid its INCLUDE chips allow, as long as the grid it
    /// hangs from is read too (no widget: the whole system).</summary>
    private static List<SysGrid> GridsFor(Entity lcd, InfoTile? t)
    {
        var sys = SystemOf(lcd);
        if (t == null) return sys;
        var kept = new HashSet<SysGrid>(ReferenceEqualityComparer.Instance);
        foreach (var s in sys)   // parents come before the grids under them
            if (s.Parent == null || kept.Contains(s.Parent) && Included(t, s.Via)) kept.Add(s);
        return sys.Where(kept.Contains).ToList();
    }

    private static bool Included(InfoTile t, string via) => via switch
    {
        "SUB GRID" => !t.Has("nosub"), "DOCKED" => t.Has("dock"), "MAG PLATE" => t.Has("mag"), _ => true,
    };

    private static List<Entity> FunctionalFor(Entity lcd, InfoTile? t) => GridsFor(lcd, t).SelectMany(s => s.G.Functional).ToList();
    private static List<Entity> InventoryFor(Entity lcd, InfoTile? t) => GridsFor(lcd, t).SelectMany(s => s.G.Inventory).ToList();
    private static List<Entity> ConvertersFor(Entity lcd, InfoTile? t) => GridsFor(lcd, t).SelectMany(s => s.G.Converters).ToList();
    private static List<Entity> TanksFor(Entity lcd, InfoTile? t) => GridsFor(lcd, t).SelectMany(s => s.G.Tanks).ToList();

    // ---------------------------------------------------------------- 4. rows

    /// <summary>A widget's rows. 'b' = a flat list, a row per block (id = the block's). 'g' = the ship tree: each grid
    /// is a parent row (id "grid.KEY", the total of its blocks and of every grid under it), its own blocks indented
    /// under it, then the grids hanging from it. 'r' = the same tree of grids, but under each grid only its block groups
    /// (a group row = the group's total), each with its blocks under it; a grid's total is then its groups' blocks.
    /// Every row is ticked and hidden on its own; totals add each block once, however many rows hold it. Names as the
    /// game has them; two blocks of one name stay two rows (their ids differ).</summary>
    private static List<(string Id, string Name, List<Entity> Blocks)> UnitsOf(Entity lcd, List<Entity> blocks, InfoTile t, char per)
    {
        var tree = TreeOrder(GridsFor(lcd, t));
        // a block's row id: plain on the screen's own grid (old saves), else with its grid's key (two grids can have a
        // block in the same cell - a docked ship's connector and the station's, say - and a press must reach the right one)
        var sysOf = tree.ToDictionary(s => s.G.Grid, s => s);
        string IdOf(Entity b) => Find<CubeBlockComponent>(b)?.Grid is { } g && sysOf.TryGetValue(g, out var s) && s.Parent != null ? s.Key + "." + BlockId(b) : BlockId(b);
        if (per == 'b')
            return ByName(blocks.Select(b => (IdOf(b), BlockRow(b).Name.ToUpperInvariant(), new List<Entity> { b })));
        var onGrid = blocks.GroupBy(b => Find<CubeBlockComponent>(b)?.Grid).Where(g => g.Key != null).ToDictionary(g => g.Key!, g => g.ToList());
        // what sits under each grid: its own block rows ('g'), or the groups it holds with their blocks from any grid ('r')
        var all = blocks.ToHashSet();
        var children = tree.ToDictionary<SysGrid, SysGrid, List<(string Id, string Name, List<Entity> Blocks)>>(s => s, s => per == 'g'
            ? (onGrid.TryGetValue(s.G.Grid, out var bs) ? BlockRowsOf(bs, DepthOf(s) + 1, IdOf) : new())
            : GroupRowsOf(s, all, t.Search, IdOf), ReferenceEqualityComparer.Instance);
        var units = new List<(string Id, string Name, List<Entity> Blocks)>();
        foreach (var s in tree)
        {
            var total = tree.Where(x => ReferenceEquals(x, s) || IsUnder(x, s)).SelectMany(x => children[x]).SelectMany(u => u.Blocks).Distinct().ToList();
            if (total.Count == 0) continue;   // a grid with nothing to show (nor anything under it) leaves no row
            units.Add((GridRowId(s), Indent(DepthOf(s)) + s.G.Name.ToUpperInvariant(), total));
            units.AddRange(children[s]);
        }
        return units;
    }

    /// <summary>Blocks as child rows, by name (idPrefix: a group's id, for the blocks listed under it).</summary>
    private static List<(string Id, string Name, List<Entity> Blocks)> BlockRowsOf(List<Entity> bs, int depth, Func<Entity, string> idOf, string idPrefix = "") =>
        ByName(bs.Select(b => (idPrefix + idOf(b), Indent(depth) + BlockRow(b).Name.ToUpperInvariant(), new List<Entity> { b })));

    /// <summary>The block groups a grid holds (that hold any of these blocks, on any grid) as child rows, by name, each
    /// followed by its blocks. Group ids: "grp.NAME" on the screen's own grid (old saves), "grp.KEY.NAME" on others; a
    /// group's block "GROUPID.BLOCKID".</summary>
    private static List<(string Id, string Name, List<Entity> Blocks)> GroupRowsOf(SysGrid s, HashSet<Entity> mine, string search, Func<Entity, string> idOf)
    {
        var rows = new List<(string Id, string Name, List<Entity> Blocks)>();
        int depth = DepthOf(s) + 1;
        foreach (var (name, gb) in GroupsOf(s.G.Grid, search).OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase))
        {
            var hit = gb.Where(mine.Contains).ToList();
            if (hit.Count == 0) continue;
            string id = "grp." + (s.Parent == null ? "" : s.Key + ".") + InfoTile.Key(name.ToUpperInvariant());
            rows.Add((id, Indent(depth) + name.ToUpperInvariant(), hit));
            rows.AddRange(BlockRowsOf(hit, depth + 1, idOf, id + "."));
        }
        return rows;
    }

    private static string Indent(int depth) => new string(' ', 2 * depth);

    private static bool IsUnder(SysGrid s, SysGrid top) { for (var p = s.Parent; p != null; p = p.Parent) if (ReferenceEquals(p, top)) return true; return false; }

    /// <summary>Rows sorted by name; twins (same name) always in the same order.</summary>
    private static List<(string Id, string Name, List<Entity> Blocks)> ByName(IEnumerable<(string Id, string Name, List<Entity> Blocks)> rows)
    {
        var list = rows.ToList();
        list.Sort((a, c) => string.Compare(a.Name, c.Name, StringComparison.OrdinalIgnoreCase) is var n && n != 0 ? n : string.CompareOrdinal(a.Id, c.Id));
        return list;
    }

    /// <summary>SELECT: the blocks the ticked rows hold, a ship or group row bringing all of its own (ALL: every block).</summary>
    private static HashSet<Entity> CountedOf(Entity lcd, List<Entity> blocks, InfoTile t)
    {
        if (!t.Selecting) return blocks.ToHashSet();
        var counted = new HashSet<Entity>();
        foreach (var (id, _, bs) in ReadUnits(lcd, blocks, t)) if (t.IsTicked(id)) counted.UnionWith(bs);
        return counted;
    }

    /// <summary>Widgets that make one row per block (CARGO, PRODUCTION, DAMAGE): FIND BY GRID / GROUP lays those rows
    /// out as the ship tree, a ship or group row being what sum makes of its blocks.</summary>
    private static List<InfoMachine> TreeOf(Entity lcd, InfoTile t, Dictionary<Entity, InfoMachine> perBlock, Func<List<Entity>, InfoMachine> sum) =>
        ReadUnits(lcd, perBlock.Keys.ToList(), t)
            .Select(u => (IsParentRow(u.Id) ? sum(u.Blocks) : perBlock[u.Blocks[0]]) with { Id = u.Id, Name = u.Name }).ToList();

    /// <summary>A row name's place in the tree (two leading spaces per level) and the name itself.</summary>
    internal static (int Depth, string Name) TreeName(string name)
    {
        string plain = name.TrimStart(' ');
        return ((name.Length - plain.Length) / 2, plain);
    }

    /// <summary>A ship or group row, the parent of the rows under it (a block's id ends in its cell, ".bX_Y_Z").</summary>
    internal static bool IsParentRow(string id) => id.StartsWith("grid.") || id.StartsWith("grp.") && !id.Contains(".b");

    /// <summary>The ship tree (FIND BY GRID or GROUP) lays its rows out itself: widgets keep that order.</summary>
    private static bool IsTree(InfoTile t) => t.Has("fgrid") || t.Has("fr");

    /// <summary>Reading widgets: a row per grid, per group or per block, as FIND BY says.</summary>
    private static List<(string Id, string Name, List<Entity> Blocks)> ReadUnits(Entity lcd, List<Entity> blocks, InfoTile t) =>
        UnitsOf(lcd, blocks, t, t.Has("fgrid") ? 'g' : t.Has("fr") ? 'r' : 'b');

    private static string GridRowId(SysGrid s) => "grid." + s.Key;

    /// <summary>The tree's order: each grid, then the grids hanging from it (by name).</summary>
    private static List<SysGrid> TreeOrder(List<SysGrid> sys)
    {
        IEnumerable<SysGrid> Under(SysGrid? p) => sys.Where(s => ReferenceEquals(s.Parent, p)).OrderBy(s => s.G.Name, StringComparer.OrdinalIgnoreCase).SelectMany(s => Under(s).Prepend(s));
        return Under(null).ToList();
    }
}
