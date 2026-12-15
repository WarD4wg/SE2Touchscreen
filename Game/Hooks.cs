using Keen.Game2.Client.WorldObjects.Character;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Keen.Game2.Client.GameSystems.Interaction;
using Keen.Game2.Client.GameSystems.PlayerControl;
using Keen.Game2.Client.WorldObjects.CubeBlocks.Render.Lcd;
using Keen.Game2.Simulation.GameSystems.Economy;
using Keen.Game2.Simulation.GameSystems.EntityDetection;
using Keen.Game2.Simulation.GameSystems.Ownership;
using Keen.Game2.Simulation.GameSystems.Player;
using Keen.Game2.Simulation.WorldObjects.Characters;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Lcd;
using Keen.Game2.Simulation.WorldObjects.Items;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.Core.Input;
using Keen.VRage.Input;
using Keen.VRage.DCS.Components;
using Keen.VRage.DCS.Scenes;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Library.Utils;
using Keen.VRage.Render.Contracts;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Production.ItemConverters;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.ResourceDistribution.Conveyors;
using SE2Core;

namespace SE2Touchscreen.Game;

/// <summary>
/// Vending touchscreen (iteration 3): the Expanse RP vending machine's LCD shows the items in its inventory
/// as an Eros-Automat style grid (pages of 12). Aim + F selects, F on BUY charges the player's credits, moves
/// one item into their character inventory and adds the price to the machine's takings. SERVICE (owner only)
/// opens a PIN keypad; service mode sets per-item prices, withdraws takings and changes the PIN. Each machine
/// keeps its id, prices, PIN hash and takings in its LCD surface text, which the game saves with the world.
/// The machine is stocked through its use box on the lower front panel. Single player.
/// </summary>
[FeatureDeclarations]
internal static partial class Hooks
{
    /// <summary>LcdMultiPanelDefinition of the vending machine (Expanse RP, eo_vending.py lcd).</summary>
    private static readonly Guid VendingLcd = new("60749e9a-56a3-575b-9c10-668784b3453e");

    public static Feature Server = null!, Aim = null!, Draw = null!, Press = null!;

    private static FieldInfo? _surfaces, _rendererContracts;
    private static MethodBase? _rebuild;

    public static void Declare()
    {
        // Server: switch the screen on, publish stock + balance, handle buy requests.
        Server = Feature.Define("Vending server", f =>
        {
            f.Postfix(typeof(Scene), "Tick", typeof(Hooks), nameof(SceneTickPostfix));
        });

        Aim = Feature.Define("Touchscreen aim", f =>
        {
            f.Postfix(typeof(InteractorEntityComponent), "ProcessDummies", typeof(Hooks), nameof(ProcessDummiesPostfix));
        });

        Draw = Feature.Define("Touchscreen draw", f =>
        {
            f.Prefix(typeof(LcdPanelSurfaceRenderComponent), "RebuildSurfaceContent", typeof(Hooks), nameof(RebuildPrefix));
            f.Postfix(typeof(LcdPanelSurfaceRenderComponent), "RebuildSurfaceContent", typeof(Hooks), nameof(RebuildPostfix));
            f.Postfix(typeof(LcdContentRendererSessionComponent), "Render", typeof(Hooks), nameof(RenderPostfix));
            f.Postfix(typeof(LcdPanelSurfaceRenderComponent), "TickFsrMask", typeof(Hooks), nameof(TickPostfix));
            f.Prefix(typeof(LcdPanelSurfaceRenderComponent), "ApplySurfaceDesiredState", typeof(Hooks), nameof(ApplySurfaceStatePrefix));
            _surfaces = f.NeedField(typeof(LcdPanelSurfaceRenderComponent), "_surfaces");
            _rebuild = f.NeedMethod(typeof(LcdPanelSurfaceRenderComponent), "RebuildSurfaceContent");
            _rendererContracts = f.NeedField(typeof(LcdContentRendererSessionComponent), "_renderContracts");
        }, Aim);

        Press = Feature.Define("Touchscreen press", f =>
        {
            f.Prefix(typeof(UseTerminalAction), "InteractPrimaryStart", typeof(Hooks), nameof(InteractPrimaryPrefix));
        }, Aim);

        // proof 33: seated in a cockpit the character's interaction ray is switched off - aim from the camera instead
        Feature.Define("Touchscreen seated aim", f =>
        {
            f.Postfix(typeof(Keen.VRage.Game.Client.Effects.Components.ParticleEffectsSessionComponent), "UpdateCameraPosition",
                      typeof(Hooks), nameof(CameraUpdatePostfix));
        }, Aim);

        DeclareDeadBlockGuard();   // proof 30b
        DeclareAssignNoRequests();
        DeclareMagPlateJoins();   // card 6
        DeclareThemedOption();
        DeclareSkinArt();
    }

    /// <summary>Engine thread, 1 Hz (called by the plugin's pump).</summary>
    public static void Tick() => Server.Run(() =>
    {
        Tuning.Reload();
        var players = Sessions.Client?.SessionComponents.TryGet<ClientPlayersSessionComponent>();
        _localIdentity = players?.LocalPlayerIdentity;   // null out of world, so a stale id is never used
        ScreenRequests.LocalPlayer = _localIdentity is { } li ? (long)li : 0;   // card 5: presses name this player
    });

    // The local player's identity (read on the client, used by the server code in single player).
    private static IdentityId? _localIdentity;

    // ---- card 5: the press being handled - who pressed, on which screen ----
    private static ScreenRequest? _req;
    /// <summary>The game identity of a request's player. Only the local player is known until multiplayer has a
    /// network link; anyone else is refused.</summary>
    private static IdentityId? IdentityOf(long who) => _localIdentity is { } me && (long)me == who ? me : null;
    /// <summary>Whose permissions count: the player who pressed; outside a press (screen reads), the local player.</summary>
    private static IdentityId? Presser() => _req is { } r ? IdentityOf(r.Who) : _localIdentity;
    /// <summary>Answer the player who pressed, on the screen they pressed.</summary>
    private static void Answer(string text) { if (_req is { } r) ScreenRequests.Answer(r.Screen, r.Who, text); }

    // ------------------------------------------------------------------ machine identity

    private static readonly ConditionalWeakTable<Entity, StrongBox<LcdMultiPanelComponent?>> VendingCache = new();

    private static LcdMultiPanelComponent? VendingLcdOf(Entity? e)
    {
        if (e == null) return null;
        if (VendingCache.TryGetValue(e, out var cached)) return cached.Value;
        LcdMultiPanelComponent? found = null;
        foreach (var c in e.Components)
            if (c is LcdMultiPanelComponent lcd && lcd.Definition.Guid == VendingLcd) { found = lcd; break; }
        VendingCache.AddOrUpdate(e, new StrongBox<LcdMultiPanelComponent?>(found));
        return found;
    }

    // Machine key: the id saved in the machine's LCD text (survives moving grids, same on client and server),
    // or its world position until the server has given it an id.
    private static readonly ConditionalWeakTable<Entity, string> IdCache = new();

    private static string KeyOf(Entity e)
    {
        if (IdCache.TryGetValue(e, out var id)) return id;
        string? found = null;
        try { if (VendingLcdOf(e) is { } lcd) found = MachineData.IdOf(lcd.GetSurfaceState(0).Text); } catch { }
        if (found != null) { IdCache.AddOrUpdate(e, found); return found; }
        return PosKey(e);
    }

