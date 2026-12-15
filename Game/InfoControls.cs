using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Doors;
using Keen.VRage.Core.Game.Systems;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.MechanicalBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.ResourceDistribution.Resources;
using Keen.VRage.Core;
using Keen.VRage.DCS.Components;
using SE2Core;

namespace SE2Touchscreen.Game;

/// <summary>
/// C1 (ADD APP > CONTROLS): widgets of buttons, one per block found by FIND BY. A press acts on that block:
/// POWER SWITCH (on / off), DOOR CONTROL (open / close), CONNECTOR (lock / unlock), BATTERY MODE and TANK MODE
/// (auto -> recharge|fill -> discharge|empty). Rows reuse InfoMachine: name, state word, level 0 = the first state
/// (drawn in full colour), 1 / 2 = the others, id = the block id.
/// </summary>
internal static partial class Hooks
{
    /// <summary>A press that would change nothing (the mockup draws it at 75% and it does not react): an UNLOCKED connector.</summary>
    internal static bool ControlDead(string kind, int level) => kind == "conn" && level == 2;

    private static bool ControlFits(Entity b, string kind) => kind switch
    {
        "switch" => Find<PowerableBlockComponent>(b) != null,
        "light" => Find<PowerableBlockComponent>(b) != null && BlockRow(b).Type.Contains("LIGHT", StringComparison.OrdinalIgnoreCase),
        "door" => Find<DoorServerComponent>(b) != null,
        "conn" => Find<ConnectorComponent>(b) != null,
        "battmode" => Find<ResourceContainerComponent>(b) != null && !IsTank(b),
        "tankmode" => Find<ResourceContainerComponent>(b) != null && IsTank(b),
        _ => false,
    };

    /// <summary>A connector's alignment (the game's START / STOP ALIGNING): Paired = it sees another connector.</summary>
    private static MechanicalBlockCounterpartAlignmentComponent.Status AlignStatus(Entity b)
    {
        try { return Find<MechanicalBlockCounterpartAlignmentComponent>(b)?.CurrentStatus ?? MechanicalBlockCounterpartAlignmentComponent.Status.Idle; }
        catch { return MechanicalBlockCounterpartAlignmentComponent.Status.Idle; }
    }

    /// <summary>A control block's state word and level (0 = first state).</summary>
    private static (string State, int Level) ControlState(Entity b, string kind)
    {
        try
        {
            switch (kind)
            {
                case "switch": case "light":
                    return Find<PowerableBlockComponent>(b)!.Enabled ? ("ON", 0) : ("OFF", 1);
                case "door":
                    var ds = Find<DoorComponent>(b)?.DoorState ?? DoorState.Closed;
                    return ds switch { DoorState.Open => ("OPEN", 0), DoorState.Opening => ("OPENING", 2), DoorState.Closing => ("CLOSING", 2), _ => ("CLOSED", 1) };
                case "conn":
                    // the mockup: LOCKED, READY (another connector in range to lock to), UNLOCKED (nothing to lock to);
                    // Rikki 2026-12-15: ALIGNING (the game's own START ALIGNING is pulling the ships together) and IN RANGE
                    // (another connector seen but too far to lock: a press starts aligning)
                    var cc = Find<ConnectorComponent>(b)!;
                    if (cc.IsConnected) return ("LOCKED", 0);
                    var other = b.Components.OfType<IMechanicalBlockCounterpartProvider>().FirstOrDefault()?.TryGetCounterpart();
                    if (other != null && cc.CanConnectTo(other)) return ("READY", 1);
                    var al = AlignStatus(b);
                    if ((al & MechanicalBlockCounterpartAlignmentComponent.Status.Aligning) != 0) return ("ALIGNING", 1);
                    return (al & MechanicalBlockCounterpartAlignmentComponent.Status.Paired) != 0 ? ("IN RANGE", 3) : ("UNLOCKED", 2);
                case "battmode":
                case "tankmode":
                    bool tank = kind == "tankmode";
                    return Find<ResourceContainerComponent>(b)!.Mode switch
                    {
                        ContainerMode.Charge => (tank ? "FILL" : "RECHARGE", 1),
                        ContainerMode.Discharge => (tank ? "EMPTY" : "DISCHARGE", 2),
                        _ => ("AUTO", 0),
                    };
            }
        }
        catch { }
        return ("?", 1);
    }

