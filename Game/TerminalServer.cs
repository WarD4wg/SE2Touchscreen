using System.Collections;
using System.Reflection;
using Keen.Game2.Simulation.GameSystems.Permissions;
using Keen.Game2.Simulation.GameSystems.Ownership;
using Keen.Game2.Simulation.StreamedUI.Terminal.ControlPanel;
using Keen.Game2.Simulation.StreamedUI.Terminal.ControlPanel.BlockDetails;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Library.Utils;
using SE2Core;

namespace SE2Touchscreen.Game;

/// <summary>
/// Proofs 10-12, server side: "Themed: Terminal" - the F menu on a screen. The block list comes from the LCD's grid
/// (blocks the control panel itself accepts); a block's page is built from the game's own block detail models
/// (StreamedControlPanelSessionComponent.TryCreateDetailModel), read generically and changed by setting their
/// properties, exactly as the F menu does. See docs/PROOF9_FINDINGS.md.
/// </summary>
internal static partial class Hooks
{
    private sealed class TermNav
    {
        public Entity? Block;
        public readonly List<BlockDetailModel> Models = new();
    }

    private static readonly Dictionary<(Entity, int), TermNav> TermNavs = new();   // CONTROL PANEL tab: the block opened from the list, per screen (proof 28)
    private static readonly Dictionary<Entity, TermNav> HostNavs = new();   // DETAILS tab: the screen's own block
    private static readonly HashSet<string> LoggedTerm = new();
    // step 2: kept across scans - rebuilt when the grid's block index changes or every 10 s (names may change)
    private static readonly Dictionary<object, (long Built, long At, List<(Entity E, TermBlock B)> List)> GridBlockLists = new();
    [ThreadStatic] private static string? _termTiming;
    [ThreadStatic] private static string? _slowModels;   // step 2: where a slow terminal read spent its time
    private static MethodInfo? _detailTypes, _eligible, _detach;

    private static StreamedControlPanelSessionComponent? ControlPanelOf(Session server)
    {
        var cp = server.SessionComponents.TryGet<StreamedControlPanelSessionComponent>();
        if (cp != null && _detailTypes == null)
        {
            var t = typeof(StreamedControlPanelSessionComponent);
            const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            _detailTypes = t.GetMethods(F).FirstOrDefault(m => m.Name == "GetDetailViewTypes" && m.GetParameters().Length == 1);
            _eligible = t.GetMethods(F).FirstOrDefault(m => m.Name == "IsBlockEligible" && m.GetParameters() is [{ ParameterType: var p }] && p == typeof(Entity));
            _detach = t.GetMethod("DetachDetailModel", F);
            Log.Write($"Proof 10: control panel found; GetDetailViewTypes {_detailTypes != null}, IsBlockEligible {_eligible != null}, DetachDetailModel {_detach != null}");
        }
        return cp;
    }

    /// <summary>Biometrics: may this player use this block? The game's own block permissions (owner, faction, the
    /// block's access setting - the F menu's rule), for the player who pressed (card 5; screen reads: the local
    /// player). Tuning.PretendNoAccess forces "no".</summary>
    private static bool CanUse(Session server, Entity block)
    {
        if (Tuning.Current.PretendNoAccess) return false;
        try
        {
            var perms = server.SessionComponents.TryGet<PermissionsSessionComponent>();
            var grid = Find<CubeBlockComponent>(block)?.Grid?.Entity;
            if (perms == null || grid == null) return true;
            if (Presser() is not { } me) return _req == null;   // out of world: open; a press from an unknown player: refused
            var use = Singleton<DefinitionManager>.Instance.GetConfiguration<PermissionsConfiguration>().BasicUse;
            // step 1: a block without its own permissions (the game threw KeyNotFound on those) falls back to the
            // grid owner: owner or same faction may use it; a grid nobody owns is open
            if (Find<BlockPermissionsComponent>(block) == null)
                return grid.TryGet<OwnershipComponent>() is not { } own || (long)own.Owner == 0 || perms.IsFriendly(me, grid);
            return perms.CanUseBlockAction(block, grid, me, use);
        }
        catch (Exception ex)
        {
            if (LoggedTerm.Add("perm")) Log.Write($"Proof 10: access check failed ({ex.GetType().Name}: {ex.Message}) - denying.");
            return false;
        }
    }

