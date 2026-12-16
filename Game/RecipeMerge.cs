using System.Runtime.CompilerServices;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Lcd;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Production.ItemConverters;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Components;
using SE2Core;

namespace SE2Touchscreen.Game;

/// <summary>
/// Recipe Merger: a machine's recipes grouped by what they make, so the smelter shows ONE "Iron Ingot" instead of
/// one per ore (generic ore, concentrate, raw mineral, ...). Each group picks its SOURCE recipe:
///   a PRIORITY LIST per product: the first source in the list that has stock on the machine's grid is used (else
///   the first). The default list is best yield first; the player reorders it (source chip on the product tile:
///   click = rotate, right click = default; or the SOURCE PRIORITY widget: click a source = move it to the top).
/// The game only ever sees normal recipes: queueing / assigning a group queues the chosen source recipe.
/// Groups are built once per machine type (definitions never change in a session). Grid stock is summed once per
/// grid and only re-read when the grid's item events move (see DataHub).
/// The lists save in a [merge] section of the machine's own OS screen text (OsText keeps every other key and
/// section as it is). Only a surface that already runs the OS is written to; a block with none keeps them in memory.
/// </summary>
internal static partial class Hooks
{
    internal sealed class RecipeGroup
    {
        public Guid Item;
        public string Name = "?", Category = "";
        /// <summary>Best yield (main output per input) first.</summary>
        public List<ItemRecipeDefinition> Sources = new();
    }

    private static readonly Dictionary<object, List<RecipeGroup>> MergeGroupCache = new();

    private static List<RecipeGroup> GroupsOf(ItemConverterComponent conv)
    {
        var def = (object)conv.Definition;
        if (MergeGroupCache.TryGetValue(def, out var cached)) return cached;
        var groups = new List<RecipeGroup>();
        var byItem = new Dictionary<Guid, RecipeGroup>();
        foreach (var (r, cat) in RecipeDefs(conv))
        {
            RecipeGroup? g = null;
            if (r.Outputs.Length > 0)
            {
                var item = r.Outputs[0].Item;
                if (!byItem.TryGetValue(item.Guid, out g))
                {
                    g = new RecipeGroup { Item = item.Guid, Category = cat };
                    try { g.Name = item.DisplayName.EvaluateText(); } catch { }
                    byItem[item.Guid] = g;
                    groups.Add(g);
                }
            }
            else groups.Add(g = new RecipeGroup { Category = cat });
            g.Sources.Add(r);
        }
        foreach (var g in groups) g.Sources = g.Sources.OrderByDescending(YieldOf).ToList();   // stable: ties keep def order
        MergeGroupCache[def] = groups;
        int merged = groups.Count(g => g.Sources.Count > 1);
        Log.Write($"Recipe merger: {conv.Definition} - {groups.Sum(g => g.Sources.Count)} recipes -> {groups.Count} products ({merged} merged)");
        return groups;
    }

    /// <summary>True when some product of this machine has 2+ source recipes (cached with the groups).</summary>
    private static bool HasMergedRecipes(ItemConverterComponent conv) => GroupsOf(conv).Any(g => g.Sources.Count > 1);

    private static double YieldOf(ItemRecipeDefinition r)
    {
        try
        {
            if (r.Outputs.Length == 0) return 0;
            double inn = 0;
            foreach (var a in r.Inputs) inn += (double)a.Amount;
            return (double)r.Outputs[0].Amount / Math.Max(inn, 1e-6);
        }
        catch { return 0; }
    }

    private static int GroupIndexOf(ItemConverterComponent conv, ItemRecipeDefinition? r)
    {
        if (r == null) return -1;
        var gs = GroupsOf(conv);
        for (int i = 0; i < gs.Count; i++) if (gs[i].Sources.Contains(r)) return i;
        return -1;
    }

    private static RecipeGroup? GroupAt(ItemConverterComponent conv, int index)
    {
        var gs = GroupsOf(conv);
        return index >= 0 && index < gs.Count ? gs[index] : null;
    }

