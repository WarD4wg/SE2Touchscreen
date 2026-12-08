using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Doors;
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
    internal static bool IsControlKind(string kind) => kind is "switch" or "door" or "conn" or "battmode" or "tankmode";

    private static bool ControlFits(Entity b, string kind) => kind switch
    {
        "switch" => Find<PowerableBlockComponent>(b) != null,
        "door" => Find<DoorServerComponent>(b) != null,
        "conn" => Find<ConnectorComponent>(b) != null,
        "battmode" => Find<ResourceContainerComponent>(b) != null && !IsTank(b),
        "tankmode" => Find<ResourceContainerComponent>(b) != null && IsTank(b),
        _ => false,
    };

    /// <summary>A control block's state word and level (0 = first state).</summary>
    private static (string State, int Level) ControlState(Entity b, string kind)
    {
        try
        {
            switch (kind)
            {
                case "switch":
                    return Find<PowerableBlockComponent>(b)!.Enabled ? ("ON", 0) : ("OFF", 1);
                case "door":
                    var ds = Find<DoorComponent>(b)?.DoorState ?? DoorState.Closed;
                    return ds switch { DoorState.Open => ("OPEN", 0), DoorState.Opening => ("OPENING", 2), DoorState.Closing => ("CLOSING", 2), _ => ("CLOSED", 1) };
                case "conn":
                    return Find<ConnectorComponent>(b)!.IsConnected ? ("LOCKED", 0) : ("UNLOCKED", 1);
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

    private static InfoTileData ControlTile(Entity lcd, InfoTile t)
    {
        var rows = new List<InfoMachine>();
        foreach (var b in GridFunctional(lcd))
        {
            if (!ControlFits(b, t.Kind) || !Matches(b, t, out var row)) continue;
            var (st, lv) = ControlState(b, t.Kind);
            rows.Add(new InfoMachine(row.Name, null, null, 0, st, lv, BlockId(b)));
        }
        rows.Sort((a, c) => string.Compare(a.Name, c.Name, StringComparison.OrdinalIgnoreCase));
        return new InfoTileData(rows.Count, 0, new(), rows, new());
    }

    /// <summary>press:i:blockId - act on one block of a controls widget.</summary>
    private static void PressControl(Entity lcd, InfoTile t, string id)
    {
        var b = GridFunctional(lcd).FirstOrDefault(e => BlockId(e) == id && ControlFits(e, t.Kind));
        if (b == null) { AnyScreen.SetStatus("Block not found"); return; }
        string name = BlockRow(b).Name;
        try
        {
            switch (t.Kind)
            {
                case "switch":
                    var pw = Find<PowerableBlockComponent>(b)!;
                    pw.Enabled = !pw.Enabled;
                    AnyScreen.SetStatus($"{name}: {(pw.Enabled ? "ON" : "OFF")}");
                    break;
                case "door":
                    var ds = Find<DoorComponent>(b)?.DoorState ?? DoorState.Closed;
                    bool open = ds is DoorState.Closed or DoorState.Closing;
                    Find<DoorServerComponent>(b)!.ToggleOpenState(open);
                    AnyScreen.SetStatus($"{name}: {(open ? "OPENING" : "CLOSING")}");
                    break;
                case "conn":
                    var cn = Find<ConnectorComponent>(b)!;
                    if (cn.IsConnected) { cn.RequestDisconnect(); AnyScreen.SetStatus($"{name}: UNLOCKED"); }
                    else { cn.RequestConnect(); AnyScreen.SetStatus($"{name}: LOCKING (needs a connector in range)"); }
                    break;
                case "battmode":
                case "tankmode":
                    var rc = Find<ResourceContainerComponent>(b)!;
                    rc.Mode = rc.Mode switch { ContainerMode.Auto => ContainerMode.Charge, ContainerMode.Charge => ContainerMode.Discharge, _ => ContainerMode.Auto };
                    AnyScreen.SetStatus($"{name}: {ControlState(b, t.Kind).State}");
                    break;
            }
        }
        catch (Exception ex)
        {
            Log.Write($"C1 control {t.Kind} press failed: {ex.GetType().Name}: {ex.Message}");
            AnyScreen.SetStatus("Could not do that");
        }
        // the next read shows the new state at once
        foreach (var k in InfoCache.Keys.Where(k => k.Lcd.Item1 == lcd).ToList()) InfoCache.Remove(k);
    }
}