    /// <summary>Step 1 hub: reading another grid of the system (docked ship, rotor arm) - same rule as using it.</summary>
    private static bool CanUseStrict(Session server, Entity block) => CanUse(server, block);

    private static PanelState ReadTerminal(Session server, Entity lcd)
    {
        var st = ReadPanel(lcd);
        var cp = ControlPanelOf(server);
        var grid = Find<CubeBlockComponent>(lcd)?.Grid;
        string gridName = "GRID";
        try { if (grid != null) gridName = grid.DisplayName.EvaluateText(); } catch { }
        if (!CanUse(server, lcd)) { CloseNav(server, lcd); CloseNav(server, lcd, HostNavs); return st with { Term = new TermInfo(gridName, new(), null, null, new(), true) }; }

        // block list: functional blocks on this grid that the control panel shows
        // proof 28b: built once per grid per scan, shared by every OS screen on that grid
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        _slowModels = null;
        object gk = (object?)grid ?? lcd;
        var hubG = grid != null ? HubOf(grid) : null;
        long nowMs = Environment.TickCount64;
        if (!GridBlockLists.TryGetValue(gk, out var gl) || gl.Built != (hubG?.BuiltMs ?? 0) || nowMs - gl.At > 10000)
        {
            var blocks0 = new List<(Entity E, TermBlock B)>();
            foreach (var e in hubG?.Functional ?? new List<Entity>())   // step 1: the grid's own block index
            {
                try { if (cp != null && _eligible != null && !(bool)_eligible.Invoke(cp, new object[] { e })!) continue; } catch { }
                blocks0.Add((e, BlockRow(e)));
            }
            blocks0.Sort((a, b) => string.Compare(a.B.Name, b.B.Name, StringComparison.OrdinalIgnoreCase));
            GridBlockLists[gk] = gl = (hubG?.BuiltMs ?? 0, nowMs, blocks0);
        }
        var blocks = gl.List;
        double tList = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;

        // the block the BLOCK view shows: one opened from the GRID list, else the screen's own block. Its panel
        // (power, queue, inventories, job, recipes) feeds HOME / PRODUCTION / INVENTORY; power and queue requests
        // from this screen act on it.
        TermNavs.TryGetValue(Sk(lcd), out var nav);
        if (nav?.Block != null && !blocks.Any(b => b.E == nav.Block)) { CloseNav(server, lcd); nav = null; }   // block removed
        var target = nav?.Block ?? lcd;
        if (target != lcd) { st = ReadPanel(target); ProdTargets[Sk(lcd)] = target; }
        if (Find<Keen.Game2.Simulation.WorldObjects.CubeBlocks.Production.ItemConverters.ItemConverterComponent>(target) != null)
            st = st with { Prod = JobOf(target) with { Recipes = RecipesOf(target) } };

        double tPanel = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        // CONTROL PANEL tab: the target's detail models (the screen's own block keeps its models open in HostNavs)
        List<TermSection> hostSecs;
        double tOpen = 0;
        if (nav?.Block is { } sel)
        {
            if (!CanUse(server, sel)) hostSecs = new() { new TermSection("ACCESS", new() { new TermOpt("", "BIOMETRICS NOT RECOGNISED", "info", "LOCKED", -1) }) };
            else
            {
                if (nav.Models.Count == 0) { long o0 = System.Diagnostics.Stopwatch.GetTimestamp(); OpenModels(cp, sel, nav); tOpen = System.Diagnostics.Stopwatch.GetElapsedTime(o0).TotalMilliseconds; }
                hostSecs = SectionsOf(nav, "");
            }
        }
        else
        {
            if (!HostNavs.TryGetValue(lcd, out var host)) HostNavs[lcd] = host = new TermNav { Block = lcd };
            if (host.Models.Count == 0) { long o0 = System.Diagnostics.Stopwatch.GetTimestamp(); OpenModels(cp, lcd, host); tOpen = System.Diagnostics.Stopwatch.GetElapsedTime(o0).TotalMilliseconds; }
            hostSecs = SectionsOf(host, "h");
        }
        string hostType = BlockRow(target).Type;
        _termTiming = (_slowModels != null ? "slow parts:" + _slowModels + " " : "") + $"list {tList:F0} ms ({blocks.Count} blocks), own panel {tPanel - tList:F0} ms, open page {tOpen:F0} ms, page total {System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds - tPanel:F0} ms";

        // (the grid-wide production overview of proof 11 is parked for a later big-screen "control centre" mode)
        List<TermMachine>? machines = null;

        string? selName = nav?.Block == null ? null : BlockRow(nav.Block).Name;
        return st with { Term = new TermInfo(gridName, blocks.Select(b => b.B).ToList(), nav?.Block == null ? null : NavKey(nav.Block), selName, new(), false,
                                             hostType, hostSecs, machines, Find<PowerableBlockComponent>(lcd)?.Enabled == false) };
    }