    /// <summary>A source recipe's key: its first input item (Hematite, Iron Concentrate, ...).</summary>
    private static Guid SourceKey(ItemRecipeDefinition r)
    {
        try { foreach (var a in r.Inputs) return a.Item.Guid; } catch { }
        return Guid.Empty;
    }

    private static string SourceName(ItemRecipeDefinition r)
    {
        try { foreach (var a in r.Inputs) return a.Item.DisplayName.EvaluateText(); } catch { }
        return "?";
    }

    /// <summary>The other things a source makes besides the product (slag left out), e.g. "Nickel Ingot".</summary>
    private static string ExtrasOf(ItemRecipeDefinition r)
    {
        var l = new List<string>();
        try
        {
            for (int i = 1; i < r.Outputs.Length; i++)
            {
                string n = r.Outputs[i].Item.DisplayName.EvaluateText();
                if (!n.Contains("slag", StringComparison.OrdinalIgnoreCase)) l.Add(n);
            }
        }
        catch { }   // by-products unreadable: none listed
        return string.Join(", ", l);
    }

    // ---------------------------------------------------------------- stock on the machine's grid

    private static readonly ConditionalWeakTable<HubGrid, StrongBox<(int Ver, long At, Dictionary<Guid, double> T)>> StockCache = new();

    /// <summary>Item totals on the machine's grid (its storage and machines), re-summed only when the grid's item
    /// events move (or every 5 s if the game sends none).</summary>
    private static Dictionary<Guid, double> GridStock(Entity machine)
    {
        if (HubOf(machine) is not { } h)
        {
            var own = new Dictionary<Guid, double>();
            AddStock(own, machine);
            return own;
        }
        var box = StockCache.GetValue(h, _ => new StrongBox<(int, long, Dictionary<Guid, double>)>((-1, 0, new())));
        int ver = h.ItemEvents + h.Count * 7919;
        long now = Environment.TickCount64;
        if (box.Value.Ver == ver && (_itemEventsSeen || now - box.Value.At < 5000)) return box.Value.T;
        var t = new Dictionary<Guid, double>();
        foreach (var e in h.Inventory) AddStock(t, e);
        box.Value = (ver, now, t);
        return t;
    }

    private static void AddStock(Dictionary<Guid, double> t, Entity e)
    {
        try
        {
            foreach (var inv in InventoriesOf(e))
                foreach (var s in inv.Items)
                {
                    if (s.Definition == null) continue;
                    var g = s.Definition.Guid;
                    t[g] = (t.TryGetValue(g, out var c) ? c : 0) + (double)s.Amount;
                }
        }
        catch { }   // a stack being moved: counted next time
    }

    private static bool HasStock(ItemRecipeDefinition r, Dictionary<Guid, double> stock)
    {
        try
        {
            foreach (var a in r.Inputs)
                if ((stock.TryGetValue(a.Item.Guid, out var have) ? have : 0) < (double)a.Amount) return false;
            return true;
        }
        catch { return false; }
    }

    // ---------------------------------------------------------------- choosing a source (priority list)

    /// <summary>The group's sources in this machine's priority order: the player's list first (as saved), then any
    /// source it doesn't name, best yield first. custom = the machine has its own order (else the default).</summary>
    private static List<ItemRecipeDefinition> SourceOrder(Entity machine, RecipeGroup g, out bool custom)
    {
        custom = false;
        if (g.Sources.Count < 2) return g.Sources;
        if (!MergePrefs(machine).TryGetValue(g.Item, out var keys) || keys.Count == 0) return g.Sources;
        custom = true;
        var list = new List<ItemRecipeDefinition>(g.Sources.Count);
        foreach (var k in keys)
            foreach (var r in g.Sources)
                if (SourceKey(r) == k && !list.Contains(r)) list.Add(r);
        foreach (var r in g.Sources) if (!list.Contains(r)) list.Add(r);
        return list;
    }

