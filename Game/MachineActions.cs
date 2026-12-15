using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Production.ItemConverters;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.ResourceDistribution.Resources;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Components;
using SE2Core;
using static Keen.Game2.Simulation.WorldObjects.CubeBlocks.Production.ItemConverters.ItemConverterComponent;

namespace SE2Touchscreen.Game;

/// <summary>
/// Card 8 (Rikki 2026-12-15): one set of machine actions. The block's terminal page, the THIS MACHINE widget and the
/// production page turn their button into one of these and call <see cref="MachineAct"/>: it checks the game's
/// permission for the presser once, does the action and answers with one message, the same from every screen.
/// Rules: QUEUE mode = a product press adds jobs; ASSIGN mode = the machine keeps making one product, so a product press
/// assigns it (pressed again: cleared). Leftover jobs can be removed in either mode.
/// </summary>
internal static partial class Hooks
{
    /// <summary>Runs one machine action for the presser: access first, then the action, then its message.</summary>
    private static void MachineAct(Session server, Entity machine, string what, Func<string> act)
    {
        if (!CanUse(server, machine)) { Answer("Biometrics not recognised"); return; }
        string msg;
        try { msg = act(); }
        catch (Exception ex) { Log.Write($"Machine action {what} on {BlockRow(machine).Name} failed: {ex.GetType().Name}: {ex.Message}"); msg = "Could not do that"; }
        if (msg != "") Answer(msg);
        Log.Write($"Machine action {what} on {BlockRow(machine).Name}: {msg}");
    }

    private static string TogglePower(Entity m)
    {
        if (Find<PowerableBlockComponent>(m) is not { } pw) return "";
        pw.Enabled = !pw.Enabled;
        return $"{BlockRow(m).Name}: {(pw.Enabled ? "ON" : "OFF")}";
    }

    /// <summary>A product pressed: QUEUE mode adds <paramref name="times"/> jobs, ASSIGN mode makes it the one product.</summary>
    private static string PressProduct(Entity m, int index, int times)
    {
        if (!AssignMode(m)) return EnqueueRecipe(m, index, times) ? $"Added {times} to queue" : "Cannot queue that";
        if (JobOf(m).AssignedIndex == index) return ClearAssigned(m);
        return AssignRecipe(m, index) ? "Product assigned" : "Cannot assign that";
    }

    private static string ClearAssigned(Entity m) => Unassign(m) ? "Assignment cleared" : "Not assigned";

    private static string RemoveJobs(Entity m, int index, int times)
    {
        int gone = RemoveRecipe(m, index, times);
        return gone > 0 ? $"Removed {gone} from queue" : "Nothing to remove";
    }

    private static string ClearQueue(Entity m)
    {
        if (Find<ItemConverterComponent>(m) is not { } conv) return "Not a production block";
        int n = 0;
        while (n < 200 && conv.DequeueRecipe(0)) n++;
        if (conv.DequeueCurrentRecipe()) n++;
        return n > 0 ? $"Cleared {n} job(s)" : "Queue already empty";
    }

    /// <summary>One queue entry, as the production page lists it (the running job counts first).</summary>
    private static string RemoveQueueEntry(Entity m, int index, bool running)
    {
        if (Find<ItemConverterComponent>(m) is not { } conv) return "Not a production block";
        bool hasRun = m.Data.TryGet<ConversionQueueItem>(out _);
        bool ok = running ? conv.DequeueCurrentRecipe() : conv.DequeueRecipe(index - (hasRun ? 1 : 0));
        return ok ? "Removed from queue" : "Queue changed - try again";
    }
}