    /// <summary>A page's sections; option ids are prefix + model index + property ("h" = the screen's own block).</summary>
    private static List<TermSection> SectionsOf(TermNav nav, string prefix)
    {
        var sections = new List<TermSection>();
        if (nav.Block is { } blk) sections.Add(InfoSection(blk, nav));
        for (int mi = 0; mi < nav.Models.Count; mi++)
        {
            long m0 = System.Diagnostics.Stopwatch.GetTimestamp();
            var opts = ReadOptions(nav.Models[mi], mi);
            double mms = System.Diagnostics.Stopwatch.GetElapsedTime(m0).TotalMilliseconds;
            if (mms > 10) _slowModels = (_slowModels ?? "") + $" {nav.Models[mi].GetType().Name} {mms:F0} ms;";
            if (prefix != "") opts = opts.Select(o => o with { Id = prefix + o.Id }).ToList();
            if (opts.Count > 0) sections.Add(new TermSection(SectionTitle(nav.Models[mi].GetType()), opts));
        }
        return sections;
    }

    /// <summary>The block's header, as the F menu shows it: description, working state, resources in and out.</summary>
    private static TermSection InfoSection(Entity block, TermNav nav)
    {
        var opts = new List<TermOpt>();
        string desc = "";
        try { desc = Find<CubeBlockComponent>(block)?.Definition.BlockKind.BlockGroups.FirstOrDefault()?.BlockKinds.FirstOrDefault() is { } kind ? kind.Description.EvaluateText() : ""; }
        catch (Exception ex) { if (LoggedTerm.Add("desc")) Log.Write($"Proof 12: block description failed: {ex.GetType().Name}: {ex.Message}"); }
        if (desc != "") opts.Add(new TermOpt("", "", "text", desc, -1));
        var f = Find<FunctionalBlockComponent>(block);
        bool working = f?.Working ?? false, functional = f?.Functional ?? true;
        opts.Add(new TermOpt("", "STATUS", "state", !functional ? "BLOCK IS DAMAGED" : working ? "BLOCK IS WORKING" : "BLOCK IS NOT WORKING", working ? 1 : 0));
        foreach (var m in nav.Models.OfType<ResourceNodeBlockDetailModel>())
        {
            foreach (var r in m.Inputs) opts.Add(ResourceOpt(r, "INPUT"));
            foreach (var r in m.Outputs) opts.Add(ResourceOpt(r, "OUTPUT"));
        }
        return new TermSection("INFO", opts);
    }