    /// <summary>The source this machine uses for a group now: the first in its priority order that has stock on the
    /// grid, else the first. custom = the order is the player's (else the default, best yield first).</summary>
    private static ItemRecipeDefinition ChooseSource(Entity machine, RecipeGroup g, out bool custom)
    {
        var order = SourceOrder(machine, g, out custom);
        if (order.Count == 1) return order[0];
        var stock = GridStock(machine);
        foreach (var r in order) if (HasStock(r, stock)) return r;
        return order[0];
    }

    /// <summary>Stores a new order for a group (null = back to the default) and moves an assigned machine making this
    /// product over to the source the new order picks.</summary>
    private static string SetSourceOrder(Entity machine, ItemConverterComponent conv, RecipeGroup g, List<ItemRecipeDefinition>? order)
    {
        var prefs = MergePrefs(machine);
        if (order == null) prefs.Remove(g.Item); else prefs[g.Item] = order.Select(SourceKey).ToList();
        bool saved = SaveMergePrefs(machine, prefs);
        var q = QueueOf(machine);
        if (AssignedOf(q) is { } a && g.Sources.Contains(a.Recipe))
        {
            var pick = ChooseSource(machine, g, out _);
            if (pick != a.Recipe) Rebuild(conv, q.Where(e => e.Times < AssignMinTimes), (pick, AssignTimes));
        }
        string what = order == null ? "default order" : string.Join(" > ", order.Select(SourceName));
        return $"{g.Name}: {what}" + (saved || order == null ? "" : " (not saved - no OS screen on this block)");
    }

    /// <summary>The source chip on a product tile: rotate the order (the 2nd source becomes 1st, the old 1st goes last).
    /// toDefault: back to the default order (best yield first).</summary>
    private static string CycleSource(Entity machine, int index, bool toDefault)
    {
        if (Find<ItemConverterComponent>(machine) is not { } conv) return "Not a production block";
        if (GroupAt(conv, index) is not { } g) return "No such product";
        if (g.Sources.Count < 2) return $"{g.Name} has one source";
        if (toDefault) return SetSourceOrder(machine, conv, g, null);
        var order = SourceOrder(machine, g, out _);
        var next = order.Skip(1).Append(order[0]).ToList();
        return SetSourceOrder(machine, conv, g, next);
    }

    /// <summary>SOURCE PRIORITY widget: move one source to the top of the list (checked first from now on).</summary>
    private static string SourceToTop(Entity machine, RecipeGroup g, Guid key)
    {
        if (Find<ItemConverterComponent>(machine) is not { } conv) return "Not a production block";
        var order = SourceOrder(machine, g, out _);
        var r = order.FirstOrDefault(x => SourceKey(x) == key);
        if (r == null) return "Source not found";
        order = order.Where(x => x != r).Prepend(r).ToList();
        return SetSourceOrder(machine, conv, g, order);
    }

    /// <summary>Assigned machines sitting idle because their source ran out: switch to the first source in their
    /// priority order that has stock. Checked at most every 5 s per machine, from the assignment top-up scan.</summary>
    private static readonly ConditionalWeakTable<Entity, StrongBox<long>> SwapChecked = new();

    private static void SwapStalledSource(Entity machine, ItemConverterComponent conv, List<(ItemRecipeDefinition Recipe, int Times)> q, (ItemRecipeDefinition Recipe, int Times) assigned)
    {
        if (conv.Crafting) return;
        var box = SwapChecked.GetValue(machine, _ => new StrongBox<long>(0));
        long now = Environment.TickCount64;
        if (now - box.Value < 5000) return;
        box.Value = now;
        int gi = GroupIndexOf(conv, assigned.Recipe);
        if (GroupAt(conv, gi) is not { Sources.Count: > 1 } g) return;
        var pick = ChooseSource(machine, g, out _);
        if (pick == assigned.Recipe) return;
        var stock = GridStock(machine);
        if (HasStock(assigned.Recipe, stock) || !HasStock(pick, stock)) return;
        if (Rebuild(conv, q.Where(e => e.Times < AssignMinTimes), (pick, AssignTimes)))
            Log.Write($"Recipe merger: {BlockRow(machine).Name} ran out of {SourceName(assigned.Recipe)} - switched {g.Name} to {SourceName(pick)}");
    }