    private static string PosKey(Entity e)
    {
        var p = e.Data.GetWorldTransform().Position;
        return $"{p.X:F1},{p.Y:F1},{p.Z:F1}";
    }

    private static T? Find<T>(Entity e) where T : class
    {
        foreach (var c in e.Components) if (c is T t) return t;
        return null;
    }

    // ------------------------------------------------------------------ server

    private sealed record ServerMachine(Entity Entity, LcdMultiPanelComponent Lcd, MachineData Data);

    private static readonly Stopwatch ServerClock = Stopwatch.StartNew();
    private static long _nextScanMs;
    private static readonly Dictionary<string, ServerMachine> ServerMachines = new();
    private static bool _loggedCharInv, _loggedBuyerFallback;

    private static void SceneTickPostfix(Scene __instance)
    {
        var server = Sessions.Server;
        if (server == null || __instance != server.Scene) return;

        bool scan = ServerClock.ElapsedMilliseconds >= _nextScanMs;
        try { PurgeDeadNavs(server); } catch (Exception ex) { Log.Write($"Proof 30b: purge failed: {ex.Message}"); }
        try { ScanStep(server); } catch (Exception ex) { Log.Write($"Proof 28c: screen step failed: {ex}"); }   // proof 28c: screens a few per tick
        if (!scan && ScreenRequests.Queue.IsEmpty) return;

        if (scan)
        {
            _nextScanMs = ServerClock.ElapsedMilliseconds + 500;
            ServerMachines.Clear();
            double? balance = BalanceOf(server);
            foreach (var entity in server.GetEntitiesOfType<LcdMultiPanelComponent>())
            {
                var lcd = VendingLcdOf(entity);
                if (lcd == null) continue;
                string pos = PosKey(entity);
                try
                {
                    var state = lcd.GetSurfaceState(0);
                    if (MachineData.Parse(state.Text) is not { } data)
                    {
                        // an unreadable record stays as it is (offline) so its PIN and prices are not saved over
                        if (LoggedRes.Add("vend-bad:" + state.Text.GetHashCode())) Log.Write($"Vending machine at {pos}: saved settings unreadable - left offline, text kept.");
                        continue;
                    }
                    bool dirty = false;
                    if (state.Content == LcdPanelContent.None) { state.Content = LcdPanelContent.TextAndImage; dirty = true; }
                    if (data.Id == "") { data.Id = "m" + Guid.NewGuid().ToString("N")[..10]; dirty = true; }
                    if (data.Seal != data.SealWith(VendingSecret))
                    {
                        if (data.Takings > 0) Log.Write($"Vending machine {data.Id}: takings {data.Takings} not sealed by this server - not paid out, reset to 0.");
                        data.Takings = 0;
                        dirty = true;
                    }
                    if (dirty)
                    {
                        data.Seal = data.SealWith(VendingSecret);
                        state.Text = data.Serialize();
                        lcd.SetSurfaceState(0, in state);
                        Log.Write($"Vending machine at {pos} set up: id {data.Id}.");
                    }
                    var m = new ServerMachine(entity, lcd, data);
                    ServerMachines[data.Id] = m;
                    ServerMachines[pos] = m;   // until the client sees the id
                    var stock = new Stock(ReadStock(entity, data), balance, CanAdmin(entity), data.PinHash != null, data.Takings);
                    Menu.PublishStock(data.Id, stock);
                    Menu.PublishStock(pos, stock);
                }
                catch (Exception ex) { Log.Write($"Machine {pos} scan failed: {ex.GetType().Name}: {ex.Message}"); }
            }
            Menu.PruneStock(ServerMachines.Keys);
            ScanPanels(server, server.GetEntitiesOfType<LcdMultiPanelComponent>());   // proof 3
        }

        HandleRequests(server);
    }

    /// <summary>Card 5: every press from every screen (touchscreens and vending), in the order sent. While one is
    /// handled, permission checks use its player (<see cref="Presser"/>) and <see cref="Answer"/> replies to it.</summary>
    private static void HandleRequests(Session server)
    {
        while (ScreenRequests.Queue.TryDequeue(out var req))
        {
            _req = req;
            try
            {
                if (req is Request v) HandleVending(server, v);
                else if (req is PanelRequest p) HandlePanel(server, p);
            }
            finally { _req = null; }
            _nextScanMs = 0;   // republish screens, stock, balance and takings right away
        }
    }

    private static void HandleVending(Session server, Request req)
    {
        try
        {
            if (!ServerMachines.TryGetValue(req.MachineKey, out var m)) { Menu.Result(req, "Machine offline"); return; }
            switch (req)
            {
                case BuyRequest b: Menu.Result(req, HandleBuy(server, m, b)); break;
                case PinRequest p: HandlePin(m, p); break;
                case PriceRequest p: HandlePrice(m, p); break;
                case WithdrawRequest w: HandleWithdraw(server, m, w); break;
            }
        }
        catch (Exception ex) { Menu.Result(req, "Vending error - see log"); Log.Write($"{req.GetType().Name} failed: {ex}"); }
    }

    private static void Save(ServerMachine m)
    {
        var state = m.Lcd.GetSurfaceState(0);
        m.Data.Seal = m.Data.SealWith(VendingSecret);
        state.Text = m.Data.Serialize();
        m.Lcd.SetSurfaceState(0, in state);
    }

    /// <summary>The server's own secret for sealing vending takings: made once and kept in the server's Touchscreen
    /// folder, which players cannot read or edit. A world moved to another server loses its unpaid takings.</summary>
    private static string VendingSecret => _vendingSecret ??= LoadOrMakeSecret();
    private static string? _vendingSecret;