    /// <summary>BUTTONS (from the mockup): EACH BLOCK ("bEach") = a button per block; ONE BUTTON ("bOne") = one button for
    /// everything found; PER GROUP (default) = with FIND BY GRID each grid is one button, with FIND BY GROUP each block
    /// group, else a button per block. A unit's id: the block id, "grid.KEY", "grp.NAME", "all." for the one button.</summary>
    private static List<(string Id, string Name, List<Entity> Blocks)> ControlUnits(Entity lcd, InfoTile t)
    {
        var blocks = FunctionalFor(lcd, t).Where(b => ControlFits(b, t.Kind) && Matches(b, t, out _)).ToList();
        if (t.Has("bOne"))
            return blocks.Count > 0 ? new() { ("all.", t.Title != "" ? t.Title : InfoLabel(t.Kind), blocks) } : new();
        return UnitsOf(lcd, blocks, t, t.Has("bEach") ? 'b' : t.Has("fgrid") ? 'g' : t.Has("fr") ? 'r' : 'b');   // card 6: the one row maker (BlockSource.cs)
    }

    /// <summary>The settings list's right-hand text for one block (mockup): TYPE  ·  GRID.</summary>
    private static string BlockMeta(Entity b)
    {
        string gn = "";
        try { gn = Find<CubeBlockComponent>(b)?.Grid?.DisplayName.EvaluateText() ?? ""; } catch { }
        return string.Join("  ·  ", new[] { BlockRow(b).Type, gn }.Where(x => x != "")).ToUpperInvariant();
    }

    /// <summary>A unit's state: its blocks' own when they agree; mixed = MIXED (amber), a connector group READY if any is.</summary>
    private static (string State, int Level) UnitState(List<Entity> bs, string kind)
    {
        var st = bs.Select(b => ControlState(b, kind)).ToList();
        if (st.Count == 0) return ("?", 1);
        if (st.All(x => x.Level == st[0].Level)) return st[0];
        if (kind == "conn")
            foreach (var w in new[] { "READY", "LOCKED", "ALIGNING", "IN RANGE" })
                if (st.FirstOrDefault(x => x.State == w) is { State: not null } hit) return hit;
        return ("MIXED", 2);
    }

    private static InfoTileData ControlTile(Entity lcd, InfoTile t)
    {
        var rows = new List<InfoMachine>();
        var all = new HashSet<Entity>();
        foreach (var (id, name, bs) in ControlUnits(lcd, t))
        {
            var (st, lv) = UnitState(bs, t.Kind);
            all.UnionWith(bs);
            string meta = id.StartsWith("grid.") ? $"SHIP  ·  {bs.Count} BLOCKS" : id.StartsWith("grp.") && bs.Count > 1 || id == "all." ? $"{bs.Count} BLOCKS" : BlockMeta(bs[0]);
            rows.Add(new InfoMachine(name, null, null, 0, st, lv, id, meta));
        }
        return new InfoTileData(all.Count, 0, new(), rows, new());
    }

    /// <summary>A door's own little panel (vanilla Terminal part made a screen): one button, this door.</summary>
    private static void ToggleOwnDoor(Session server, Entity door)
    {
        if (!CanUse(server, door) || Find<DoorServerComponent>(door) is not { } ds) return;
        bool open = !((Find<DoorComponent>(door)?.DoorState ?? DoorState.Closed) is DoorState.Open or DoorState.Opening);
        try { ds.ToggleOpenState(open); } catch (Exception ex) { Log.Write($"Door panel: toggle failed: {ex.GetType().Name}: {ex.Message}"); }
    }