    // ---------------------------------------------------------------- saving the priority lists

    private const string MergeSection = "merge";
    private static readonly ConditionalWeakTable<Entity, Dictionary<Guid, List<Guid>>> PrefCache = new();

    /// <summary>Saved text: one line per product, "product=source1,source2,..." (an older single source reads as a
    /// list of one).</summary>
    internal static Dictionary<Guid, List<Guid>> ParseMerge(string sec)
    {
        var p = new Dictionary<Guid, List<Guid>>();
        foreach (var line in sec.Split('\n'))
        {
            int eq = line.IndexOf('=');
            if (eq <= 0 || !Guid.TryParse(line[..eq].Trim(), out var item)) continue;
            var list = new List<Guid>();
            foreach (var part in line[(eq + 1)..].Split(',', StringSplitOptions.RemoveEmptyEntries))
                if (Guid.TryParse(part.Trim(), out var src)) list.Add(src);
            if (list.Count > 0) p[item] = list;
        }
        return p;
    }

    internal static string MergeText(Dictionary<Guid, List<Guid>> prefs) =>
        string.Concat(prefs.OrderBy(k => k.Key).Select(k => $"{k.Key:D}={string.Join(",", k.Value.Select(v => v.ToString("D")))}\n"));

    /// <summary>The machine's priority lists (product item -> source items), read once from its OS screen text. A
    /// machine that never saved any uses the default saved for its block type (SCREENS > SAVE AS DEFAULT).</summary>
    private static Dictionary<Guid, List<Guid>> MergePrefs(Entity machine)
    {
        if (PrefCache.TryGetValue(machine, out var p)) return p;
        p = null;
        try
        {
            if (Find<LcdMultiPanelComponent>(machine) is { } lcd)
                for (int i = 0; i < lcd.SurfaceCount; i++)
                {
                    var text = lcd.GetSurfaceState(i).Text;
                    if (text == null || !text.StartsWith(OsText.Header) || !text.Contains("[" + MergeSection + "]")) continue;
                    p = ParseMerge(OsText.Parse(text).Section(MergeSection));
                    break;
                }
        }
        catch (Exception ex) { if (LoggedProd.Add("merge-read")) Log.Write($"Recipe merger: reading saved sources failed: {ex.GetType().Name}: {ex.Message}"); }
        p ??= MachineDefaults.MergeFor(MachineTypeKey(machine)) is { } def ? ParseMerge(def) : new();
        PrefCache.AddOrUpdate(machine, p);
        return p;
    }

    /// <summary>Writes the [merge] section to the machine's own screen: the surface that already holds one, else the
    /// last surface that runs the OS. Every other key and section of that text is kept (OsText round trip); a surface
    /// showing the player's own text, a clock or anything not OS is never touched.</summary>
    private static bool SaveMergePrefs(Entity machine, Dictionary<Guid, List<Guid>> prefs)
    {
        try
        {
            if (Find<LcdMultiPanelComponent>(machine) is not { } lcd) return false;
            int target = -1;
            for (int i = 0; i < lcd.SurfaceCount; i++)
            {
                var s = lcd.GetSurfaceState(i);
                string text = s.Text ?? "";
                bool os = text.StartsWith(OsText.Header) || text == "" && Skins.IsThemed((byte)s.Content);
                if (!os) continue;
                if (text.Contains("[" + MergeSection + "]")) { target = i; break; }
                target = i;
            }
            if (target < 0) return false;
            var state = lcd.GetSurfaceState(target);
            var t = OsText.Parse(state.Text);
            // an empty list is still written (" ") so the machine keeps "default order" instead of the type default
            t.SetSection(MergeSection, prefs.Count == 0 ? "-" : MergeText(prefs));
            state.Text = t.Serialize();
            lcd.SetSurfaceState(target, in state);
            return true;
        }
        catch (Exception ex)
        {
            if (LoggedProd.Add("merge-save")) Log.Write($"Recipe merger: saving sources failed: {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }
}
