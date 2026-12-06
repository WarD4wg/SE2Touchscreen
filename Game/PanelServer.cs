using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Lcd;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Production.ItemConverters;
using Keen.Game2.Simulation.WorldObjects.Items;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.DCS.Components;
using Keen.VRage.DCS.Scenes;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Systems;
using SE2Core;
using static Keen.Game2.Simulation.WorldObjects.CubeBlocks.Production.ItemConverters.ItemConverterComponent;

namespace SE2Touchscreen.Game;

/// <summary>Proof 3, server side: read every block with a "Themed UI" screen into a PanelState; run panel requests.</summary>
internal static partial class Hooks
{
    private static readonly List<(double[] Pos, Entity Entity)> PanelBlocks = new();
    private static readonly HashSet<string> LoggedPanels = new();

    private static double[] WorldPos(Entity e)
    {
        var p = e.Data.GetWorldTransform().Position;
        return new[] { p.X, p.Y, p.Z };
    }

    /// <summary>Called from the server scene tick scan (every 500 ms).</summary>
    private static void ScanPanels(Session server, IEnumerable<Entity> lcdEntities)
    {
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        PanelBlocks.Clear();
        ProdTargets.Clear();
        GridBlockLists.Clear();
        _converters = null;
        _functionalBlocks = null;
        _inventoryBlocks = null;
        _allLcds = lcdEntities.ToList();   // proof 24: grid-wide OS settings and SET ALL SCREENS TO OS
        var termSeen = new HashSet<Entity>();
        var screenSeen = new HashSet<(Entity, int)>();
        var states = new List<(double[], int, PanelState)>();
        foreach (var e in _allLcds)
        {
            var screens = TaggedSurfaces(e);
            if (screens.Count == 0) continue;
            var pos = WorldPos(e);
            PanelBlocks.Add((pos, e));
            foreach (var ts in screens)   // proof 28: every themed screen of the block, each with its own page
            {
                Ctx(e, ts.Surface);
                try
                {
                    byte content = (byte)ts.Lcd.GetSurfaceState(ts.Surface).Content;
                    var st = content == Skins.Production ? ReadProduction(server, e)
                           : content is Skins.Terminal or Skins.Info ? ReadTerminal(server, e)   // proof 26: Info runs the OS too
                           : ReadPanel(e);
                    if (content is Skins.Terminal or Skins.Info) { termSeen.Add(e); screenSeen.Add((e, ts.Surface)); st = AddOs(server, e, st, ts.Lcd, ts.Surface); }   // proof 24: the OS and its apps
                    if (content == Skins.Clock) st = st with { Clock = ClockScan(server, e, ts.Lcd, ts.Surface) };
                    states.Add((pos, ts.Surface, st));
                    if (LoggedPanels.Add(st.Name + "#" + ts.Surface))
                        Log.Write($"Proof 28: panel for '{st.Name}' screen {ts.Surface + 1}/{ts.Lcd.SurfaceCount} ('{ts.Lcd.GetSurfaceEffectiveDisplayName(ts.Surface)}', content {content}): power switch {st.HasPowerSwitch}, {st.Inventories.Count} inventories, queue {(st.Queue != null)}");
                }
                catch (Exception ex) { Log.Write($"Proof 3: reading a panel block failed: {ex.GetType().Name}: {ex.Message}"); }
                finally { Ctx(null, 0); }
            }
        }
        foreach (var gone in TermNavs.Keys.Where(k => !screenSeen.Contains(k)).ToList()) CloseNavAt(server, gone);   // screen changed or removed
        foreach (var gone in HostNavs.Keys.Where(k => !termSeen.Contains(k)).ToList()) CloseNav(server, gone, HostNavs);
        TopUpAssignments(server);   // proof 18: assigned machines never run out
        BlockPanel.Publish(states);
        double ms = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        if (ms > _worstScanMs * 1.25 || ServerClock.ElapsedMilliseconds >= _nextScanLog)
        {
            _worstScanMs = Math.Max(_worstScanMs, ms);
            _nextScanLog = ServerClock.ElapsedMilliseconds + 60000;
            Log.Write($"Proof 28b: screen scan took {ms:F1} ms for {states.Count} screen(s) on {PanelBlocks.Count} block(s) (worst {_worstScanMs:F1} ms)");
        }
    }
    private static double _worstScanMs;
    private static long _nextScanLog;

