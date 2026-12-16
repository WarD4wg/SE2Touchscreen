using System.Runtime.CompilerServices;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Production.ItemConverters;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Components;
using SE2Core;
using System.Reflection;
using static Keen.Game2.Simulation.WorldObjects.CubeBlocks.Production.ItemConverters.ItemConverterComponent;

namespace SE2Touchscreen.Game;

/// <summary>
/// Production machines, server side: a machine's current job (recipe, inputs, progress, time), its queue and the
/// ASSIGN mode that keeps one product running. The machine page and the production widgets read it from here.

/// </summary>
internal static partial class Hooks
{
    /// <summary>Production LCD -> the machine it shows (rebuilt every scan; requests from that screen act on the machine).</summary>
    private static readonly Dictionary<(Entity, int), Entity> ProdTargets = new();   // per screen
    private static List<Entity>? _converters;
    private static readonly OnceSet LoggedProd = new();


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
        // assigned product: the whole queue (current + waiting) is one recipe, many times over (see AssignRecipe)
        string? assigned = null, assignedItem = null;
        int assignedIndex = -1;
        ItemRecipeDefinition? needsOf = machine.Data.TryGet<ConversionQueueItem>(out var cur2) ? cur2.Recipe.Value : null;
        try
        {
            var only = AssignedOf(QueueOf(machine))?.Recipe;
            needsOf ??= only;
            if (only != null)
            {
                if (only.Outputs.Length > 0) { assigned = only.Outputs[0].Item.DisplayName.EvaluateText(); assignedItem = only.Outputs[0].Item.Guid.ToString(); }
                assignedIndex = GroupIndexOf(conv, only);   // recipe merger: the product's group
            }
        }
        catch (Exception ex) { if (LoggedProd.Add("assign-read")) Log.Write($"Reading the assignment failed: {ex.GetType().Name}: {ex.Message}"); }
        // nothing running but jobs waiting (usually short of inputs) - show the next one instead of "no job"
        string? next = null, nextItem = null;
        if (recipe == null && assigned == null)
        {
            try
            {
                var head = QueueOf(machine).Select(e => e.Recipe).FirstOrDefault();
                if (head != null && head.Outputs.Length > 0)
                {
                    next = head.Outputs[0].Item.DisplayName.EvaluateText();
                    nextItem = head.Outputs[0].Item.Guid.ToString();
                    needsOf ??= head;
                }
            }
            catch { }   // no next job readable: shown empty
        }
        return new ProdInfo(false, recipe, inputs, output, progress, left, total, conv.Crafting, null, assigned, assignedItem, assignedIndex,
                            needsOf != null ? InputsOf(needsOf) : null, RequestsOn(machine), AssignMode(machine), next, nextItem);
    }

    /// <summary>A recipe's inputs: item, name, amount per craft.</summary>
    private static List<ProdInput> InputsOf(ItemRecipeDefinition r)
    {
        var list = new List<ProdInput>();
        foreach (var a in r.Inputs)
        {
            string name;
            try { name = a.Item.DisplayName.EvaluateText(); } catch { name = "?"; }
            list.Add(new ProdInput(a.Item.Guid.ToString(), name, (double)a.Amount));
        }
        return list;
    }

    /// <summary>Assigning a product = the machine's queue is that one recipe, AssignTimes over. The queue is the game's
    /// own saved state, so the assignment survives saves and needs no data of ours; a recipe short of inputs goes back
    /// into the queue and the machine waits (pulling inputs through conveyors) instead of dropping it. The game has no
    /// saved per-block setting a plugin can use, so the count itself is the marker: the plugin keeps an assignment at
    /// AssignTimes every scan, so it never drops below AssignMinTimes, while a player's own job from the vanilla
    /// terminal is far smaller.</summary>
    private const int AssignTimes = 10000, AssignMinTimes = PanelQueueEntry.AssignMinTimes;
    /// <summary>Before AssignMinTimes was 9000, an assignment was only topped up below 5000: one seen at load in that
    /// band is taken as an assignment once and topped up, so worlds saved earlier keep theirs.</summary>
    private const int OldAssignMinTimes = 5000;
    private static readonly ConditionalWeakTable<Entity, object> CheckedOldAssignment = new();

    /// <summary>The machine's whole queue in order: the running job first, then the waiting ones.</summary>
    /// <param name="playerOnly">skip entries another machine requested (they carry a Requester)</param>
    private static List<(ItemRecipeDefinition Recipe, int Times)> QueueOf(Entity machine, bool playerOnly = false)
    {
        var list = new List<(ItemRecipeDefinition, int)>();
        if (machine.Data.TryGet<ConversionQueueItem>(out var cur) && cur.Recipe.Value is { } r0 && !(playerOnly && cur.Requester != null))
            list.Add((r0, cur.Times));
        if (machine.Data.TryGet<ConversionQueueData>(out var qd))
            foreach (var q in qd.ConversionQueue)
                if (q.Recipe.Value is { } r && !(playerOnly && q.Requester != null)) list.Add((r, q.Times));
        return list;
    }

    // ---- assigned machines refuse item requests ----
    // Vanilla: a machine that needs an input asks every converter on its conveyor network that can make it
    // (cache built from CanProduceItem) and enqueues the recipe there. There is no per-block "accept requests"
    // option, so an assigned machine answers "I make nothing" to that check, and the caches are rebuilt
    // whenever an assignment changes.
    public static Feature AssignNoRequests = null!;
    private static MethodBase? _invalidateConverters;
    private static readonly OnceSet LoggedRefuse = new();
    /// <summary>Machines the player switched to "requests off" (personal use). In memory for now - resets on reload.</summary>
    private static readonly HashSet<Entity> RequestsOff = new();

    /// <summary>Machines switched to ASSIGN mode that have no product chosen yet. In memory only: once a
    /// product is chosen the assignment lives in the game's own saved queue.</summary>
    private static readonly HashSet<Entity> AssignModeOn = new();

    /// <summary>A machine is either a QUEUE machine (one-off jobs + requests) or an ASSIGN machine (one product, nonstop).</summary>
    private static bool AssignMode(Entity machine) => AssignModeOn.Contains(machine) || AssignedOf(QueueOf(machine)) != null;

    /// <summary>Does this machine answer other machines' item requests? Never in assign mode.</summary>
    private static bool RequestsOn(Entity machine) => !RequestsOff.Contains(machine) && !AssignMode(machine);

    /// <summary>MODE switch. Into ASSIGN: the queue is cleared (a machine cannot do both). Into QUEUE: the
    /// assignment is dropped and the machine is empty, ready for jobs.</summary>
    private static string SetMode(Entity machine, bool assign)
    {
        if (Find<ItemConverterComponent>(machine) is not { } conv) return "Not a production block";
        if (assign == AssignMode(machine)) return assign ? "Already in assign mode" : "Already in queue mode";
        string msg;
        if (assign)
        {
            AssignModeOn.Add(machine);
            int n = ClearQueue(conv);
            msg = n > 0 ? $"Assign mode - {n} queued job(s) cleared" : "Assign mode - choose a product";
        }
        else
        {
            AssignModeOn.Remove(machine);
            ClearQueue(conv);
            msg = "Queue mode - add jobs";
        }
        InvalidateRequestCaches();
        return msg;
    }

    /// <summary>REQUESTS ON/OFF button. Turning them off drops jobs other machines already queued here.</summary>
    private static string ToggleRequests(Entity machine)
    {
        if (Find<ItemConverterComponent>(machine) is not { } conv) return "Not a production block";
        if (AssignMode(machine)) return "Assigned machines never take requests";
        if (!RequestsOff.Remove(machine))
        {
            RequestsOff.Add(machine);
            var mine = QueueOf(machine, playerOnly: true);
            if (mine.Count != QueueOf(machine).Count) Rebuild(conv, mine, null);
        }
        InvalidateRequestCaches();
        return RequestsOff.Contains(machine) ? "Requests off - personal use only" : "Requests on";
    }

    private static void DeclareAssignNoRequests()
    {
        AssignNoRequests = Feature.Define("Assigned refuses requests", f =>
        {
            f.Postfix(typeof(ItemConverterComponent), "CanProduceItem", typeof(Hooks), nameof(CanProduceItemPostfix));
            _invalidateConverters = f.NeedMethod(typeof(ItemConverterComponent), "HandleConveyorGroupChanged");
        });
    }

    private static void CanProduceItemPostfix(ItemConverterComponent __instance, ref ItemRecipeDefinition? __result)
    {
        if (__result == null) return;
        try
        {
            var e = __instance.Entity;
            if (RequestsOn(e)) return;
            __result = null;
            if (LoggedRefuse.Add(PosKey(e))) Log.Write($"{e} is assigned or requests off - not offered for item requests.");
        }
        catch (Exception ex) { if (LoggedProd.Add("requestgate")) Log.Write($"Keeping an assigned machine out of item requests failed (logged once): {ex.GetType().Name}: {ex.Message}"); }
    }

    /// <summary>Every converter forgets which neighbours can make what, so requests re-route around (or back to) this machine.</summary>
    private static void InvalidateRequestCaches()
    {
        if (_invalidateConverters == null) return;
        int n = 0;
        foreach (var e in _converters ?? new List<Entity>())
        {
            try { if (Find<ItemConverterComponent>(e) is { } c) { _invalidateConverters.Invoke(c, null); n++; } } catch { }
        }
        LoggedRefuse.Clear();
        Log.Write($"Request caches rebuilt on {n} machines.");
    }

    /// <summary>The assigned product: the queue entry with a huge repeat count (one-off jobs sit in front of it).</summary>
    private static (ItemRecipeDefinition Recipe, int Times)? AssignedOf(List<(ItemRecipeDefinition Recipe, int Times)> q)
    {
        foreach (var e in q) if (e.Times >= AssignMinTimes) return e;
        return null;
    }

    /// <summary>Rewrites the queue: one-off jobs first (in order), the assignment (if any) last so it never blocks them.
    /// Stopping the running job only loses that craft's progress (inputs are taken when a craft completes).</summary>
    private static bool Rebuild(ItemConverterComponent conv, IEnumerable<(ItemRecipeDefinition Recipe, int Times)> oneOffs, (ItemRecipeDefinition Recipe, int Times)? assigned)
    {
        ClearQueue(conv);
        bool ok = true;
        foreach (var (r, t) in oneOffs) ok &= conv.TryEnqueueRecipe(r, t);
        if (assigned is { } a) ok &= conv.TryEnqueueRecipe(a.Recipe, a.Times);
        return ok;
    }

    private static bool AssignRecipe(Entity machine, int index)
    {
        if (Find<ItemConverterComponent>(machine) is not { } conv) return false;
        if (GroupAt(conv, index) is not { } g) return false;   // recipe merger: index = product group
        var r = ChooseSource(machine, g, out _);
        if (AssignedOf(QueueOf(machine))?.Recipe is { } cur && g.Sources.Contains(cur)) return true;   // already making it: keep the craft's progress
        // an assigned machine makes only its product - every other job (one-offs, requests) is dropped
        AssignModeOn.Add(machine);
        bool ok = Rebuild(conv, Array.Empty<(ItemRecipeDefinition, int)>(), (r, AssignTimes));
        InvalidateRequestCaches();
        return ok;
    }

    private static bool Unassign(Entity machine)
    {
        if (Find<ItemConverterComponent>(machine) is not { } conv) return false;
        var q = QueueOf(machine);
        if (AssignedOf(q) == null) return false;
        AssignModeOn.Add(machine);   // stays an assign machine, idle until a product is chosen (MODE switch leaves it)
        bool ok = Rebuild(conv, q.Where(e => e.Times < AssignMinTimes), null);
        InvalidateRequestCaches();
        return ok;
    }

    /// <summary>Every scan: keep assigned machines topped up so the assignment never runs out (continuous production).
    /// Only when the assignment is the last entry, so it is a plain add to its repeat count (no queue rewrite).</summary>
    private static void TopUpAssignments(Session server)
    {
        _converters ??= server.GetEntitiesOfType<ItemConverterComponent>().Where(e => Find<CubeBlockComponent>(e) != null).ToList();
        PruneMachineModes(server);
        foreach (var e in _converters)
        {
            try
            {
                var q = QueueOf(e);
                bool old = OldAssignment(e, q.Count > 0 ? q[^1].Times : 0);   // checked once, the first time a machine is seen
                if (q.Count == 0) continue;
                var last = q[^1];
                if (last.Times < AssignMinTimes && !old) continue;
                if (Find<ItemConverterComponent>(e) is { } sc) SwapStalledSource(e, sc, q, last);   // recipe merger: AUTO source ran dry
                if (last.Times >= AssignTimes) continue;
                if (Find<ItemConverterComponent>(e)?.TryEnqueueRecipe(last.Recipe, AssignTimes - last.Times) == true && LoggedProd.Add("topup:" + PosKey(e)))
                    Log.Write($"Topped up the assignment on {e} ({last.Times} -> {AssignTimes}).");
            }
            catch (Exception ex) { if (LoggedProd.Add("topup")) Log.Write($"Topping up an assignment failed (logged once): {ex.GetType().Name}: {ex.Message}"); }
        }
    }

    /// <summary>A world saved before the marker band: on the first look at a machine, is its last job an old assignment?</summary>
    private static bool OldAssignment(Entity machine, int times)
    {
        if (CheckedOldAssignment.TryGetValue(machine, out _)) return false;
        if (times >= OldAssignMinTimes && times < AssignMinTimes)
        {
            // not marked checked yet: asked again until the top-up has lifted it into the band
            if (LoggedProd.Add("oldassign:" + PosKey(machine))) Log.Write($"Assignment on {machine} kept from an older save ({times} -> {AssignTimes}).");
            return true;
        }
        CheckedOldAssignment.Add(machine, new());
        return false;
    }

    /// <summary>Forget machines that were removed (REQUESTS OFF and ASSIGN mode are kept per machine).</summary>
    private static void PruneMachineModes(Session server)
    {
        RequestsOff.RemoveWhere(m => !server.IsEntityInScene(m));
        AssignModeOn.RemoveWhere(m => !server.IsEntityInScene(m));
    }

    /// <summary>Empties a machine's queue, the running job too (at most 200 entries); how many went.</summary>
    private static int ClearQueue(ItemConverterComponent conv)
    {
        int n = 0;
        while (n < 200 && conv.DequeueRecipe(0)) n++;
        if (conv.DequeueCurrentRecipe()) n++;
        return n;
    }

    /// <summary>Every recipe the machine offers, in the definition's order (category, then recipe).</summary>
    private static IEnumerable<(ItemRecipeDefinition Recipe, string Category)> RecipeDefs(ItemConverterComponent conv)
    {
        foreach (var cat in conv.Definition.RecipeDefinitions)
        {
            string c;
            try { c = cat.Key.DisplayName.EvaluateText(); } catch { c = ""; }
            foreach (var set in cat.Value)
                foreach (var r in set.Recipes) yield return (r, c);
        }
    }

    /// <summary>Recipe merger: one entry per product (group); Index is the group's place. Its inputs are the
    /// source the machine would use now (AUTO or the player's locked one).</summary>
    private static List<ProdRecipe> RecipesOf(Entity machine)
    {
        var list = new List<ProdRecipe>();
        if (Find<ItemConverterComponent>(machine) is not { } conv) return list;
        int i = 0;
        foreach (var g in GroupsOf(conv))
        {
            var r = ChooseSource(machine, g, out bool locked);
            string inputs = "";
            string? item = null;
            try
            {
                if (r.Outputs.Length > 0) item = r.Outputs[0].Item.Guid.ToString();
                inputs = string.Join(" + ", r.Inputs.ToArray().Select(a => $"{a.Amount} {a.Item.DisplayName.EvaluateText()}"));
            }
            catch { }   // a recipe that will not read: shown without its items
            List<ProdInput>? ins = null;
            try { ins = InputsOf(r); } catch { }
            string src = g.Sources.Count > 1 ? SourceName(r) : "";
            list.Add(new ProdRecipe(i++, g.Name, item, g.Category, inputs, ins, g.Sources.Count, src, locked, ExtrasOf(r)));
        }
        return list;
    }

    /// <summary>"rec:i[:n]" / "unrec:i[:n]" -> recipe index, amount (1..1000), remove?</summary>
    private static (int Index, int Times, bool Remove)? RecArgs(string action)
    {
        bool remove = action.StartsWith("unrec:");
        var parts = action[(remove ? 6 : 4)..].Split(':');
        if (!int.TryParse(parts[0], out int i)) return null;
        int n = parts.Length > 1 && int.TryParse(parts[1], out int t) ? Math.Clamp(t, 1, 1000) : 1;
        return (i, n, remove);
    }

    /// <summary>Takes up to <paramref name="times"/> crafts of a recipe off the player's one-off jobs (newest first).
    /// Returns how many were removed. Jobs other machines requested are dropped by the rebuild and re-requested.</summary>
    private static int RemoveRecipe(Entity machine, int index, int times)
    {
        if (Find<ItemConverterComponent>(machine) is not { } conv) return 0;
        if (GroupAt(conv, index) is not { } g) return 0;   // recipe merger: any source of the product counts
        var q = QueueOf(machine, playerOnly: true);
        var assigned = AssignedOf(q);
        var oneOffs = q.Where(e => e.Times < AssignMinTimes).ToList();
        int left = times;
        for (int k = oneOffs.Count - 1; k >= 0 && left > 0; k--)
        {
            if (!g.Sources.Contains(oneOffs[k].Recipe)) continue;
            int take = Math.Min(left, oneOffs[k].Times);
            left -= take;
            oneOffs[k] = (oneOffs[k].Recipe, oneOffs[k].Times - take);
        }
        if (left == times) return 0;
        Rebuild(conv, oneOffs.Where(e => e.Times > 0), assigned);
        return times - left;
    }

    private static bool EnqueueRecipe(Entity machine, int index, int times)
    {
        if (Find<ItemConverterComponent>(machine) is not { } conv) return false;
        if (GroupAt(conv, index) is not { } g) return false;
        var r = ChooseSource(machine, g, out _);   // recipe merger: AUTO picks a source with stock now
        // an assigned machine: the one-off goes in front of the assignment (else it would wait 10000 crafts)
        var q = QueueOf(machine);
        if (AssignedOf(q) is { } a) return Rebuild(conv, q.Where(e => e.Times < AssignMinTimes).Append((r, times)), a);
        return conv.TryEnqueueRecipe(r, times);
    }

}