    private static string LoadOrMakeSecret()
    {
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SpaceEngineers2", "Touchscreen", "vending-secret.txt");
        try
        {
            if (File.Exists(path) && File.ReadAllText(path).Trim() is { Length: >= 32 } s) return s;
            string made = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, made);
            return made;
        }
        catch (Exception ex)
        {
            // no folder to keep it in: a secret for this session only (takings left unpaid at exit are not paid later)
            Log.Write($"Vending: secret file unavailable ({ex.Message}) - takings sealed for this session only.");
            return Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        }
    }

    /// <summary>The owner (or anyone, if the block has no owner) may open service mode; card 5: the player who pressed.</summary>
    private static bool CanAdmin(Entity machine)
    {
        var own = Find<OwnershipComponent>(machine);
        if (own == null || (long)own.Owner == 0) return true;
        return Presser() is { } me && (long)own.Owner == (long)me;
    }

    private static int PriceOf(MachineData data, ItemDefinition def, string name) =>
        data.Prices.TryGetValue(def.Guid.ToString(), out var p) ? p : Math.Max(0, Tuning.Current.PriceOf(name));

    private static readonly Dictionary<string, int> LoggedLinks = new();

    /// <summary>
    /// Proof 4: where the machine sells from - its own locker first, then every STORAGE inventory reachable through
    /// its conveyor ports (cargo containers, lockers). Machines, reactors and characters are left out: a powered
    /// block or an item converter is not a shop shelf.
    /// </summary>
    private static List<InventoryComponent> StockInventories(Entity machine)
    {
        var list = new List<InventoryComponent>();
        var own = Find<InventoryComponent>(machine);
        if (own == null) return list;
        list.Add(own);
        try
        {
            foreach (var inv in ConveyorSystemComponent.IterateReachableInventories(own, null, followEdgeDirection: false))
            {
                if (inv == null || list.Contains(inv)) continue;
                var owner = inv.Entity;
                if (owner == null || owner == machine) continue;
                if (Find<CubeBlockComponent>(owner) == null) continue;                 // characters, loose items
                if (Find<ItemConverterComponent>(owner) != null || Find<PowerableBlockComponent>(owner) != null) continue;
                list.Add(inv);
            }
        }
        catch (Exception ex) { if (LoggedLinks.TryAdd("err", 0)) Log.Write($"Proof 4: conveyor walk failed: {ex.GetType().Name}: {ex.Message}"); }
        string pos = PosKey(machine);
        if (!LoggedLinks.TryGetValue(pos, out int n) || n != list.Count - 1)
        {
            LoggedLinks[pos] = list.Count - 1;
            Log.Write($"Proof 4: vending machine at {pos} sells from its locker + {list.Count - 1} linked container(s).");
        }
        return list;
    }

    private static IEnumerable<(ItemDefinition Def, double Count)> Contents(Entity machine)
    {
        var order = new List<ItemDefinition>();
        var counts = new Dictionary<ItemDefinition, double>();
        foreach (var inv in StockInventories(machine))
            foreach (var stack in inv.Items)
            {
                if (stack.Definition == null) continue;
                if (!counts.ContainsKey(stack.Definition)) { order.Add(stack.Definition); counts[stack.Definition] = 0; }
                counts[stack.Definition] += (double)stack.Amount;
            }
        foreach (var def in order) yield return (def, counts[def]);
    }

    private static List<StockItem> ReadStock(Entity machine, MachineData data)
    {
        var list = new List<StockItem>();
        foreach (var (def, count) in Contents(machine).Take(Menu.Slots * 10))
        {
            string name = def.DisplayName.EvaluateText();
            list.Add(new StockItem(def.Guid.ToString(), name, (int)Math.Floor(count), PriceOf(data, def, name)));
        }
        return list;
    }

    private static PlayerCreditsData? CreditsOf(Session server)
    {
        if (Presser() is not { } id) return null;   // card 5: the buyer / the player clocking out
        return server.SessionComponents.Components.OfType<IPerPlayerData>().FirstOrDefault()?.GetPerPlayerData<PlayerCreditsData>(id);
    }

    private static double? BalanceOf(Session server)
    {
        var c = CreditsOf(server);
        return c == null ? null : (double)c.Credits;
    }

    private static string HandleBuy(Session server, ServerMachine m, BuyRequest req)
    {
        // the first inventory (own locker, then linked containers) that holds the item
        InventoryComponent? inv = null;
        ItemDefinition? def = null;
        foreach (var candidate in StockInventories(m.Entity))
        {
            foreach (var s in candidate.Items)
                if (s.Definition != null && s.Definition.Guid.ToString() == req.ItemId && (double)s.Amount >= 1) { def = s.Definition; break; }
            if (def != null) { inv = candidate; break; }
        }
        if (inv == null || def == null) return $"{req.ItemName} is sold out";

        int price = PriceOf(m.Data, def, req.ItemName);   // the machine's current price, not what the screen showed
        var credits = CreditsOf(server);
        if (credits == null) return "Payment system offline (no player identity)";
        if ((double)credits.Credits < price) return $"Not enough credits ({(double)credits.Credits:F0} / {price})";

        var charInv = BuyerInventory(server, m.Entity);
        if (charInv == null) return "Can't find your inventory";

        var moved = inv.TransferByDef(charInv, def, null, (FixedPoint)1, false);
        if ((double)moved <= 0) return "Your inventory is full";
        credits.ModifyCredits(-price);
        m.Data.Takings += price;
        Save(m);
        Log.Write($"Sold 1 {req.ItemName} for {price} at {m.Data.Id}; balance now {(double)credits.Credits:F0}, takings {m.Data.Takings}.");
        return $"Enjoy your {req.ItemName}!  -{price} cr";
    }

    private static void HandlePin(ServerMachine m, PinRequest p)
    {
        if (!CanAdmin(m.Entity)) { Menu.Result(p, "Service: owner only", Mode.Shop); return; }
        if (p.SetNew)
        {
            m.Data.PinHash = m.Data.Hash(p.Pin);
            Save(m);
            Log.Write($"Machine {m.Data.Id}: new PIN set.");
            Menu.Result(p, "PIN saved - service mode", Mode.Admin);
        }
        else if (m.Data.PinHash != null && m.Data.Hash(p.Pin) == m.Data.PinHash)
            Menu.Result(p, "Service mode", Mode.Admin);
        else
            Menu.Result(p, "Wrong PIN", Mode.Shop);
    }

    private static void HandlePrice(ServerMachine m, PriceRequest p)
    {
        if (!CanAdmin(m.Entity)) { Menu.Result(p, "Service: owner only", Mode.Shop); return; }
        foreach (var (def, _) in Contents(m.Entity))
        {
            if (def.Guid.ToString() != p.ItemId) continue;
            string name = def.DisplayName.EvaluateText();
            int now = Math.Clamp(PriceOf(m.Data, def, name) + p.Delta, 0, 1_000_000);
            m.Data.Prices[p.ItemId] = now;
            Save(m);
            Menu.Result(p, $"{name}: {now} cr");
            return;
        }
        Menu.Result(p, "Item no longer stocked");
    }

    private static void HandleWithdraw(Session server, ServerMachine m, WithdrawRequest w)
    {
        if (!CanAdmin(m.Entity)) { Menu.Result(w, "Service: owner only", Mode.Shop); return; }
        var credits = CreditsOf(server);
        if (credits == null) { Menu.Result(w, "Payment system offline"); return; }
        int n = m.Data.Takings;
        if (n <= 0) { Menu.Result(w, "No takings to withdraw"); return; }
        m.Data.Takings = 0;
        Save(m);
        credits.ModifyCredits(n);
        Log.Write($"Machine {m.Data.Id}: owner withdrew {n} cr.");
        Menu.Result(w, $"Withdrew {n} cr");
    }

    /// <summary>The buyer's character near the machine (by ownership), else the nearest character.</summary>
    private static InventoryComponent? BuyerInventory(Session server, Entity machine)
    {
        var at = machine.Data.GetWorldTransform().Position;
        Entity? mine = null, nearest = null; double bestD = 8 * 8;
        foreach (var ch in server.GetEntitiesOfType<CharacterComponent>())
        {
            double d = (ch.Data.GetWorldTransform().Position - at).LengthSquared();
            if (d > 8 * 8) continue;
            if (Presser() is { } me && Find<OwnershipComponent>(ch) is { } o && (long)o.Owner == (long)me) mine = ch;
            if (d < bestD) { bestD = d; nearest = ch; }
        }
        var buyer = mine ?? nearest;
        if (buyer == null) { Log.Write("Buy: no character within 8 m of the machine."); return null; }
        if (mine == null && !_loggedBuyerFallback) { _loggedBuyerFallback = true; Log.Write("Buy: no character owned by the local player - using the nearest one."); }
        var invs = buyer.Components.OfType<InventoryComponent>().ToList();
        if (!_loggedCharInv) { _loggedCharInv = true; Log.Write($"Buyer character has {invs.Count} inventory component(s); using the first. Matched by ownership: {mine != null}."); }
        return invs.FirstOrDefault();
    }

    // ------------------------------------------------------------------ client: aim

    private static bool _loggedAim;

    private static long _lastDetectMs, _seatCheckMs;
    private static bool _seated;

    /// <summary>Proof 33: every frame, after the camera moved. While the player sits in a seat (no character in
    /// control, so the game runs no interaction ray) aim at screens along the camera, the way the ray would.</summary>
    private static long _camPostfixCalls, _lastSeatDiagMs;
    private static void CameraUpdatePostfix()
    {
        if (_camPostfixCalls++ == 0) Log.Write("Proof 33b: camera update hook is running");
        SeatTick();
    }

    // 33b: also driven from the screens' own frame tick, in case the camera hook does not run while seated
    private static readonly Stopwatch SeatClock = Stopwatch.StartNew();
    private static long _seatTickMs = -100;
    private static int _seatBusy;
    private static void SeatTick()
    {
        long ms = SeatClock.ElapsedMilliseconds;
        if (ms - Interlocked.Read(ref _seatTickMs) < 15) return;
        if (Interlocked.Exchange(ref _seatBusy, 1) == 1) return;
        try { _seatTickMs = ms; SeatAim(); }
        catch (Exception ex) { if (LoggedRes.Add("seaterr")) Log.Write($"Proof 33b: seated aim error {ex.GetType().Name}: {ex.Message}"); }
        finally { _seatBusy = 0; }
    }

    private static void SeatAim()
    {
        long now = Environment.TickCount64;
        if (DiagAim && now - _lastSeatDiagMs > 5000)
        {
            _lastSeatDiagMs = now;
            bool ctl = Sessions.Client != null && AnyCharacterControlled();
            Log.Write($"Proof 33b: seat check - last interaction ray {now - _lastDetectMs} ms ago, a character is controlled={ctl}, camera={(CameraTransform() != null)}, frames={_camPostfixCalls}");
        }
        if (now - _lastDetectMs < 300) return;               // on foot: the real interaction ray is running
        if (now - _seatCheckMs > 250)
        {
            _seatCheckMs = now;
            bool was = _seated;
            _seated = Sessions.Client != null;   // 33b: a seated character may still count as controlled - the silent ray is the sign
            _diagSeated = _seated;
            if (_seated != was) Log.Write($"Proof 33: {(_seated ? "seated - screens aimed along the camera" : "not seated")}");
        }
        if (!_seated || CameraTransform() is not { } cam) return;
        var fake = new DetectionBatch { DetectionOrigin = cam, Entities = Array.Empty<Entity>(), Positions = Array.Empty<Vector3D>() };
        Aiming(fake);
    }

    private static bool AnyCharacterControlled()
    {
        foreach (var e in Sessions.Client!.GetEntitiesOfType<ToolsControlComponent>())
            if (Find<ToolsControlComponent>(e) is { } tc && Bind.ReadAs<IControllable>(tc, "_controllable")?.Controller != null) return true;
        return false;
    }

    private static void ProcessDummiesPostfix(DetectionBatch detections)
    {
        _lastDetectMs = Environment.TickCount64;
        Aiming(detections);
    }

    private static void Aiming(DetectionBatch detections)
    {
        var any = AimAny(detections);   // proof 2: tagged screens on any block
        PollWheel(any);                 // proof 10: wheel scrolls the aimed screen
        PollTyping(any);                // proof 16: keyboard typing into a screen
        var t = Tuning.Current;
        Entity? machine = null;
        if (detections.Dummies != null)
            foreach (var d in detections.Dummies)
                if (VendingLcdOf(d.Entity) != null) { machine = d.Entity; break; }
        if (machine == null && detections.Entities != null)
            foreach (var e in detections.Entities)
                if (VendingLcdOf(e) != null) { machine = e; break; }
        if (machine == null) { Menu.SetAim(null, -1, -1); PollPress(null, false, any); return; }

        WorldTransform block = machine.Data.GetWorldTransform();
        var inv = Quaternion.Inverse(block.Orientation);
        Vector3D o = Vector3D.Transform(detections.DetectionOrigin.Position - block.Position, inv);
        Vector3 d3 = Vector3.Transform(detections.DetectionOrigin.Orientation.GetForward(), inv);
        float px = -1, py = -1;
        if (Math.Abs(d3.Z) > 1e-4)
        {
            double k = (t.Z - o.Z) / d3.Z;
            if (k > 0 && k < t.MaxDistance)
            {
                double x = o.X + d3.X * k, y = o.Y + d3.Y * k;
                double u = (t.X1 - x) / (t.X1 - t.X0);
                double v = (y - t.Y0) / (t.Y1 - t.Y0);
                if (t.FlipU) u = 1 - u;
                if (t.FlipV) v = 1 - v;
                if (u >= 0 && u <= 1 && v >= 0 && v <= 1) { px = (float)(u * Menu.W); py = (float)((1 - v) * Menu.H); }
            }
        }
        if (!_loggedAim) { _loggedAim = true; Log.Write($"First aim at a vending machine: screen px ({px:F0},{py:F0})"); }
        string key = KeyOf(machine);
        Menu.SetAim(key, px, py);
        PollPress(key, px >= 0, any);
    }

    // The screen has no use box (it moved to the refill panel below), so the game's own use action never fires
    // there: read the press key straight from the keyboard while aiming at the screen. Rebind in keys.json ("press").
    private static readonly DigitalInput PressKey = PluginKeys.Get("press", "Keyboard::F");
    private static readonly DigitalInput ClickKey = PluginKeys.Get("click", "Mouse::Left");   // themed screens: left click presses too
    private static readonly DigitalInput AltClickKey = PluginKeys.Get("alt-click", "Mouse::Right");   // proof 21: back / remove
    private static readonly DigitalInput TenKey = PluginKeys.Get("times-10", "Keyboard::Control");
    private static readonly DigitalInput HundredKey = PluginKeys.Get("times-100", "Keyboard::Shift");
    private static bool _pressWasDown, _clickWasDown, _altWasDown;

    /// <summary>SE1-style amounts: Ctrl x10, Shift x100, both x1000.</summary>
    private static int PressAmount()
    {
        bool ten = false, hundred = false;
        try
        {
            var kb = Singleton<InputDeviceManager>.Instance.Keyboard;
            ten = kb?.GetDigitalState(TenKey) ?? false;
            hundred = kb?.GetDigitalState(HundredKey) ?? false;
        }
        catch { }
        return ten && hundred ? 1000 : hundred ? 100 : ten ? 10 : 1;
    }

    private static void PollPress(string? key, bool onScreen, (string? Key, bool On) any)
    {
        bool down;
        try { down = Singleton<InputDeviceManager>.Instance.Keyboard?.GetDigitalState(PressKey) ?? false; }
        catch { down = false; }
        // F or a click presses what is under the pointer: a vending machine's button, else a touchscreen's
        void Press()
        {
            if (key != null && onScreen) Menu.TryPress(key);
            else if (any.Key != null && any.On) AnyScreen.Press(any.Key, PressAmount());
        }
        if (down && !_pressWasDown && AnyScreen.TypingKey == null) Press();   // F is a letter while typing
        _pressWasDown = down;

        bool click;
        try { click = Singleton<InputDeviceManager>.Instance.Mouse?.GetDigitalState(ClickKey) ?? false; }
        catch { click = false; }
        if (click && !_clickWasDown) Press();
        _clickWasDown = click;

        bool alt;
        try { alt = Singleton<InputDeviceManager>.Instance.Mouse?.GetDigitalState(AltClickKey) ?? false; }
        catch { alt = false; }
        if (alt && !_altWasDown && any.Key != null && any.On) AnyScreen.PressAlt(any.Key, PressAmount());
        _altWasDown = alt;
    }

    // ------------------------------------------------------------------ client: press

    private static bool InteractPrimaryPrefix(UseTerminalAction __instance)
    {
        var e = __instance.Entity;
        if (TaggedSurfaces(e) is { Count: > 0 } all) return !all.Any(ts => AnyScreen.OnScreen(ScreenKey(e, ts.Surface)));
        if (VendingLcdOf(e) == null) return true;
        return !Menu.OnScreen(KeyOf(e));   // on the screen the keyboard poll above handles the press: skip the game's action
    }

    // ------------------------------------------------------------------ client: draw

    [ThreadStatic] private static Entity? _rendering;
    private static readonly ConditionalWeakTable<LcdPanelSurfaceRenderComponent, StrongBox<int>> DrawnVersion = new();
    private static bool _loggedDraw;

    private static void RebuildPrefix(LcdPanelSurfaceRenderComponent __instance) => _rendering = __instance.Entity;

    /// <summary>Proof 16: a terminal screen whose block is switched OFF keeps drawing (its standby page with POWER UP)
    /// instead of going black. A block that is on but has no power still goes dark.</summary>
    private static void ApplySurfaceStatePrefix(LcdPanelSurfaceRenderComponent __instance, int surfaceIndex, ref bool isWorking)
    {
        if (isWorking) return;
        try
        {
            if (TaggedSurfaceAt(__instance.Entity, surfaceIndex) is { } ts
                && (byte)ts.Lcd.GetSurfaceState(surfaceIndex).Content == Skins.Terminal
                && Find<PowerableBlockComponent>(__instance.Entity) is { Enabled: false })
                isWorking = true;
        }
        catch { }
    }
    private static void RebuildPostfix() => _rendering = null;

    private static void TickPostfix(LcdPanelSurfaceRenderComponent __instance)
    {
        SeatTick();
        if (VendingLcdOf(__instance.Entity) == null) { TickAny(__instance); return; }
        var drawn = DrawnVersion.GetOrCreateValue(__instance);
        int now = Menu.ViewFor(KeyOf(__instance.Entity)).Version;
        if (drawn.Value == now) return;
        drawn.Value = now;
        if (_surfaces!.GetValue(__instance) is LcdPanelSurfaceContext[] { Length: > 0 } s)
            _rebuild!.Invoke(__instance, new object[] { s[0] });
    }

    // Tile colours sampled from the Eros Automat menu art.
    private static readonly ColorSRGB[] TileColors =
    {
        C(0x5a, 0x1e, 0x1e), C(0x1f, 0x4e, 0x9a), C(0xd8, 0x7a, 0x1c), C(0xb5, 0x3a, 0x2a),
        C(0x2f, 0x7a, 0x4a), C(0x4a, 0x3a, 0x7a), C(0xa8, 0x24, 0x24), C(0x9a, 0x80, 0x5a),
        C(0x5a, 0x6a, 0x2a), C(0x3a, 0x6a, 0x22), C(0x1c, 0x2a, 0x5a), C(0xd0, 0x6a, 0x30),
    };
    /// <summary>A design colour, pre-darkened for the LCD (Tuning.LcdGamma) so the screen shows what was designed.</summary>
    private static ColorSRGB C(int r, int g, int b, float a = 1f)
    {
        float k = Math.Clamp(Tuning.Current.LcdGamma, 0.2f, 4f);
        return new(MathF.Pow(r / 255f, k), MathF.Pow(g / 255f, k), MathF.Pow(b / 255f, k), a);
    }
    private static readonly ColorSRGB Navy = C(0x0b, 0x12, 0x26), PanelBg = C(0x06, 0x0c, 0x18), Line = C(0x3a, 0x4a, 0x6a),
        TextCol = C(0xe8, 0xee, 0xff), Muted = C(0x8a, 0x9c, 0xc0), Cyan = C(0x7f, 0xd8, 0xff), Gold = C(0xff, 0xd8, 0x4a),
        Green = C(0x6a, 0xe0, 0x7a), Strip = C(0x14, 0x1c, 0x30), BtnGreen = C(0x2f, 0x9a, 0x4a), BtnRed = C(0x9a, 0x2f, 0x2f),
        KeyBlue = C(0x1c, 0x2e, 0x5a), Amber = C(0xd8, 0x8a, 0x1c);

    private static void RenderPostfix(LcdContentRendererSessionComponent __instance, IDrawBatch batch, LcdPanelSurfaceContext surface)
    {
        var owner = _rendering;
        if (owner == null) return;
        if (VendingLcdOf(owner) == null)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try { RenderAny(owner, __instance, batch, surface); }
            finally { _ox = _oy = 0; }   // the vending picture below shares the draw helpers
            NoteDraw(System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds, owner, surface.SurfaceIndex);   // lag hunt: the drawing itself
            return;
        }
        if (surface.SurfaceIndex != 0) return;
        var ui = ((RenderContracts)_rendererContracts!.GetValue(__instance)!).GetUISystem();
        var font = ui.GetFont(Singleton<DefinitionManager>.Instance.GetConfiguration<LcdCoreConfiguration>().Fonts[0]);
        var v = Menu.ViewFor(KeyOf(owner));
        float sx = surface.Definition.Resolution.X / Menu.W, sy = surface.Definition.Resolution.Y / Menu.H;
        if (!_loggedDraw) { _loggedDraw = true; Log.Write($"First touchscreen draw: RT {surface.Definition.Resolution.X}x{surface.Definition.Resolution.Y}"); }

        void R(float x, float y, float w, float h, ColorSRGB c) => Fill(batch, x * sx, y * sy, w * sx, h * sy, c);
        void T(string s, float cx, float y, float px, ColorSRGB c, bool center = true, float maxW = 0) =>
            Text(batch, font, s, cx * sx, y * sy, px * sy, c, center, maxW * sx);
        // proof 7: mod-supplied pictures (background + tile labels); missing ones fall back to the code-drawn look
        var art = SkinArt("TS_Eros_Vending");
        var tileArt = new List<ResourceHandle>();
        for (int n = 1; SkinArt($"TS_Eros_VendingTile{n}") is { } ta; n++) tileArt.Add(ta);

        // a button: border shows hover/flash, fill is its colour, label centred
        void B((float X, float Y, float W, float H) r, int id, string label, ColorSRGB fill, float textPx = 20, bool enabled = true)
        {
            bool hov = v.Hover == id, fl = v.Flash == id;
            if (art != null)
            {
                // the art's outline buttons ("CREDIT PAYMENT"): dark face, coloured rim, light label
                R(r.X, r.Y, r.W, r.H, fl ? Gold : hov ? Cyan : enabled ? fill : Line);
                float rb = hov || fl ? 3 : 2;
                R(r.X + rb, r.Y + rb, r.W - 2 * rb, r.H - 2 * rb, C(0x0b, 0x13, 0x2a));
                T(label, r.X + r.W / 2, r.Y + (r.H - textPx) / 2 - 2, textPx, enabled ? TextCol : Line, maxW: r.W - 10);
                return;
            }
            R(r.X, r.Y, r.W, r.H, fl ? Gold : hov ? Cyan : Line);
            float bw = hov || fl ? 3 : 2;
            R(r.X + bw, r.Y + bw, r.W - 2 * bw, r.H - 2 * bw, fl ? Gold : enabled ? fill : PanelBg);
            T(label, r.X + r.W / 2, r.Y + (r.H - textPx) / 2 - 2, textPx, fl ? Navy : enabled ? TextCol : Line, maxW: r.W - 10);
        }

        // ---- Eros Automat skin (after the user's menu art) ----
        var sk = Skins.Eros;
        ColorSRGB Screen = C(0x0b, 0x14, 0x26), Frame = C(0x55, 0x62, 0x80), Ink = C(0x05, 0x08, 0x12), Off = C(0x2a, 0x33, 0x46);
        // proof 7: a mod-supplied background picture replaces the code-drawn bubbles, logo, LED panels and display frame
        R(0, 0, Menu.W, Menu.H, Hex(sk.Bg));
        if (art is { } bg) Image(batch, bg, 0, 0, Menu.W * sx, Menu.H * sy, "TS_Eros_Vending");
        else BubbleField(batch, sk, Menu.W * sx, Menu.H * sy);
        if (art == null) {

        // header: chevron logo, EROS / AUTOMAT, E-MAT tag
        ErosLogo(batch, (Menu.W / 2 - 32) * sx, 2 * sy, 64 * sx, Hex(0xffffff));
        T("EROS", Menu.W / 2, 37, 32, TextCol);
        T("AUTOMAT", Menu.W / 2, 70, 19, TextCol);
        T(v.Mode == Mode.Shop ? "E-MAT" : "SERVICE", Menu.W - 44, 70, 15, v.Mode == Mode.Shop ? Muted : Amber);

        // LED panels either side of the display: left = which tile rows hold stock, right = how full this page is
        void Bracket((float X, float Y, float W, float H) r)
        {
            R(r.X, r.Y, 3, r.H, Frame); R(r.X, r.Y, 10, 3, Frame); R(r.X, r.Y + r.H - 3, 10, 3, Frame);
            R(r.X + r.W - 3, r.Y, 3, r.H, Frame); R(r.X + r.W - 10, r.Y, 10, 3, Frame); R(r.X + r.W - 10, r.Y + r.H - 3, 10, 3, Frame);
        }
        int filled = v.PageItems.Count(i => i.Count > 0);
        ColorSRGB[] ramp = { C(0x6a, 0xe0, 0x7a), C(0x9a, 0xe0, 0x6a), C(0xd8, 0xe0, 0x6a), C(0xff, 0xc0, 0x4a), C(0xff, 0x90, 0x40) };
        Bracket(Menu.LedLeft); Bracket(Menu.LedRight);
        for (int row = 0; row < Menu.Rows; row++)
        {
            bool stocked = false;
            for (int c = 0; c < Menu.Cols; c++) { int k = row * Menu.Cols + c; if (k < v.PageItems.Count && v.PageItems[k].Count > 0) stocked = true; }
            float ly = Menu.LedLeft.Y + 6 + row * 14;
            T($"{row + 1}", Menu.LedLeft.X + 18, ly - 3, 12, Muted);
            R(Menu.LedLeft.X + 32, ly, 36, 9, stocked ? ramp[0] : Off);
        }
        for (int i = 0; i < 5; i++)
        {
            float ly = Menu.LedRight.Y + 6 + i * 16.5f;
            bool lit = filled > 0 && i < (int)Math.Ceiling(filled * 5.0 / Menu.Slots);
            T($"{i + 1}", Menu.LedRight.X + 18, ly - 3, 14, Muted);
            R(Menu.LedRight.X + 32, ly, 36, 11, lit ? ramp[i] : Off);
        }
        }   // end code-drawn header

        // central display (with art: text only, inside the picture's display window)
        var st = art != null ? Menu.ArtDisplay : Menu.Status;
        if (art == null) { R(st.X, st.Y, st.W, st.H, v.Mode == Mode.Shop ? Frame : Amber); R(st.X + 3, st.Y + 3, st.W - 6, st.H - 6, Screen); }
        else if (v.Mode != Mode.Shop) T("SERVICE", Menu.W - 44, 70, 15, Amber);
        float lineW = st.W - 20, ak = art != null ? 0.8f : 1f;   // the art's window is smaller
        switch (v.Mode)
        {
            case Mode.Shop:
            {
                string line1 = v.Status != "" ? v.Status : (v.PageItems.Count == 0 ? "OUT OF STOCK / VENDOR OFFLINE" : "SELECT ITEM / VENDOR ONLINE");
                T(line1.ToUpperInvariant(), st.X + st.W / 2, st.Y + 10 * ak, 18 * ak, Cyan, maxW: lineW);
                T(v.Balance is { } b ? $"CREDITS / {b:F0} CR" : "CREDITS / --", st.X + st.W / 2, st.Y + 40 * ak, 21 * ak, Green, maxW: lineW);
                if (art == null) Barcode(batch, (st.X + 14) * sx, (st.Y + st.H - 18) * sy, (st.W - 28) * sx, 9 * sy, C(0x4a, 0x5a, 0x7a));
                break;
            }
            case Mode.Admin:
            {
                string line1 = v.Status != "" ? v.Status
                    : v.Selected is { } s ? $"{s.Name}  -  {s.Price} CR" : "SELECT AN ITEM TO PRICE";
                T(line1.ToUpperInvariant(), st.X + st.W / 2, st.Y + 12 * ak, 18 * ak, Cyan, maxW: lineW);
                for (int i = 0; i < 4; i++)
                {
                    int step = Menu.AdjustSteps[i];
                    B(Menu.AdjustBtn(i), Menu.Adjust0 + i, step > 0 ? $"+{step}" : $"{step}", step > 0 ? BtnGreen : BtnRed, 18, v.Selected != null);
                }
                break;
            }
            default:
            {
                string line1 = v.Status != "" ? v.Status : v.Mode == Mode.PinNew ? "SET NEW PIN (4-8 DIGITS)" : "ENTER SERVICE PIN";
                T(line1.ToUpperInvariant(), st.X + st.W / 2, st.Y + 12 * ak, 18 * ak, Cyan, maxW: lineW);
                string dots = v.PinLength == 0 ? "_" : string.Join(" ", Enumerable.Repeat("*", v.PinLength));
                T(dots, st.X + st.W / 2, st.Y + 40 * ak, 30 * ak, Gold);
                break;
            }
        }

        // grid: patterned item tiles, or the keypad in the PIN modes
        bool keypad = v.Mode is Mode.PinEntry or Mode.PinNew;
        for (int i = 0; i < (keypad ? Menu.KeypadKeys : Menu.Slots); i++)
        {
            var tl = Menu.Tile(i);
            if (keypad)
            {
                var full = (tl.X, tl.Y, tl.W, tl.H + Menu.StripGap + Menu.PriceStripH);
                B(full, i, Menu.KeyLabel(i), i == 9 ? BtnRed : i == 11 ? BtnGreen : KeyBlue, i is 9 or 11 ? 24 : 34);
                continue;
            }
            var item = i < v.PageItems.Count ? v.PageItems[i] : null;
            int number = v.Page * Menu.Slots + i + 1;
            bool sel = item != null && v.Selected != null && item.Id == v.Selected.Id, hov = v.Hover == i, flash = v.Flash == i;
            var border = flash || sel ? Gold : hov ? Cyan : Frame;
            var fillCol = item == null ? Screen : item.Count <= 0 ? C(0x30, 0x30, 0x38) : TileColors[(number - 1) % TileColors.Length];
            float bw = sel || hov || flash ? 3 : 2;
            if (item != null && tileArt.Count > 0)
            {
                // label picture (cycles through the skin's tiles), darkened when sold out, rim on hover / selection
                Image(batch, tileArt[(number - 1) % tileArt.Count], tl.X * sx, tl.Y * sy, tl.W * sx, tl.H * sy, "TS_Eros_VendingTile");
                if (item.Count <= 0) R(tl.X, tl.Y, tl.W, tl.H, C(0x00, 0x00, 0x00, 0.6f));
                if (sel || hov || flash)
                {
                    R(tl.X - 1, tl.Y - 1, tl.W + 2, bw, border); R(tl.X - 1, tl.Y + tl.H - bw + 1, tl.W + 2, bw, border);
                    R(tl.X - 1, tl.Y - 1, bw, tl.H + 2, border); R(tl.X + tl.W - bw + 1, tl.Y - 1, bw, tl.H + 2, border);
                }
            }
            else
            {
                CutBox(tl.X, tl.Y, tl.W, tl.H, 7, border);
                CutBox(tl.X + bw, tl.Y + bw, tl.W - 2 * bw, tl.H - 2 * bw, 6, fillCol);
                if (item != null && item.Count > 0) TilePattern(number - 1, tl.X + bw, tl.Y + bw, tl.W - 2 * bw, tl.H - 2 * bw);
            }

            // number tab, top right (where the art's tab is)
            R(tl.X + tl.W - 27, tl.Y + 2, 25, 15, C(0x08, 0x0e, 0x1c, 0.9f));
            T($"{number:00}", tl.X + tl.W - 14.5f, tl.Y + 3, 12, TextCol);
            if (item != null)
            {
                float icon = 0;
                if (Tuning.Current.ShowIcons && IconOf(item.Id) is { } ic)
                {
                    icon = Math.Min(40, tl.H - 22);
                    Image(batch, ic, (tl.X + 6) * sx, (tl.Y + (tl.H - icon) / 2 + 3) * sy, icon * sx, icon * sy, item.Name);
                }
                float nx = tl.X + 6 + icon, nw = tl.W - 12 - icon, cx = nx + nw / 2;
                var (l1, l2) = Split(item.Name.ToUpperInvariant(), icon > 0 ? 9 : 12);
                if (l2 == null) Bold(l1, cx, tl.Y + tl.H / 2 - 7, 16, nw);
                else { Bold(l1, cx, tl.Y + tl.H / 2 - 15, 14, nw); Bold(l2, cx, tl.Y + tl.H / 2 + 1, 14, nw); }
                T(item.Count > 0 ? $"x{item.Count}" : "SOLD OUT", tl.X + 5, tl.Y + 3, 11, item.Count > 0 ? TextCol : Gold, center: false);
            }
            else T("EMPTY", tl.X + tl.W / 2, tl.Y + tl.H / 2 - 7, 13, Line);

            // price pill (number + barcode) and the price beside it, like the art
            float py = tl.Y + tl.H + Menu.StripGap, ph = Menu.PriceStripH;
            R(tl.X, py, 57, ph, sel && v.Mode == Mode.Admin ? C(0x3a, 0x2a, 0x0a) : C(0x1c, 0x26, 0x40));
            T($"{number:00}", tl.X + 4, py + 1, 12, TextCol, center: false);
            Barcode(batch, (tl.X + 24) * sx, (py + 2) * sy, 30 * sx, (ph - 4) * sy, C(0x5a, 0x6a, 0x8a));
            if (item != null) T($"{item.Price} CR", tl.X + 98, py + 0.5f, 13, sel && v.Mode == Mode.Admin ? Gold : TextCol, maxW: 70);
        }

        // footer: page buttons, tagline, SERVICE, CREDIT PAYMENT (= buy)
        var bb = Menu.Buy;
        switch (v.Mode)
        {
            case Mode.Shop: B(bb, Menu.BuyButton, v.Selected != null ? "CREDIT PAYMENT" : "SELECT ITEM", v.Selected != null ? BtnGreen : PanelBg, 17, v.Selected != null); break;
            case Mode.Admin: B(bb, Menu.BuyButton, "EXIT", BtnRed, 20); break;
            default: B(bb, Menu.BuyButton, "CANCEL", BtnRed, 20); break;
        }
        if (keypad)
            T("EROS STATION // SERVICE ACCESS", 170, Menu.H - 36, 13, Muted);
        else
        {
            bool many = v.PageCount > 1;
            B(Menu.PrevBtn, Menu.Prev, "<", KeyBlue, 22, many && v.Page > 0);
            B(Menu.NextBtn, Menu.Next, ">", KeyBlue, 22, many && v.Page < v.PageCount - 1);
            if (v.Mode == Mode.Shop)
            {
                T($"PAGE {v.Page + 1}/{v.PageCount}", 108, Menu.H - 46, 13, Muted, center: false);
                T("EROS STATION // SYSTEM AUTOMAT v0.6", 108, Menu.H - 28, 10, Line, center: false, maxW: 124);
                B(Menu.ServiceBtn, Menu.Service, "SERVICE", C(0x3a, 0x30, 0x1a), 16, v.CanAdmin);
            }
            else
            {
                B(Menu.WithdrawBtn, Menu.Withdraw, $"WITHDRAW {v.Takings} CR", v.Takings > 0 ? BtnGreen : PanelBg, 15, v.Takings > 0);
                B(Menu.ServiceBtn, Menu.NewPin, "NEW PIN", C(0x3a, 0x30, 0x1a), 16);
            }
        }

        // ---- local drawing helpers (menu pixels) ----
        void CutBox(float x, float y, float w, float h, float c, ColorSRGB col) =>
            Poly(batch, col, new Vector2((x + c) * sx, y * sy), new Vector2((x + w - c) * sx, y * sy), new Vector2((x + w) * sx, (y + c) * sy),
                 new Vector2((x + w) * sx, (y + h - c) * sy), new Vector2((x + w - c) * sx, (y + h) * sy), new Vector2((x + c) * sx, (y + h) * sy),
                 new Vector2(x * sx, (y + h - c) * sy), new Vector2(x * sx, (y + c) * sy));

        // bold label: dark outline then the face colour (like the art's chunky outlined tile names)
        void Bold(string text, float cx, float y, float px, float maxW)
        {
            foreach (var (dx, dy) in new[] { (-1.6f, 0f), (1.6f, 0f), (0f, -1.6f), (0f, 1.6f), (1.6f, 1.8f) })
                T(text, cx + dx, y + dy, px, Ink, maxW: maxW);
            T(text, cx, y, px, C(0xff, 0xf6, 0xe0), maxW: maxW);
        }

        // one of six label patterns from the art (hazard stripes, rings, dots, chevrons, bands, inner frame)
        void TilePattern(int k, float x, float y, float w, float h)
        {
            var lite = C(0xff, 0xff, 0xff, 0.16f); var dark = C(0x00, 0x00, 0x00, 0.28f);
            switch (k % 6)
            {
                case 0:   // hazard stripes along top and bottom edges
                    for (int j = 0; j < 7; j++)
                    {
                        float sx0 = x + 6 + j * (w - 12) / 7, sw = (w - 12) / 14;
                        foreach (float by in new[] { y + 4, y + h - 14 })
                            Poly(batch, dark, new Vector2(sx0 * sx, (by + 10) * sy), new Vector2((sx0 + sw) * sx, by * sy),
                                 new Vector2((sx0 + 2 * sw) * sx, by * sy), new Vector2((sx0 + sw) * sx, (by + 10) * sy));
                    }
                    break;
                case 1:   // rings
                    for (int j = 1; j <= 3; j++) Ring(batch, (x + w * 0.72f) * sx, (y + h / 2) * sy, h * 0.15f * j * sy, lite, 3 * sy);
                    break;
                case 2:   // dots
                    for (int r = 0; r < 3; r++) for (int c = 0; c < 4; c++)
                        R(x + 10 + c * (w - 20) / 3.5f, y + 10 + r * (h - 20) / 2.2f, 6, 6, lite);
                    break;
                case 3:   // chevrons on the right
                    for (int j = 0; j < 3; j++)
                    {
                        float cx0 = x + w - 22 - j * 14;
                        Poly(batch, dark, new Vector2(cx0 * sx, (y + 12) * sy), new Vector2((cx0 + 9) * sx, (y + h / 2) * sy),
                             new Vector2(cx0 * sx, (y + h - 12) * sy), new Vector2((cx0 - 6) * sx, (y + h - 12) * sy),
                             new Vector2((cx0 + 3) * sx, (y + h / 2) * sy), new Vector2((cx0 - 6) * sx, (y + 12) * sy));
                    }
                    break;
                case 4:   // bands
                    R(x, y + h * 0.18f, w, h * 0.12f, lite); R(x, y + h * 0.70f, w, h * 0.12f, dark);
                    break;
                default:  // inner frame
                    R(x + 6, y + 6, w - 12, 3, lite); R(x + 6, y + h - 9, w - 12, 3, lite);
                    R(x + 6, y + 6, 3, h - 12, lite); R(x + w - 9, y + 6, 3, h - 12, lite);
                    break;
            }
        }

        if (Tuning.Current.DebugCursorDot && v.Px >= 0)
            Fill(batch, v.Px * sx - 4, v.Py * sy - 4, 8, 8, C(0xff, 0x40, 0x40));
    }

    // ---- proof 1: pictures on the LCD ----
    private static readonly Dictionary<string, ResourceHandle?> IconCache = new();
    private static readonly HashSet<string> LoggedImages = new();

    /// <summary>The item's icon (client side, from its definition), cached by item id.</summary>
    private static ResourceHandle? IconOf(string itemId)
    {
        if (IconCache.TryGetValue(itemId, out var cached)) return cached;
        ResourceHandle? h = null;
        try
        {
            if (Guid.TryParse(itemId, out var g) && Singleton<DefinitionManager>.Instance.TryGetDefinition<ItemDefinition>(g, out var def))
                h = def.Icon;
        }
        catch (Exception ex) { Log.Write($"Icon lookup for {itemId} failed: {ex.Message}"); }
        IconCache[itemId] = h;
        Log.Write($"Proof 1: icon for item {itemId} = {(h?.ToString() ?? "none")}");
        return h;
    }

    private static readonly ColorSRGB White = new(1f, 1f, 1f, 1f);

    /// <summary>Draws a texture into a rectangle (render-target pixels). Logs the first failure per texture.</summary>
    private static void Image(IDrawBatch batch, ResourceHandle tex, float x, float y, float w, float h, string what)
    {
        if (Culled(y, h)) return;
        try
        {
            batch.DrawImage(tex, new BoundingBox2(new Vector2(x + _ox, y + _oy), new Vector2(x + _ox + w, y + _oy + h)), White, ignoreBounds: true);
            if (LoggedImages.Add("ok:" + what)) Log.Write($"Proof 1: DrawImage {what} ({tex}) submitted OK");
        }
        catch (Exception ex)
        {
            if (LoggedImages.Add("err:" + what)) Log.Write($"Proof 1: DrawImage {what} ({tex}) FAILED: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static (string, string?) Split(string s, int max)
    {
        if (s.Length <= max) return (s, null);
        int cut = s.LastIndexOf(' ', Math.Min(max, s.Length - 1));
        if (cut <= 0) return (s[..max], s[max..]);
        return (s[..cut], s[(cut + 1)..]);
    }

    /// <summary>Vertical band being drawn into (the clipped widget area): shapes wholly outside it are skipped, so a long
    /// scrolled list only pays for what shows (multiplayer: many screens). Off when _cullY1 &lt;= _cullY0.</summary>
    [ThreadStatic] private static float _cullY0, _cullY1;
    /// <summary>Where the drawing canvas starts inside the render target (a screen whose glass shows only a window of
    /// its picture - AnyScreen.Cal.Win): every shape is shifted by this. 0 on ordinary screens.</summary>
    [ThreadStatic] private static float _ox, _oy;
    private static bool Culled(float y, float h) => _cullY1 > _cullY0 && (Math.Max(y, y + h) < _cullY0 || Math.Min(y, y + h) > _cullY1);

    private static void Fill(IDrawBatch batch, float x, float y, float w, float h, ColorSRGB color)
    {
        if (Culled(y, h)) return;
        x += _ox; y += _oy;
        Span<QuadraticBezier2> span = stackalloc QuadraticBezier2[4];
        span[0] = new QuadraticBezier2(new Vector2(x, y), new Vector2(x, y + h));
        span[1] = new QuadraticBezier2(new Vector2(x, y + h), new Vector2(x + w, y + h));
        span[2] = new QuadraticBezier2(new Vector2(x + w, y + h), new Vector2(x + w, y));
        span[3] = new QuadraticBezier2(new Vector2(x + w, y), new Vector2(x, y));
        batch.DrawFill(span, color, null, ignoreBounds: true);
    }

    /// <summary>Width of a string drawn at this pixel height (as Text draws it).</summary>
    private static float TextW(Font font, string text, float pixelHeight) =>
        font.MeasureString(text.AsSpan()).X * pixelHeight / Math.Max(1f, font.MeasureString("Ag".AsSpan()).Y);

    private static void Text(IDrawBatch batch, Font font, string text, float x, float y, float pixelHeight, ColorSRGB color, bool center, float maxW = 0)
    {
        if (Culled(y - pixelHeight * 0.5f, pixelHeight * 2)) return;
        float scale = pixelHeight / Math.Max(1f, font.MeasureString("Ag".AsSpan()).Y);
        float w = font.MeasureString(text.AsSpan()).X * scale;
        if (maxW > 0 && w > maxW) { y += pixelHeight * (1 - maxW / w) / 2; scale *= maxW / w; w = maxW; }   // shrink long text to fit
        batch.DrawString(font, new Vector2((center ? x - w / 2 : x) + _ox, y + _oy), color, text, scale, ignoreBounds: true);
    }
}
