using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Production.ItemConverters;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Components;
using SE2Core;
using static Keen.Game2.Simulation.WorldObjects.CubeBlocks.Production.ItemConverters.ItemConverterComponent;

namespace SE2Touchscreen.Game;

/// <summary>
/// Proof 8, server side: an LCD set to "Themed: Production" shows the nearest production machine on its own grid
/// (any block with an ItemConverterComponent; nearest within 25 m if none is on the grid). Inventories, queue and
/// power come from the machine's normal panel read; this adds the current job (recipe, inputs, progress, time).
/// </summary>
internal static partial class Hooks
{
    /// <summary>Production LCD -> the machine it shows (rebuilt every scan; requests from that screen act on the machine).</summary>
    private static readonly Dictionary<Entity, Entity> ProdTargets = new();
    private static List<Entity>? _converters;
    private static readonly HashSet<string> LoggedProd = new();

    private static PanelState ReadProduction(Session server, Entity lcd)
    {
        var machine = ProductionMachineFor(server, lcd);
        if (machine == null) return ReadPanel(lcd) with { Prod = ProdInfo.None };
        ProdTargets[lcd] = machine;

        var st = ReadPanel(machine);
        var job = JobOf(machine);
        if (LoggedProd.Add(st.Name))
            Log.Write($"Proof 8: production screen shows '{st.Name}' ({(SameGrid(lcd, machine) ? "same grid" : "nearest, other grid")}); job {job.Recipe ?? "none"}, {job.RecipeSeconds:F1}s");
        return st with { Prod = job };
    }

    /// <summary>The machine's current job: recipe, its first output and inputs, progress and time.</summary>
    private static ProdInfo JobOf(Entity machine)
    {
        var conv = Find<ItemConverterComponent>(machine)!;
        string? recipe = null, output = null;
        var inputs = new List<string>();
        double total = 0, left = 0, progress = 0;
        if (machine.Data.TryGet<ConversionQueueItem>(out var cur) && cur.Recipe.Value is { } r)
        {
            if (r.Outputs.Length > 0)
            {
                output = r.Outputs[0].Item.Guid.ToString();
                try { recipe = r.Outputs[0].Item.DisplayName.EvaluateText(); } catch { recipe = "?"; }
            }
            foreach (var a in r.Inputs) inputs.Add(a.Item.Guid.ToString());
            float speed = conv.Definition.SpeedMultiplier;
            total = (r.TimeToConvert / (speed > 0 ? speed : 1f)).TotalSeconds;
            left = machine.Data.TryGet<CurrentRecipeData>(out var t) ? t.TimeLeft.TotalSeconds : total;
            progress = total > 0 ? Math.Clamp(1 - left / total, 0, 1) : 0;
        }
        return new ProdInfo(false, recipe, inputs, output, progress, left, total, conv.Crafting);
    }

    private static Entity? ProductionMachineFor(Session server, Entity lcd)
    {
        _converters ??= server.GetEntitiesOfType<ItemConverterComponent>().Where(e => Find<CubeBlockComponent>(e) != null).ToList();
        var p = WorldPos(lcd);
        Entity? best = null, bestOther = null;
        double bd = double.MaxValue, bo = 25 * 25;
        foreach (var e in _converters)
        {
            if (e == lcd) continue;
            var q = WorldPos(e);
            double dx = q[0] - p[0], dy = q[1] - p[1], dz = q[2] - p[2], d = dx * dx + dy * dy + dz * dz;
            if (SameGrid(lcd, e)) { if (d < bd) { bd = d; best = e; } }
            else if (d < bo) { bo = d; bestOther = e; }
        }
        return best ?? bestOther;
    }

    private static bool SameGrid(Entity a, Entity b)
    {
        var ga = Find<CubeBlockComponent>(a)?.Grid;
        return ga != null && ga == Find<CubeBlockComponent>(b)?.Grid;
    }
}
