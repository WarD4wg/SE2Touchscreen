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
    private static readonly List<(double[] Pos, string Key, Entity Entity)> PanelBlocks = new();
    private static readonly HashSet<string> LoggedPanels = new();

    private static double[] WorldPos(Entity e)
    {
        var p = e.Data.GetWorldTransform().Position;
        return new[] { p.X, p.Y, p.Z };
    }

    // ---- proof 28c: screens are read a few at a time, visible ones often, hidden / far ones rarely ----

    private sealed class ScreenSlot
    {
        public required Entity E;
        public required LcdMultiPanelComponent Lcd;
        public required int Surface;
        public double[] Pos = Array.Empty<double>();
        public string Key = "";
        public PanelState? State;
        public long DueMs;          // next read (server clock)
        public bool Os;
        public bool Paused;
    }

    private static readonly Dictionary<(Entity, int), ScreenSlot> Screens = new();
    private static List<ScreenSlot> _screenOrder = new();
    private static int _screenCursor;
    private static bool _screensDirty;
    private const double StepBudgetMs = 2.0;   // per server tick

    /// <summary>Called from the server scene tick scan (every 500 ms): the list of themed screens (cheap), navigation
    /// clean-up, assignments. The screens themselves are read by ScanStep, spread over the ticks.</summary>
    private static void ScanPanels(Session server, IEnumerable<Entity> lcdEntities)
    {
        PanelBlocks.Clear();
        ScanPlayers(server);
        LcdCounts.Clear();
        HubReport();   // step 1: once a minute, the hub's cost
        _converters = null;
        _allLcds = lcdEntities.ToList();   // proof 24: grid-wide OS settings and SET ALL SCREENS TO OS
        if (Tuning.Current.OsOnEveryScreen) AutoOs();
        var seen = new HashSet<(Entity, int)>();
        var termSeen = new HashSet<Entity>();
        var order = new List<ScreenSlot>();
        foreach (var e in _allLcds)
        {
            var list = TaggedSurfaces(e);
            if (list.Count == 0) continue;
            var pos = WorldPos(e);
            string bkey = BlockKey(e, fresh: true);
            PanelBlocks.Add((pos, bkey, e));
            foreach (var ts in list)
            {
                var k = (e, ts.Surface);
                seen.Add(k);
                bool os = (byte)ts.Lcd.GetSurfaceState(ts.Surface).Content is Skins.Terminal or Skins.Info;
                if (os) termSeen.Add(e);
                if (!Screens.TryGetValue(k, out var slot)) { Screens[k] = slot = new ScreenSlot { E = e, Lcd = ts.Lcd, Surface = ts.Surface }; _screensDirty = true; }
                if (slot.Os != os) { slot.Os = os; slot.DueMs = 0; }
                slot.Pos = pos;
                slot.Key = bkey;
                order.Add(slot);
            }
        }
        foreach (var gone in Screens.Keys.Where(k => !seen.Contains(k)).ToList()) { Screens.Remove(gone); ProdTargets.Remove(gone); _screensDirty = true; }
        _screenOrder = order;
        _paused = order.Count(s => s.Paused);
        foreach (var gone in TermNavs.Keys.Where(k => !seen.Contains(k)).ToList()) CloseNavAt(server, gone);   // screen changed or removed
        foreach (var gone in HostNavs.Keys.Where(k => !termSeen.Contains(k)).ToList()) CloseNav(server, gone, HostNavs);
        TopUpAssignments(server);   // proof 18: assigned machines never run out
    }

    /// <summary>Proof 29: switch every screen that never ran the OS to it (the server setting OsOnEveryScreen). Old text
    /// is kept in [legacy]; the "auto" marker means a screen a player later turns back to text is left alone.</summary>
    private static void AutoOs()
    {
        int n = 0;
        foreach (var e in _allLcds)
        {
            if (VendingLcdOf(e) != null || Find<LcdMultiPanelComponent>(e) is not { } l) continue;
            try
            {
                for (int i = 0; i < l.SurfaceCount; i++)
                {
                    var state = l.GetSurfaceState(i);
                    // the old prototype pages (Themed: Belter / Eros block panel, Themed: Production) move to the OS too,
                    // so a machine's screens get the machine page + widgets (Rikki, 2026-12-09); the time clock stays
                    byte was = (byte)state.Content;
                    if (was is 3 or 4 or Skins.Production)
                    {
                        state.Content = (LcdPanelContent)Skins.Terminal;
                        l.SetSurfaceState(i, in state);
                        Log.Write($"Proof 29: '{BlockRow(e).Name}' screen {i + 1}: old page ({Skins.Label(was)}) -> OS");
                        n++;
                        continue;
                    }
                    if (Skins.IsThemed((byte)state.Content) || (state.Text ?? "").StartsWith(OsText.Header)) continue;
                    var t = OsText.Parse(state.Text);
                    t.Set("auto", "1");
                    state.Content = (LcdPanelContent)Skins.Terminal;
                    state.Text = t.Serialize();
                    l.SetSurfaceState(i, in state);
                    n++;
                }
            }
            catch (Exception ex) { if (LoggedTerm.Add("autoos")) Log.Write($"Proof 29: auto OS failed: {ex.GetType().Name}: {ex.Message}"); }
        }
        if (n > 0) Log.Write($"Proof 29: OS on every screen: switched {n} screen(s)");
    }

    /// <summary>How often a screen is read: the one aimed at / near and in view fast, the rest slowly; -1 = no player
    /// near it at all, so it is not read (it catches up as soon as someone comes within range).</summary>
    private static long RefreshMs(double[] pos)
    {
        long best = -1;
        // the local player: by camera, with view direction
        if (AnyScreen.Camera() is { } cam)
        {
            double dx = pos[0] - cam.Pos[0], dy = pos[1] - cam.Pos[1], dz = pos[2] - cam.Pos[2];
            double d = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            double dot = d < 1e-6 ? 1 : (dx * cam.Fwd[0] + dy * cam.Fwd[1] + dz * cam.Fwd[2]) / d;
            bool inView = dot > 0.5;   // the client's draw cone (AnyScreen.InView)
            best = d < 4 ? 500 : inView && d < ReadRange ? 1000 : d < ReadRange ? 10000 : -1;   // proof 31b
        }
        // other players (multiplayer, or a dedicated server with no camera): by distance only - the server does not
        // know where they look
        foreach (var p in _players)
        {
            double dx = pos[0] - p[0], dy = pos[1] - p[1], dz = pos[2] - p[2];
            double d2 = dx * dx + dy * dy + dz * dz;
            long ms = d2 < 4 * 4 ? 500 : d2 < ReadRange * ReadRange ? 1000 : -1;
            if (ms > 0 && (best < 0 || ms < best)) best = ms;
        }
        if (best < 0 && AnyScreen.Camera() == null && _players.Count == 0) best = 2000;   // nobody known: keep it alive
        return best;
    }

    /// <summary>Other players' positions (every scan): not the local player, whose camera is used instead.</summary>
    private static List<double[]> _players = new();
    /// <summary>Rikki 2026-12-08: past 40 m a screen is unreadable, so it is neither read nor redrawn.</summary>
    private const double ReadRange = 40;
    private static int _paused;
    private static void ScanPlayers(Session server)
    {
        var list = new List<double[]>();
        try
        {
            foreach (var ch in server.GetEntitiesOfType<Keen.Game2.Simulation.WorldObjects.Characters.CharacterComponent>())
            {
                if (_localIdentity is { } me && AnyScreen.Camera() != null && Find<Keen.Game2.Simulation.GameSystems.Ownership.OwnershipComponent>(ch) is { } o && (long)o.Owner == (long)me) continue;
                var p = ch.Data.GetWorldTransform().Position;
                list.Add(new[] { p.X, p.Y, p.Z });
            }
        }
        catch (Exception ex) { if (LoggedTerm.Add("players")) Log.Write($"Screen reads: player list failed: {ex.GetType().Name}: {ex.Message}"); }
        _players = list;
    }

    /// <summary>Every server tick: read the screens that are due, until the time budget is used.</summary>
    private static void ScanStep(Session server)
    {
        if (_screenOrder.Count == 0) { if (_screensDirty) PublishScreens(); return; }
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        long now = ServerClock.ElapsedMilliseconds;
        bool changed = _screensDirty;
        int n = _screenOrder.Count, read = 0;
        for (int step = 0; step < n; step++)
        {
            if (System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds > StepBudgetMs) break;
            var slot = _screenOrder[_screenCursor % n];
            _screenCursor = (_screenCursor + 1) % n;
            if (slot.DueMs > now) continue;
            long every = RefreshMs(slot.Pos);
            if (every < 0) { slot.DueMs = now + 1000; slot.Paused = true; continue; }   // nobody near: look again in 1 s
            slot.Paused = false;
            slot.DueMs = now + every;
            var old = slot.State?.Signature();
            long r0 = System.Diagnostics.Stopwatch.GetTimestamp();
            _termTiming = null;
            slot.State = ReadScreen(server, slot) ?? slot.State;
            double rms = System.Diagnostics.Stopwatch.GetElapsedTime(r0).TotalMilliseconds;
            if (rms > 25 && SlowReadLogs++ < 40)
                Log.Write($"Proof 31b: slow screen read {rms:F0} ms: '{slot.State?.Name}' screen {slot.Surface + 1}, content {(byte)slot.Lcd.GetSurfaceState(slot.Surface).Content}"
                          + (slot.State?.Info is { } inf ? $", widgets {string.Join(",", inf.Tiles.Select(t => t.Kind))}" : "")
                          + (_termTiming != null ? $" - {_termTiming}" : ""));
            read++;
            if (slot.State?.Signature() != old) changed = true;
        }
        if (changed) PublishScreens();
        double ms = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        _scanMsWindow += ms; _scanReads += read;
        if (now >= _nextScanLog)
        {
            Log.Write($"Proof 28c: screens: {n} ({_paused} paused, no player near), read {_scanReads} in the last minute, {_scanMsWindow:F0} ms total; worst tick {_worstScanMs:F1} ms; cost: {CostReport()}");
            _nextScanLog = now + 60000; _scanMsWindow = 0; _scanReads = 0; _worstScanMs = 0;
        }
        _worstScanMs = Math.Max(_worstScanMs, ms);
    }
    private static int SlowReadLogs;
    private static double _scanMsWindow;
    private static int _scanReads;

    private static void PublishScreens()
    {
        _screensDirty = false;
        BlockPanel.Publish(_screenOrder.Where(s => s.State != null).Select(s => (s.Pos, s.Surface, s.Key, s.State!)).ToList());
    }

    /// <summary>A request came from this block: read its screens again right away.</summary>
    private static void ScreensDueNow(Entity e)
    {
        foreach (var s in _screenOrder) if (s.E == e) s.DueMs = 0;
    }

    private static PanelState? ReadScreen(Session server, ScreenSlot slot)
    {
        var e = slot.E;
        Ctx(e, slot.Surface);
        try
        {
            var state = slot.Lcd.GetSurfaceState(slot.Surface);
            byte content = (byte)state.Content;
            if (!Skins.IsThemed(content)) return null;
            ProdTargets.Remove((e, slot.Surface));
            // step 3: a cockpit's other screens show widgets only - read just those (no terminal pages, no apps)
            if (content is Skins.Terminal or Skins.Info && CockpitMain(e, slot.Lcd) is int cm and >= 0 && cm != slot.Surface)
            {
                string style = GridStyle(e, OsText.Parse(state.Text));
                return ReadInfo(server, e, slot.Lcd, slot.Surface) with { Os = new OsInfo("dash", style == "" ? "belter" : style, true, new(), 0, 0, style != "") };
            }
            long c0 = System.Diagnostics.Stopwatch.GetTimestamp();
            var st = content == Skins.Production ? ReadProduction(server, e)
                   : content is Skins.Terminal or Skins.Info ? ReadTerminal(server, e)   // proof 26: Info runs the OS too
                   : ReadPanel(e);
            Cost(content == Skins.Production ? "production page" : content is Skins.Terminal or Skins.Info ? "block terminal" : "block panel", c0);
            if (content is Skins.Terminal or Skins.Info) st = AddOs(server, e, st, slot.Lcd, slot.Surface);   // proof 24: the OS and its apps
            if (content == Skins.Clock) st = st with { Clock = ClockScan(server, e, slot.Lcd, slot.Surface) };
            if (LoggedPanels.Add(st.Name + "#" + slot.Surface))
                Log.Write($"Proof 28: panel for '{st.Name}' screen {slot.Surface + 1}/{slot.Lcd.SurfaceCount} (content {content}): power switch {st.HasPowerSwitch}, {st.Inventories.Count} inventories, queue {(st.Queue != null)}");
            return st;
        }
        catch (Exception ex) { Log.Write($"Proof 3: reading a panel block failed: {ex.GetType().Name}: {ex.Message}"); return null; }
        finally { Ctx(null, 0); }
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
                else { idx[g] = items.Count; items.Add(new PanelItem(g.ToString(), DefName(stack.Definition), (double)stack.Amount)); }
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
                // proof 32: the block by grid + cell (nearest of those), else by position
                Entity? e = null, keyed = null; double best = 0.36, bestK = double.MaxValue;
                foreach (var (p, k, ent) in PanelBlocks)
                {
                    double dx = p[0] - req.Pos[0], dy = p[1] - req.Pos[1], dz = p[2] - req.Pos[2], d = dx * dx + dy * dy + dz * dz;
                    if (req.Key != "" && k == req.Key) { if (d < bestK) { bestK = d; keyed = ent; } }
                    else if (d <= best) { best = d; e = ent; }
                }
                e = keyed ?? e;
                if (e == null) { AnyScreen.SetStatus("Block offline"); continue; }
                Ctx(e, req.Surface);   // proof 28: the screen that sent it
                ScreensDueNow(e);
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
                    case ToggleDoorRequest:
                        ToggleOwnDoor(server, e);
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