    private static TermOpt ResourceOpt(Keen.Game2.Simulation.WorldObjects.CubeBlocks.ResourceDistribution.Resources.ResourceNodeData r, string dir)
    {
        string name = "RESOURCE", unit = "";
        try { name = r.Resource.Name.EvaluateText(); } catch { }
        try { unit = r.Resource.FlowRateUnits.ToString() ?? ""; } catch { }
        double cur = Num(r.Current), max = Num(r.CurrentMax), theo = Num(r.TheoreticalMax);
        if (LoggedTerm.Add("res:" + name + dir)) Log.Write($"Proof 12: resource {name} {dir}: {cur} / {max} (theoretical {theo}) unit '{unit}'");
        double top = Math.Max(max, theo);
        return new TermOpt("", $"{name} {dir}".ToUpperInvariant(), "info", $"{Short(cur)} / {Short(top)} {unit}".Trim(), top > 0 ? Math.Clamp(cur / top, 0, 1) : 0);
    }

    private static double Num(object v) { try { return Convert.ToDouble(v); } catch { return double.TryParse(v.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : 0; } }
    private static string Short(double d) => Math.Abs(d) >= 100 ? $"{d:0}" : Math.Abs(d) >= 10 ? $"{d:0.#}" : $"{d:0.##}";

    /// <summary>Proof 32: a block's id in the GRID list - its cell on the grid (world positions change while flying).</summary>
    private static string NavKey(Entity e) { string id = BlockId(e); return id != "" ? id : PosKey(e); }

    /// <summary>A block's name and type text, kept 5 s: evaluating localised text was the main cost of widget reads
    /// (a controls widget checked every block of the grid by name, twice a second, on every screen).</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Entity, (long At, string Name, string Type)> BlockNames = new();
    private static TermBlock BlockRow(Entity e)
    {
        var f = Find<FunctionalBlockComponent>(e);
        long now = Environment.TickCount64;
        string type = "", name = "";
        if (BlockNames.TryGetValue(e, out var nc) && now - nc.At < 5000) { name = nc.Name; type = nc.Type; }
        else
        {
            var cb = Find<CubeBlockComponent>(e);
            try { type = cb?.Definition.LocalizableBlockTypeDisplayName.EvaluateText() ?? ""; } catch { }
            try { name = f != null && !string.IsNullOrWhiteSpace(f.DisplayName.RawText) ? f.DisplayName.EvaluateText() : type; } catch { name = type; }
            if (BlockNames.Count > 50000) BlockNames.Clear();
            BlockNames[e] = (now, name, type);
        }
        var pw = Find<PowerableBlockComponent>(e);
        return new TermBlock(NavKey(e), name, type, f?.Working ?? false, f?.Functional ?? true, pw?.Enabled);
    }

    private static void OpenModels(StreamedControlPanelSessionComponent? cp, Entity block, TermNav nav)
    {
        if (cp == null || _detailTypes == null) return;
        try
        {
            var types = new List<Type>();
            foreach (var sub in (IEnumerable)_detailTypes.Invoke(cp, new object[] { block.GetComposition() })!)
                if (sub?.GetType().GetProperty("Type")?.GetValue(sub) is Type t) types.Add(t);
            foreach (var t in types)
                if (cp.TryCreateDetailModel(block, t) is { } m && !nav.Models.Contains(m)) nav.Models.Add(m);
            string key = "models:" + string.Join(",", types.Select(t => t.Name));
            if (LoggedTerm.Add(key)) Log.Write($"Proof 10: block page '{BlockRow(block).Name}': {nav.Models.Count} detail model(s): {string.Join(", ", nav.Models.Select(m => m.GetType().Name))}");
        }
        catch (Exception ex) { Log.Write($"Proof 10: building the block page failed: {ex}"); }
    }

    /// <summary>Closes a screen's opened block (TermNavs, this screen) or a block's own page (HostNavs).</summary>
    private static void CloseNav(Session server, Entity lcd, Dictionary<Entity, TermNav>? navs = null)
    {
        if (navs == null) { CloseNavAt(server, Sk(lcd)); return; }
        if (!navs.TryGetValue(lcd, out var nav)) return;
        DetachModels(server, nav);
        navs.Remove(lcd);
    }

    // ---- proof 30b: a block page (the game's own detail models) must close the moment its block or screen is gone,
    // else the game's model timer reads a removed block and crashes the server thread (a ship was removed) ----

    public static Feature DeadBlockGuard = null!;
    private static FieldInfo? _modelBlock;

    private static void DeclareDeadBlockGuard()
    {
        DeadBlockGuard = Feature.Define("Block page dead-block guard", f =>
        {
            var t = f.NeedType("Keen.Game2.Simulation.StreamedUI.Terminal.ControlPanel.BlockDetails.ResourceNodeBlockDetailModelServer");
            _modelBlock = f.NeedField(t, "_block");
            if (t != null) f.Prefix(t, "Update", typeof(Hooks), nameof(ResourceModelUpdatePrefix));
        });
    }

    /// <summary>Skip the game's resource readout for a block that left the scene (it would throw and crash).</summary>
    private static bool ResourceModelUpdatePrefix(object __instance)
    {
        try
        {
            if (_modelBlock?.GetValue(__instance) is not CubeBlockComponent cb) return true;
            var s = Sessions.Server;
            if (s != null && !s.IsEntityInScene(cb.Entity))
            {
                if (LoggedTerm.Add("deadmodel")) Log.Write("Proof 30b: skipped the resource readout of a removed block (its page closes now).");
                return false;
            }
        }
        catch { return false; }
        return true;
    }

    private static Session? _navServer;   // the world the open pages belong to

    private static void PurgeDeadNavs(Session server)
    {
        if (!ReferenceEquals(_navServer, server))
        {
            // a new world (save loaded): the old pages and their control panel are gone with the old world - forget
            // them, never ask the new world about the old one's entities
            TermNavs.Clear();
            HostNavs.Clear();
            _navServer = server;
            return;
        }
        if (TermNavs.Count == 0 && HostNavs.Count == 0) return;
        bool Dead(Entity? e) => e != null && !server.IsEntityInScene(e);
        foreach (var k in TermNavs.Where(kv => Dead(kv.Key.Item1) || Dead(kv.Value.Block)).Select(kv => kv.Key).ToList()) CloseNavAt(server, k);
        foreach (var k in HostNavs.Where(kv => Dead(kv.Key) || Dead(kv.Value.Block)).Select(kv => kv.Key).ToList()) CloseNav(server, k, HostNavs);
    }

    private static void CloseNavAt(Session server, (Entity, int) screen)
    {
        if (!TermNavs.TryGetValue(screen, out var nav)) return;
        DetachModels(server, nav);
        TermNavs.Remove(screen);
    }

    private static void DetachModels(Session server, TermNav nav)
    {
        var cp = ControlPanelOf(server);
        foreach (var m in nav.Models)
            try { if (cp != null) _detach?.Invoke(cp, new object[] { m }); } catch { }
        nav.Models.Clear();
    }

    // ---------------- generic options ----------------

    private static bool Has(MemberInfo m, string attrName) =>
        m.GetCustomAttributes(true).Any(a => a.GetType().Name.StartsWith(attrName, StringComparison.Ordinal));

    private static IEnumerable<PropertyInfo> OptionProps(Type t) =>
        t.GetProperties(BindingFlags.Instance | BindingFlags.Public)
         .Where(p => p.GetIndexParameters().Length == 0 && p.CanRead && p.DeclaringType != null
                     && typeof(BlockDetailModel).IsAssignableFrom(p.DeclaringType) && p.DeclaringType != typeof(BlockDetailModel)
                     && (p.PropertyType.IsPrimitive || p.PropertyType.IsEnum || p.PropertyType == typeof(string)))
         .OrderBy(p => p.MetadataToken);

    private static bool Settable(PropertyInfo p) => p.SetMethod is { IsPublic: true } && Has(p, "SyncFromClients");

    private static List<TermOpt> ReadOptions(BlockDetailModel m, int mi)
    {
        var list = new List<TermOpt>();
        foreach (var p in OptionProps(m.GetType()))
        {
            bool hidden = Has(p, "HideInInspector"), settable = Settable(p);
            string id = $"{mi}.{p.Name}";
            object? v;
            try { v = p.GetValue(m); } catch { continue; }
            if (hidden)
            {
                // hidden settable bools named ...Button are the page's buttons (door Open / Close)
                if (settable && p.PropertyType == typeof(bool) && p.Name.EndsWith("Button"))
                    list.Add(new TermOpt(id, Pretty(p.Name[..^6]), "button", "", -1));
                continue;
            }
            string label = Label(p);
            if (p.PropertyType == typeof(bool))
                list.Add(new TermOpt(id, label, settable ? "toggle" : "info", (bool)v! ? "ON" : "OFF", -1));
            else if (p.PropertyType.IsEnum)
                list.Add(new TermOpt(id, label, settable ? "enum" : "info", Pretty(v?.ToString() ?? ""), -1));
            else if (p.PropertyType == typeof(string))
                list.Add(new TermOpt(id, label, "info", v as string ?? "", -1));
            else
            {
                double d = Convert.ToDouble(v);
                var (min, max) = RangeOf(m, p, d);
                double fill = max > min ? Math.Clamp((d - min) / (max - min), 0, 1) : -1;
                string val = Math.Abs(max - min) >= 50 || p.PropertyType != typeof(float) && p.PropertyType != typeof(double) ? $"{d:0}" : $"{d:0.##}";
                list.Add(new TermOpt(id, label, settable ? "number" : "info", val, settable ? fill : -1));
            }
        }
        return list;
    }

    /// <summary>The [Range] of a property: numeric bounds, or the name of another member that holds them.</summary>
    private static (double Min, double Max) RangeOf(object model, PropertyInfo p, double value)
    {
        double min = 0, max = Math.Max(1, Math.Abs(value) * 2);
        var attr = p.GetCustomAttributes(true).FirstOrDefault(a => a.GetType().Name.StartsWith("RangeAttribute", StringComparison.Ordinal));
        if (attr == null) return (min, max);
        const BindingFlags F = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var members = attr.GetType().GetFields(F).Select(f => (f.Name, V: f.GetValue(attr)))
            .Concat(attr.GetType().GetProperties(F).Where(q => q.GetIndexParameters().Length == 0).Select(q => (q.Name, V: SafeGet(q, attr)))).ToList();
        if (LoggedTerm.Add("range:" + attr.GetType().FullName))
            Log.Write($"Proof 10: range attribute {attr.GetType().Name}: {string.Join(", ", members.Select(x => $"{x.Name}={x.V}"))}");
        double? Resolve(object? v)
        {
            if (v == null) return null;
            if (v is string s)
            {
                var mm = model.GetType().GetMember(s, F).FirstOrDefault();
                object? r = mm switch { PropertyInfo pi => SafeGet(pi, model), FieldInfo fi => fi.GetValue(model), _ => null };
                return r is IConvertible ? Convert.ToDouble(r) : null;
            }
            return v is IConvertible and not bool and not Enum ? Convert.ToDouble(v) : null;
        }
        foreach (var (name, v) in members)
        {
            if (name.Contains("Min", StringComparison.OrdinalIgnoreCase) && Resolve(v) is { } a) min = a;
            else if (name.Contains("Max", StringComparison.OrdinalIgnoreCase) && Resolve(v) is { } b) max = b;
        }
        return (min, max);
    }

    private static object? SafeGet(PropertyInfo p, object o) { try { return p.GetValue(o); } catch { return null; } }

    private static string Label(PropertyInfo p)
    {
        var la = p.GetCustomAttributes(true).FirstOrDefault(a => a.GetType().Name == "LabelAttribute");
        string key = la?.GetType().GetProperty("Text")?.GetValue(la) as string ?? p.Name;
        // localization keys like "TerminalScreenLightBrightness": drop the screen prefix, split the words
        foreach (var pre in new[] { "TerminalScreen", "Terminal" })
            if (key.StartsWith(pre, StringComparison.Ordinal) && key.Length > pre.Length) { key = key[pre.Length..]; break; }
        return Pretty(key);
    }

    private static string Pretty(string s)
    {
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (i > 0 && char.IsUpper(c) && (char.IsLower(s[i - 1]) || i + 1 < s.Length && char.IsLower(s[i + 1]))) sb.Append(' ');
            sb.Append(c == '_' ? ' ' : c);
        }
        return sb.ToString().ToUpperInvariant();
    }