    /// <summary>What a door's own panel shows: the word and how far along it is (0 closed .. 1 open colour).</summary>
    private static (string Word, int Level)? OwnDoorState(Entity e) =>
        Find<DoorComponent>(e) is { } d ? ControlState(e, "door") : null;

    /// <summary>press:i:unitId - act on one button of a controls widget (a block, a group, or everything): only the
    /// blocks the player who pressed may use (a docked ship's group can hold other players' blocks).</summary>
    private static void PressControl(Session server, Entity lcd, InfoTile t, string id)
    {
        var u = ControlUnits(lcd, t).FirstOrDefault(x => x.Id == id);
        if (u.Blocks == null || u.Blocks.Count == 0) { Answer("Block not found"); return; }
        var bs = u.Blocks.Where(b => CanUse(server, b)).ToList();
        if (bs.Count == 0) { Answer("Biometrics not recognised"); return; }
        string name = u.Name;
        try
        {
            switch (t.Kind)
            {
                case "switch": case "light":
                {
                    // all on: switch them off; else switch them all on
                    bool on = !bs.All(b => Find<PowerableBlockComponent>(b)!.Enabled);
                    foreach (var b in bs) Find<PowerableBlockComponent>(b)!.Enabled = on;
                    Answer($"{name}: {(on ? "ON" : "OFF")}");
                    break;
                }
                case "door":
                {
                    // all open (or opening): close them; else open them all
                    bool open = !bs.All(b => (Find<DoorComponent>(b)?.DoorState ?? DoorState.Closed) is DoorState.Open or DoorState.Opening);
                    foreach (var b in bs) Find<DoorServerComponent>(b)!.ToggleOpenState(open);
                    Answer($"{name}: {(open ? "OPENING" : "CLOSING")}");
                    break;
                }
                case "conn":
                {
                    // any locked: unlock them; else lock every one that is READY; else a second press stops ALIGNING; else
                    // connectors that see another one but are too far start the game's own aligning (Rikki 2026-12-15)
                    var cs = bs.Select(b => (B: b, C: Find<ConnectorComponent>(b)!, S: ControlState(b, "conn").State)).ToList();
                    if (cs.Any(x => x.C.IsConnected)) { foreach (var x in cs.Where(x => x.C.IsConnected)) x.C.RequestDisconnect(); Answer($"{name}: UNLOCKED"); }
                    else if (cs.Where(x => x.S == "READY").ToList() is { Count: > 0 } ready) { foreach (var x in ready) x.C.RequestConnect(); Answer($"{name}: LOCKING"); }
                    else if (cs.Where(x => x.S == "ALIGNING").ToList() is { Count: > 0 } aligning)
                    {
                        foreach (var x in aligning) Find<MechanicalBlockCounterpartAlignmentComponent>(x.B)?.RequestStopAligning();
                        Answer($"{name}: ALIGNING STOPPED");
                    }
                    else if (cs.Where(x => x.S == "IN RANGE").ToList() is { Count: > 0 } near)
                    {
                        foreach (var x in near) Find<MechanicalBlockCounterpartAlignmentComponent>(x.B)?.RequestStartAligning();
                        Answer($"{name}: ALIGNING");
                    }
                    else Answer($"{name}: NOTHING IN RANGE TO LOCK TO");
                    break;
                }
                case "battmode":
                case "tankmode":
                {
                    // the next mode after the first block's, for all of them
                    var mode = Find<ResourceContainerComponent>(bs[0])!.Mode switch { ContainerMode.Auto => ContainerMode.Charge, ContainerMode.Charge => ContainerMode.Discharge, _ => ContainerMode.Auto };
                    foreach (var b in bs) Find<ResourceContainerComponent>(b)!.Mode = mode;
                    Answer($"{name}: {ControlState(bs[0], t.Kind).State}");
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            Log.Write($"C1 control {t.Kind} press failed: {ex.GetType().Name}: {ex.Message}");
            Answer("Could not do that");
        }
    }
}