    private static PanelState ReadPanel(Entity e)
    {
        var functional = Find<FunctionalBlockComponent>(e);
        var power = Find<PowerableBlockComponent>(e);
        var conv = Find<ItemConverterComponent>(e);

        string name = "BLOCK";
        try { if (functional != null) name = functional.DisplayName.EvaluateText(); } catch { }

        // inventories: the converter's own in/out first, then any others (cargo)
        var invs = new List<PanelInventory>();
        foreach (var c in e.Components)
        {
            if (c is not InventoryComponent inv) continue;
            string label = conv != null && inv == conv.InputInventory ? "INPUT"
                         : conv != null && inv == conv.OutputInventory ? "OUTPUT" : "STORAGE";
            var items = new List<PanelItem>();
            var idx = new Dictionary<Guid, int>();
            foreach (var stack in inv.Items)
            {
                if (stack.Definition == null) continue;
                var g = stack.Definition.Guid;
                if (idx.TryGetValue(g, out int k)) items[k] = items[k] with { Amount = items[k].Amount + (double)stack.Amount };
                else { idx[g] = items.Count; items.Add(new PanelItem(g.ToString(), stack.Definition.DisplayName.EvaluateText(), (double)stack.Amount)); }
            }
            double fill = 0;
            try { fill = (double)inv.GetFillRatio(); } catch { }
            invs.Add(new PanelInventory(label, fill, items));
        }
        invs.Sort((a, b) => Order(a.Label).CompareTo(Order(b.Label)));

        // production queue: the running entry, then the waiting ones
        List<PanelQueueEntry>? queue = null;
        string? activity = null, problem = null;
        if (conv != null)
        {
            queue = new List<PanelQueueEntry>();
            var data = e.Data;
            if (data.TryGet<ConversionQueueItem>(out var cur) && Entry(cur, true) is { } run)
            {
                queue.Add(run);
                string left = data.TryGet<CurrentRecipeData>(out var t) ? $"  {Math.Ceiling(t.TimeLeft.TotalSeconds):F0}s" : "";
                activity = conv.Crafting ? $"PRODUCING {run.Name.ToUpperInvariant()}{left}" : $"WAITING: {run.Name.ToUpperInvariant()}";
            }
            if (data.TryGet<ConversionQueueData>(out var q))
                for (int i = 0; i < q.ConversionQueue.Count; i++)
                    if (Entry(q.ConversionQueue[i], false) is { } w) queue.Add(w);
            if (data.TryGet<RecipeFailureReasonData>(out var f) && f.FailureReason != FailureReasons.None)
                problem = f.FailureReason.ToString().ToUpperInvariant().Replace(", ", " / ")
                    .Replace("MISSINGITEMS", "MISSING ITEMS").Replace("INVENTORYFULL", "OUTPUT FULL").Replace("MISSINGRESOURCE", "NO POWER");
            activity ??= queue.Count == 0 ? "IDLE - QUEUE EMPTY" : null;
        }

        var parts = e.Components.Select(c => c.GetType().Name.Replace("Component", ""))
            .Where(n => n is not ("Lcd" or "")).Distinct().Take(14).ToList();

        return new PanelState(name, power != null, power?.Enabled ?? true, functional?.Working ?? true, functional?.Functional ?? true,
                              activity, problem, invs, queue, parts);

        static int Order(string l) => l switch { "INPUT" => 0, "OUTPUT" => 1, _ => 2 };
    }

    private static PanelQueueEntry? Entry(ConversionQueueItem it, bool running)
    {
        var recipe = it.Recipe.Value;
        if (recipe == null) return null;
        var outItem = recipe.Outputs.Length > 0 ? recipe.Outputs[0].Item : null;
        string name;
        try { name = outItem?.DisplayName.EvaluateText() ?? recipe.Guid.ToString()[..8]; } catch { name = "?"; }
        return new PanelQueueEntry(outItem?.Guid.ToString() ?? "", name, it.Times, running);
    }

    private static void HandlePanelRequests(Session server)
    {
        while (BlockPanel.Requests.TryDequeue(out var req))
        {
            try
            {
                Entity? e = null; double best = 0.36;
                foreach (var (p, ent) in PanelBlocks)
                {
                    double dx = p[0] - req.Pos[0], dy = p[1] - req.Pos[1], dz = p[2] - req.Pos[2], d = dx * dx + dy * dy + dz * dz;
                    if (d <= best) { best = d; e = ent; }
                }
                if (e == null) { AnyScreen.SetStatus("Block offline"); continue; }
                Ctx(e, req.Surface);   // proof 28: the screen that sent it
                // a production screen acts on the machine it shows, not on the LCD block
                if (req is not (TermRequest or InfoRequest) && ProdTargets.TryGetValue((e, req.Surface), out var machine)) e = machine;   // terminal requests keep the LCD (its navigation)
                switch (req)
                {
                    case TogglePowerRequest:
                        if (Find<PowerableBlockComponent>(e) is { } pw)
                        {
                            pw.Enabled = !pw.Enabled;
                            AnyScreen.SetStatus(pw.Enabled ? "Switched ON" : "Switched OFF");
                            Log.Write($"Proof 3: power {(pw.Enabled ? "on" : "off")} via panel.");
                        }
                        break;
                    case ClockRequest c:
                        HandleClock(server, e, c.Action);
                        break;
                    case TermRequest t:
                        HandleTerm(server, e, t.Action);
                        break;
                    case InfoRequest ir:
                        HandleInfo(server, e, ir.Action);
                        break;
                    case ClearQueueRequest:
                        if (Find<ItemConverterComponent>(e) is { } cq)
                        {
                            int n = 0;
                            while (n < 200 && cq.DequeueRecipe(0)) n++;
                            if (cq.DequeueCurrentRecipe()) n++;
                            AnyScreen.SetStatus(n > 0 ? $"Cleared {n} job(s)" : "Queue already empty");
                        }
                        break;
                    case DequeueRequest d:
                        if (Find<ItemConverterComponent>(e) is { } cv)
                        {
                            // queue index on screen counts the running entry first
                            bool hasRun = e.Data.TryGet<ConversionQueueItem>(out _);
                            bool ok = d.Running ? cv.DequeueCurrentRecipe() : cv.DequeueRecipe(d.Index - (hasRun ? 1 : 0));
                            if (!ok) AnyScreen.SetStatus("Queue changed - try again");
                        }
                        break;
                }
            }
            catch (Exception ex) { AnyScreen.SetStatus("Panel error - see log"); Log.Write($"Proof 3: {req.GetType().Name} failed: {ex}"); }
            finally { Ctx(null, 0); }
            _nextScanMs = 0;   // republish right away
        }
    }
}