    private static string SectionTitle(Type t)
    {
        string n = t.Name;
        foreach (var suf in new[] { "BlockDetailModelServer", "DetailModelServer", "BlockDetailModel", "DetailModel", "Server" })
            if (n.EndsWith(suf, StringComparison.Ordinal)) { n = n[..^suf.Length]; break; }
        return Pretty(n);
    }

    // ---------------- requests ----------------

    private static void HandleTerm(Session server, Entity lcd, string action)
    {
        if (!CanUse(server, lcd)) { Answer("Biometrics not recognised"); return; }
        if (action == "power-up")
        {
            if (Find<PowerableBlockComponent>(lcd) is { } pw && !pw.Enabled) { pw.Enabled = true; Answer("Screen powered up"); Log.Write("Proof 16: screen powered up from its standby page."); }
            return;
        }
        if (action == "back") { CloseNav(server, lcd); return; }
        if (action.StartsWith("app:")) { HandleOsApp(server, lcd, action[4..]); return; }   // proof 24: OS apps
        if (action.StartsWith("sel:"))
        {
            CloseNav(server, lcd);
            var block = (HubOf(lcd)?.Functional ?? new()).FirstOrDefault(b => NavKey(b) == action[4..]);
            if (block == null) { Answer("Block not found"); return; }
            TermNavs[Sk(lcd)] = new TermNav { Block = block };
            return;
        }
        if (action == "requests")
        {
            var machine = TermNavs.TryGetValue(Sk(lcd), out var tn0) && tn0.Block != null ? tn0.Block : lcd;
            if (!CanUse(server, machine)) { Answer("Biometrics not recognised"); return; }
            string msg = ToggleRequests(machine);
            Answer(msg);
            Log.Write($"Proof 20: requests on {BlockRow(machine).Name}: {msg}");
            return;
        }
        if (action is "mode:assign" or "mode:queue")
        {
            var machine = TermNavs.TryGetValue(Sk(lcd), out var tm) && tm.Block != null ? tm.Block : lcd;
            if (!CanUse(server, machine)) { Answer("Biometrics not recognised"); return; }
            string msg = SetMode(machine, action == "mode:assign");
            Answer(msg);
            Log.Write($"Proof 22: mode on {BlockRow(machine).Name}: {msg}");
            return;
        }
        int ai = -1;
        if (action.StartsWith("assign:") && int.TryParse(action[7..], out ai) || action == "unassign")
        {
            var machine = TermNavs.TryGetValue(Sk(lcd), out var tn) && tn.Block != null ? tn.Block : lcd;
            if (!CanUse(server, machine)) { Answer("Biometrics not recognised"); return; }
            if (action == "unassign")
            {
                Answer(Unassign(machine) ? "Assignment cleared" : "Not assigned");
                Log.Write($"Proof 18: {BlockRow(machine).Name} unassigned");
                return;
            }
            bool ok = AssignRecipe(machine, ai);
            Answer(ok ? "Product assigned" : "Cannot assign that");
            Log.Write($"Proof 18: assign recipe {ai} on {BlockRow(machine).Name}: {ok}");
            return;
        }
        // recipe merger: "src:i" cycles product i's source (AUTO -> each source -> AUTO), "src:i:auto" resets it
        if (action.StartsWith("src:") && int.TryParse(action[4..].Split(':')[0], out int si))
        {
            var machine = TermNavs.TryGetValue(Sk(lcd), out var tsn) && tsn.Block != null ? tsn.Block : lcd;
            if (!CanUse(server, machine)) { Answer("Biometrics not recognised"); return; }
            string msg = CycleSource(machine, si, action.EndsWith(":auto"));
            Answer(msg);
            Log.Write($"Recipe merger: source on {BlockRow(machine).Name}: {msg}");
            return;
        }
        if ((action.StartsWith("rec:") || action.StartsWith("unrec:")) && RecArgs(action) is var (ri, rn, remove))
        {
            var machine = TermNavs.TryGetValue(Sk(lcd), out var tn) && tn.Block != null ? tn.Block : lcd;
            if (!CanUse(server, machine)) { Answer("Biometrics not recognised"); return; }
            if (AssignMode(machine)) { Answer("Assign mode - switch MODE to QUEUE to add jobs"); return; }
            if (remove)
            {
                int gone = RemoveRecipe(machine, ri, rn);
                Answer(gone > 0 ? $"Removed {gone} from queue" : "None queued");
                Log.Write($"Proof 21: remove {rn} of recipe {ri} on {BlockRow(machine).Name}: {gone}");
                return;
            }
            bool ok = EnqueueRecipe(machine, ri, rn);
            Answer(ok ? $"Added {rn} to queue" : "Cannot queue that");
            Log.Write($"Proof 12: enqueue recipe {ri} on {BlockRow(machine).Name}: {ok}");
            return;
        }
        // "opt:<model>.<property>:<toggle|inc|dec|next|prev|press>"
        if (!action.StartsWith("opt:")) return;
        bool onHost = action.StartsWith("opt:h");
        TermNav? nav = null;
        if (!(onHost ? HostNavs.TryGetValue(lcd, out nav) : TermNavs.TryGetValue(Sk(lcd), out nav)) || nav == null || nav.Block == null) return;
        if (!CanUse(server, nav.Block)) { Answer("Biometrics not recognised"); return; }
        var parts = action[(onHost ? 5 : 4)..].Split(':');
        var idp = parts[0].Split('.', 2);
        if (parts.Length < 2 || idp.Length < 2 || !int.TryParse(idp[0], out int mi) || mi < 0 || mi >= nav.Models.Count) return;
        var m = nav.Models[mi];
        var p = m.GetType().GetProperty(idp[1], BindingFlags.Instance | BindingFlags.Public);
        if (p == null || !Settable(p)) return;
        try
        {
            object? cur = p.GetValue(m), next = null;
            switch (parts[1])
            {
                case "toggle" when cur is bool b: next = !b; break;
                case "press": next = true; break;
                case "next" or "prev" when cur is Enum:
                {
                    var vals = Enum.GetValues(p.PropertyType);
                    int i = Array.IndexOf(vals, cur), n = vals.Length;
                    next = vals.GetValue(((parts[1] == "next" ? i + 1 : i - 1) % n + n) % n);
                    break;
                }
                case "inc" or "dec":
                {
                    double d = Convert.ToDouble(cur);
                    var (min, max) = RangeOf(m, p, d);
                    double step = max > min ? (max - min) / 20 : 1;
                    if (p.PropertyType != typeof(float) && p.PropertyType != typeof(double)) step = Math.Max(1, Math.Round(step));
                    d = Math.Clamp(d + (parts[1] == "inc" ? step : -step), min, max);
                    next = Convert.ChangeType(d, p.PropertyType);
                    break;
                }
            }
            if (next == null) return;
            p.SetValue(m, next);
            Log.Write($"Proof 10: {BlockRow(nav.Block).Name}: {m.GetType().Name}.{p.Name} {cur} -> {next} (now {p.GetValue(m)})");
        }
        catch (Exception ex) { Answer("Change failed - see log"); Log.Write($"Proof 10: setting {action} failed: {ex}"); }
    }
}
