using System.Diagnostics;
using System.Runtime.CompilerServices;
using Keen.Game2.Simulation.StreamedUI;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.MechanicalBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Production.ItemConverters;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.ResourceDistribution.Inventories;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.ResourceDistribution.Resources;
using Keen.Game2.Simulation.WorldObjects.Items;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Library.Utils;
using SE2Core;

namespace SE2Touchscreen.Game;

/// <summary>
/// Step 1 of the screen OS plan: the DATA HUB. One entry per grid, built from the grid's own block storage
/// (no more world-wide block searches), rebuilt only when the grid's block count changes (or every 60 s as a safety net).
/// Grids joined to each other form a SYSTEM (BlockSource.cs: which grids and blocks a widget reads).
/// Item counts listen to the grid's own inventory events, power totals come from the grid's power manager.
/// </summary>
internal static partial class Hooks
{
    internal sealed class HubGrid
    {
        public CubeGridComponent Grid = null!;
        public readonly List<Entity> Functional = new(), Inventory = new(), Converters = new(), Tanks = new(), Mechanical = new(), Plates = new();
        public int Count = -1;
        public long BuiltMs, CheckedMs;
        public int ItemEvents;          // bumped by the game's ItemsAdded / ItemsRemoved signals
        public bool Subscribed;
        public string Name = "";
    }

    private static readonly ConditionalWeakTable<CubeGridComponent, HubGrid> HubGrids = new();
    private static readonly Stopwatch HubClock = new();
    private static double _hubMs; private static int _hubBuilds; private static long _hubLogMs;
    private static bool _itemEventsSeen;

    /// <summary>The hub entry for a grid, its block index fresh (checked at most every 0.5 s).</summary>
    private static HubGrid HubOf(CubeGridComponent g)
    {
        var h = HubGrids.GetValue(g, k => new HubGrid { Grid = k });
        long now = Environment.TickCount64;
        if (now - h.CheckedMs < 500 && h.Count >= 0) return h;
        h.CheckedMs = now;
        HubClock.Restart();
        int n = 0;
        var span = g.CubeBlockStorage.GetAllCubeBlocks();
        for (int i = 0; i < span.Length; i++) if (span[i] != null) n++;
        if (n != h.Count || now - h.BuiltMs > 60000) Rebuild(h, n, now);   // count changed, or a 60 s safety net
        _hubMs += HubClock.Elapsed.TotalMilliseconds;
        return h;
    }

    private static HubGrid? HubOf(Entity block) => Find<CubeBlockComponent>(block)?.Grid is { } g ? HubOf(g) : null;

    private static void Rebuild(HubGrid h, int n, long now)
    {
        h.Functional.Clear(); h.Inventory.Clear(); h.Converters.Clear(); h.Tanks.Clear(); h.Mechanical.Clear(); h.Plates.Clear();
        var span = h.Grid.CubeBlockStorage.GetAllCubeBlocks();
        for (int i = 0; i < span.Length; i++)
        {
            var cb = span[i];
            if (cb?.Entity is not { } e) continue;
            if (Find<MechanicalBlockComponent>(e) != null) h.Mechanical.Add(e);
            if (Find<MagneticBlockComponent>(e) is { } plate) { h.Plates.Add(e); NotePlate(plate); }   // card 6: mag plates join too
            if (Find<FunctionalBlockComponent>(e) == null) continue;
            h.Functional.Add(e);
            if (Find<ItemConverterComponent>(e) != null) h.Converters.Add(e);
            if (IsTank(e)) h.Tanks.Add(e);
            else if (e.Components.Any(c => c is InventoryComponent) && !IsPowerStore(e)) h.Inventory.Add(e);
        }
        h.Count = n; h.BuiltMs = now; _hubBuilds++;
        try { h.Name = h.Grid.DisplayName.EvaluateText(); } catch { h.Name = "GRID"; }
        if (!h.Subscribed)
        {
            h.Subscribed = true;
            try
            {
                var ge = h.Grid.Entity;
                InventorySystemComponent.ItemsAddedSignal.ExternalApi added = delegate { h.ItemEvents++; NoteItemEvent(h); };
                InventorySystemComponent.ItemsRemovedSignal.ExternalApi removed = delegate { h.ItemEvents++; NoteItemEvent(h); };
                InventorySystemComponent.ItemsAddedSignal.Subscribe(ge, added);
                InventorySystemComponent.ItemsRemovedSignal.Subscribe(ge, removed);
            }
            catch (Exception ex) { if (LoggedRes.Add("hub-sub")) Log.Write($"Step 1 hub: item events unavailable ({ex.GetType().Name}: {ex.Message}) - item tiles keep their timer"); }
        }
        if (LoggedRes.Add("hub:" + h.Name + ":" + n))
            Log.Write($"Step 1 hub: indexed '{h.Name}' - {n} blocks, {h.Functional.Count} functional, {h.Inventory.Count} storage, {h.Converters.Count} machines, {h.Tanks.Count} tanks, {h.Mechanical.Count} rotor/piston/connector parts, {h.Plates.Count} mag plates");
    }

    private static void NoteItemEvent(HubGrid h)
    {
        if (_itemEventsSeen) return;
        _itemEventsSeen = true;
        Log.Write($"Step 1 hub: first item event from the game ('{h.Name}') - item tiles now update on change");
    }

    /// <summary>Sum of the game's item events over the screen's system - item tiles re-read only when it moves.</summary>
    private static int SystemItemVersion(Entity lcd) => SystemOf(lcd).Sum(s => s.G.ItemEvents + s.G.Count * 7919);

    // ---------------------------------------------------------------- the game's own power totals

    private static Keen.VRage.Library.Localization.LocKey? _energyType;

    /// <summary>The grid power manager's own totals (what the game's grid HUD shows): available and consumed.</summary>
    private static (double Available, double Consumed)? GridPower(HubGrid h)
    {
        try
        {
            _energyType ??= Singleton<DefinitionManager>.Instance.GetConfiguration<GridHUDStatusConfiguration>().EnergyResourceType.Name;
            var dist = h.Grid.Entity.TryGet<ResourceDistributorComponent>();
            if (dist?.TryGetResourceStats(_energyType.Value) is not { } st) return null;   // LocKey -> StringId, as the game's HUD does
            return (Num(st.AvailableResources), Num(st.ConsumedResources));
        }
        catch (Exception ex)
        {
            if (LoggedRes.Add("gridpower")) Log.Write($"Step 1 hub: grid power totals unavailable ({ex.GetType().Name}: {ex.Message})");
            return null;
        }
    }

    // ---------------------------------------------------------------- names, looked up once

    private static readonly Dictionary<object, string> NameCache = new();

    /// <summary>A definition's display name, translated once and kept (the game logged hundreds of thousands of
    /// lookups per session before).</summary>
    private static string DefName(ItemDefinition d)
    {
        if (NameCache.TryGetValue(d, out var n)) return n;
        try { n = d.DisplayName.EvaluateText(); } catch { n = "?"; }
        if (NameCache.Count > 5000) NameCache.Clear();
        return NameCache[d] = n;
    }

    /// <summary>Once a minute: how much time the hub spent (block index checks and rebuilds).</summary>
    private static void HubReport()
    {
        long now = Environment.TickCount64;
        if (now - _hubLogMs < 60000) return;
        if (_hubLogMs != 0) Log.Write($"Step 1 hub: last minute {_hubMs:F1} ms in block indexes, {_hubBuilds} rebuild(s), item events {(_itemEventsSeen ? "on" : "not seen")}");
        _hubLogMs = now; _hubMs = 0; _hubBuilds = 0;
    }
}
