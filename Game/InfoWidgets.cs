using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.ResourceDistribution.Resources;
using Keen.VRage.Core;
using Keen.VRage.DCS.Components;
using SE2Core;

namespace SE2Touchscreen.Game;

/// <summary>
/// Proof 30: POWER, GAS and DAMAGE widgets. Each is read once per grid every couple of seconds and shared by every
/// screen on that grid that shows the same widget settings (a station can have 100+ screens).
/// Rows reuse InfoMachine: name, progress 0..1, state word, level (0 good, 1 warn, 2 bad, 3 muted), id, detail.
/// </summary>
internal static partial class Hooks
{
    private static readonly Dictionary<(object Grid, string Sig), (long At, InfoTileData Data)> GridTileCache = new();

    private static InfoTileData SharedTile(Entity lcd, InfoTile t, long every, Func<InfoTileData> read)
    {
        object grid = (object?)Find<CubeBlockComponent>(lcd)?.Grid ?? lcd;
        var k = (grid, t.Kind + "|" + t.Search + "|" + t.Type + "|" + t.Flags + "|" + string.Join(",", t.Items.Where(z => z.Target > 0).Select(z => z.Id)));   // SELECT ticks change the totals
        long now = Environment.TickCount64;
        if (GridTileCache.TryGetValue(k, out var c) && now - c.At < every) return c.Data;
        if (GridTileCache.Count > 500) GridTileCache.Clear();
        var d = read();
        GridTileCache[k] = (now, d);
        return d;
    }

    /// <summary>Step 1: functional blocks of the screen's system (own grid + permitted sub grids and docked ships), from the hub.</summary>
    private static List<Entity> GridFunctional(Entity lcd) => SystemFunctional(lcd);

    private static readonly HashSet<string> LoggedRes = new();

    /// <summary>A block's resource flows, the way the F menu reads them (IResourceNode.GetResources).</summary>
    private static List<(string Name, string Unit, bool Consumer, double Cur, double Max)> FlowsOf(Entity e)
    {
        var list = new List<(string, string, bool, double, double)>();
        var buf = Keen.VRage.Library.Memory.Buffer.Inline2<ResourceNodeData>("EO_Touchscreen");
        try
        {
            foreach (var c in e.Components)
                if (c is IResourceNode n) n.GetResources(buf);
            foreach (var r in buf)
            {
                string name = "?", unit = "";
                try { name = r.Resource.Name.EvaluateText(); } catch { }
                try { unit = r.Resource.FlowRateUnits.ToString() ?? ""; } catch { }
                double cur = Math.Abs(Num(r.Current)), max = Math.Max(Num(r.CurrentMax), Num(r.TheoreticalMax));
                if (LoggedRes.Add(name + r.IsConsumer)) Log.Write($"Proof 30: resource '{name}' ({(r.IsConsumer ? "use" : "out")}) unit '{unit}', e.g. {BlockRow(e).Name} {cur} / {max}");
                list.Add((name, unit, r.IsConsumer, cur, max));
            }
        }
        finally { ((IDisposable)buf).Dispose(); }
        return list;
    }

    private static bool IsPowerName(string n)
    {
        n = n.ToUpperInvariant();
        return n.Contains("POWER") || n.Contains("ELECTR") || n.Contains("ENERG");
    }

    private static string ResName(ResourceContainerComponent rc)
    {
        try { return rc.ResourceType.Name.EvaluateText(); } catch { return "?"; }
    }

    /// <summary>FIND BY GROUP: one row per block group (its blocks summed: GROUP totals); else one row per block (BLOCK
    /// totals; same names get #2, #3 so each keeps its own colour, menu and graph line). Sorted by name.</summary>
    private static List<(string Id, string Name, List<Entity> Blocks)> ReadUnits(List<Entity> blocks, InfoTile t)
    {
        var units = new List<(string Id, string Name, List<Entity> Blocks)>();
        if (t.Has("fr"))
        {
            var mine = blocks.ToHashSet();
            var byId = new Dictionary<string, (string Name, List<Entity> B)>();
            foreach (var g in blocks.Select(b => Find<CubeBlockComponent>(b)?.Grid).Where(g => g != null).Distinct())
                foreach (var (name, gb) in GroupsOf(g!, t.Search))
                {
                    var hit = gb.Where(mine.Contains).ToList();
                    if (hit.Count == 0) continue;
                    string id = "grp." + InfoTile.Key(name.ToUpperInvariant());
                    if (byId.TryGetValue(id, out var e)) e.B.AddRange(hit.Where(x => !e.B.Contains(x)));
                    else byId[id] = (name, hit);
                }
            units.AddRange(byId.Select(kv => (kv.Key, kv.Value.Name.ToUpperInvariant(), kv.Value.B)));
        }
        else
        {
            var seen = new Dictionary<string, int>();
            foreach (var b in blocks.OrderBy(b => BlockRow(b).Name, StringComparer.OrdinalIgnoreCase))
            {
                string nm = BlockRow(b).Name.ToUpperInvariant();
                seen[nm] = seen.TryGetValue(nm, out var c) ? c + 1 : 1;
                units.Add((BlockId(b), seen[nm] > 1 ? $"{nm} #{seen[nm]}" : nm, new List<Entity> { b }));
            }
        }
        units.Sort((a, c) => string.Compare(a.Name, c.Name, StringComparison.OrdinalIgnoreCase));
        return units;
    }

    /// <summary>SELECT: a row (block or group) counts toward the totals only when ticked.</summary>
    private static bool UnitCounts(string id, InfoTile t) => !t.Has("pick") || t.Kind == "count" || t.Items.Any(z => z.Id == id && z.Target > 0);

    /// <summary>One block's power: stored charge, what it takes in (charging), what it gives out (discharge or
    /// generation) and the most it could give / take.</summary>
    private record struct PowerRead(double Cur, double Max, double In, double InMax, double Out, double OutMax, bool Ok, bool Working, bool Battery, string Unit);

    private static PowerRead? ReadPower(Entity b, TermBlock row, bool needFlow)
    {
        double cur = 0, max = 0, inn = 0, inMax = 0, outp = 0, outMax = 0;
        string unit = "";
        bool battery = false, any = false;
        if (!IsTank(b) && b.Components.OfType<ResourceContainerComponent>().FirstOrDefault() is { } rc)
        {
            try { cur = (double)rc.CurrentChargeValue; max = (double)rc.MaxChargeValue; } catch { }
            battery = max > 0;
        }
        if (needFlow || !battery)
            foreach (var f in FlowsOf(b))
            {
                if (!IsPowerName(f.Name)) continue;
                any = true;
                if (unit == "") unit = f.Unit;
                // ResourceNodeData: a consumer entry carries max(flow, 0), a producer entry max(-flow, 0)
                if (f.Consumer) { inn += f.Cur; inMax += f.Max; } else { outp += f.Cur; outMax += f.Max; }
            }
        if (!battery && !any) return null;
        return new PowerRead(cur, max, inn, inMax, outp, outMax, row.Functional, row.Working, battery, unit);
    }

    /// <summary>POWER: generation vs use, battery charge (bar), then generators and batteries (per group with FIND BY GROUP).</summary>
    private static InfoTileData PowerTile(Entity lcd, InfoTile t) => SharedTile(lcd, t, (t.Has("gauge") || t.Has("number")) ? 500 : 2000, () =>
    {
        double gen = 0, genMax = 0, use = 0, stored = 0, storedMax = 0;
        string unit = "";
        var read = new Dictionary<Entity, PowerRead>();
        foreach (var b in GridFunctional(lcd))
            if (Matches(b, t, out var row) && ReadPower(b, row, true) is { } pr) { read[b] = pr; if (unit == "") unit = pr.Unit; }
        var units = ReadUnits(read.Keys.ToList(), t);
        var counted = new HashSet<Entity>();
        foreach (var u in units) if (UnitCounts(u.Id, t)) counted.UnionWith(u.Blocks);   // SELECT: unticked rows stay out of the sums
        foreach (var b in counted)
        {
            var r = read[b];
            // GENERATING = discharge + generation of the selected blocks vs the most they could give (as the game's grid total)
            use += r.In; gen += r.Out; genMax += r.OutMax;
            if (r.Battery) { stored += r.Cur; storedMax += r.Max; }
        }
        var gens = new List<InfoMachine>();
        var bats = new List<InfoMachine>();
        var users = new List<InfoMachine>();
        foreach (var (id, name, bs) in units)
        {
            var rs = bs.Select(b => read[b]).ToList();
            bool ok = rs.All(r => r.Ok);
            var bt = rs.Where(r => r.Battery).ToList();
            if (bt.Count > 0)
            {
                double cur = bt.Sum(r => r.Cur), max = bt.Sum(r => r.Max), f = cur / max;
                bats.Add(new InfoMachine(name, null, null, f, $"{f * 100:0}%", !ok ? 2 : f < 0.15 ? 1 : 0, id, $"{Short(cur)} / {Short(max)}"));
            }
            var gn = rs.Where(r => !r.Battery).ToList();
            double gOut = gn.Sum(r => r.Out), gMax = gn.Sum(r => r.OutMax), uIn = gn.Sum(r => r.In);
            if (gMax > 0)
                gens.Add(new InfoMachine(name, null, null, gOut / gMax, $"{Short(gOut)} {unit}".Trim(), !ok ? 2 : gn.Any(r => r.Working) ? 0 : 3, id, $"{Short(gOut)} / {Short(gMax)} {unit}".Trim()));
            else if (uIn > 0)
                users.Add(new InfoMachine(name, null, null, 0, $"{Short(uIn)} {unit}".Trim(), 3, id, ""));
        }
        // step 1: check our sums against the game's own grid power totals (logged once a minute per screen grid)
        if (LoggedRes.Add("pw:" + (Environment.TickCount64 / 60000) + ":" + (HubOf(lcd)?.Name ?? "")))
        {
            double av = 0, co = 0; bool any = false;
            foreach (var (g, _) in SystemNow(lcd)) if (GridPower(g) is { } gp) { av += gp.Available; co += gp.Consumed; any = true; }
            Log.Write($"Step 1 hub: power on '{HubOf(lcd)?.Name}' - ours gen {gen:F3} / max {genMax:F3}, use {use:F3}; game's grid totals {(any ? $"available {av:F3}, consumed {co:F3}" : "n/a")}");
        }
        var rows = new List<InfoMachine>();
        double load = genMax > 0 ? use / genMax : 0;
        rows.Add(new InfoMachine("GENERATING", null, null, genMax > 0 ? gen / genMax : 0, $"{Short(gen)} / {Short(genMax)} {unit}".Trim(), 0, "sum:gen"));
        rows.Add(new InfoMachine("USING", null, null, Math.Clamp(load, 0, 1), $"{Short(use)} {unit}".Trim(), load > 0.9 ? 2 : load > 0.7 ? 1 : 0, "sum:use"));
        if (storedMax > 0)
            rows.Add(new InfoMachine("BATTERIES", null, null, stored / storedMax, $"{stored / storedMax * 100:0}%", stored / storedMax < 0.15 ? 1 : 0, "sum:bat", $"{Short(stored)} / {Short(storedMax)}"));
        if (!t.Has("nogen")) rows.AddRange(gens.OrderByDescending(g => g.Progress));
        if (!t.Has("nobat")) rows.AddRange(bats.OrderBy(g => g.Progress));
        if (t.Has("use")) rows.AddRange(users.OrderByDescending(g => g.State));
        return new InfoTileData(read.Count, storedMax > 0 ? stored / storedMax : 0, new(), rows, new(),
                                $"+{Short(gen)} / -{Short(use)} {unit}".Trim());
    });

    /// <summary>C2 BATTERIES: each battery (or group) - READ LEVEL (charge %) or FLOW IN / OUT ("flow": + charging,
    /// - draining). POWER FLOW: every battery and generator - what it gives out (discharge or generation), + when a
    /// battery is charging - and a TOTAL first: the selected blocks' output against the most they could give.</summary>
    private static InfoTileData BatteryTile(Entity lcd, InfoTile t) => SharedTile(lcd, t, (t.Has("gauge") || t.Has("number")) ? 500 : 2000, () =>
    {
        bool flowKind = t.Kind == "flow", flow = flowKind || t.Has("flow");
        var read = new Dictionary<Entity, PowerRead>();
        string unit = "";
        foreach (var b in GridFunctional(lcd))
        {
            if (IsTank(b) || !Matches(b, t, out var row) || ReadPower(b, row, flow) is not { } pr) continue;
            if (!pr.Battery && !(flowKind && pr.OutMax > 0)) continue;   // BATTERIES: batteries only; POWER FLOW: + generators
            read[b] = pr;
            if (unit == "") unit = pr.Unit;
        }
        var rows = new List<InfoMachine>();
        const double eps = 0.0005;
        foreach (var (id, name, bs) in ReadUnits(read.Keys.ToList(), t))
        {
            var rs = bs.Select(b => read[b]).ToList();
            bool ok = rs.All(r => r.Ok);
            double cur = rs.Sum(r => r.Cur), max = rs.Sum(r => r.Max), inn = rs.Sum(r => r.In), inMax = rs.Sum(r => r.InMax), outp = rs.Sum(r => r.Out), outMax = rs.Sum(r => r.OutMax);
            double lvl = max > 0 ? cur / max : 0;
            string lvlTxt = max > 0 ? $"{lvl * 100:0}%" : "";
            if (!flow)
                rows.Add(new InfoMachine(name, null, null, lvl, lvlTxt, !ok ? 2 : lvl < 0.15 ? 1 : 0, id, $"{Short(cur)} / {Short(max)}"));
            else if (!flowKind)
            {
                double net = inn - outp, top = Math.Max(inMax, outMax), frac = top > 0 ? Math.Min(1, Math.Abs(net) / top) : 0;
                string sign = net > eps ? "+" : net < -eps ? "-" : "";
                rows.Add(new InfoMachine(name, null, null, frac, $"{sign}{Short(Math.Abs(net))} {unit}".Trim(), !ok ? 2 : net < 0 ? 1 : 0, id, lvlTxt));
            }
            else if (inn > outp + eps)   // a battery taking power in
                rows.Add(new InfoMachine(name, null, null, inMax > 0 ? Math.Min(1, inn / inMax) : 0, $"+{Short(inn)} {unit}".Trim(), !ok ? 2 : 0, id, lvlTxt != "" ? $"CHARGING  ·  {lvlTxt}" : "CHARGING"));
            else
            {
                double f = outMax > 0 ? Math.Min(1, outp / outMax) : 0;
                rows.Add(new InfoMachine(name, null, null, f, $"{Short(outp)} {unit}".Trim(), !ok ? 2 : f > 0.9 ? 1 : 0, id, $"{Short(outp)} / {Short(outMax)} {unit}".Trim()));
            }
        }
        if (flowKind)
        {
            // TOTAL: discharge + generation of the selected blocks vs the most they could give (each block once, even in two groups)
            var counted = new HashSet<Entity>();
            foreach (var u in ReadUnits(read.Keys.ToList(), t)) if (UnitCounts(u.Id, t)) counted.UnionWith(u.Blocks);
            double sup = counted.Sum(b => read[b].Out), avail = counted.Sum(b => read[b].OutMax), chg = counted.Sum(b => read[b].In);
            double load = avail > 0 ? sup / avail : 0;
            rows.Insert(0, new InfoMachine("TOTAL", null, null, Math.Min(1, load), $"{Short(sup)} / {Short(avail)} {unit}".Trim(), load > 0.9 ? 2 : load > 0.7 ? 1 : 0, "sum:net",
                chg > eps ? $"BATTERIES TAKING +{Short(chg)} {unit}".Trim() : $"{load * 100:0}% OF WHAT THEY CAN GIVE"));
            return new InfoTileData(read.Count, 0, new(), rows, new(), $"{Short(sup)} / {Short(avail)} {unit}".Trim());
        }
        return new InfoTileData(read.Count, 0, new(), rows, new());
    });

    /// <summary>GAS: every tank (or group) - oxygen, hydrogen (whatever the tank holds), fill per gas and per tank.</summary>
    private static InfoTileData GasTile(Entity lcd, InfoTile t) => SharedTile(lcd, t, (t.Has("gauge") || t.Has("number")) ? 500 : 2000, () =>
    {
        var byGas = new Dictionary<string, (double Cur, double Max)>();
        var read = new Dictionary<Entity, (string Gas, double Cur, double Max, bool Ok)>();
        foreach (var b in GridFunctional(lcd))
        {
            if (!IsTank(b) || b.Components.OfType<ResourceContainerComponent>().FirstOrDefault() is not { } rc) continue;
            string gas = ResName(rc).ToUpperInvariant();
            if (t.Type != "" && !gas.Equals(t.Type, StringComparison.OrdinalIgnoreCase)) continue;
            var row = BlockRow(b);
            if (!FindOk(b, t, row)) continue;
            double cur = 0, max = 0;
            try { cur = (double)rc.CurrentChargeValue; max = (double)rc.MaxChargeValue; } catch { }
            read[b] = (gas, cur, max, row.Functional);
        }
        var units = ReadUnits(read.Keys.ToList(), t);
        var counted = new HashSet<Entity>();
        foreach (var u in units) if (UnitCounts(u.Id, t)) counted.UnionWith(u.Blocks);   // SELECT: ticked rows only
        foreach (var b in counted)
        {
            var r = read[b];
            var g = byGas.TryGetValue(r.Gas, out var x) ? x : (0, 0);
            byGas[r.Gas] = (g.Cur + r.Cur, g.Max + r.Max);
        }
        var rows = new List<InfoMachine>();
        foreach (var (id, name, bs) in units)
        {
            var rs = bs.Select(b => read[b]).ToList();
            string gas = rs.Select(r => r.Gas).Distinct().Count() == 1 ? rs[0].Gas : "MIXED";
            double cur = rs.Sum(r => r.Cur), max = rs.Sum(r => r.Max), f = max > 0 ? cur / max : 0;
            rows.Add(new InfoMachine(name, null, gas, f, $"{f * 100:0}%", rs.Any(r => !r.Ok) ? 2 : f < 0.1 ? 1 : 0, id, $"{Amount(cur)} / {Amount(max)} L"));
        }
        var sums = byGas.OrderBy(k => k.Key).Select(k => new InfoMachine(k.Key, null, null, k.Value.Max > 0 ? k.Value.Cur / k.Value.Max : 0,
            $"{(k.Value.Max > 0 ? k.Value.Cur / k.Value.Max * 100 : 0):0}%", k.Value.Max > 0 && k.Value.Cur / k.Value.Max < 0.1 ? 1 : 0, "sum:" + k.Key,
            $"{Amount(k.Value.Cur)} / {Amount(k.Value.Max)} L")).ToList();
        double tc = byGas.Values.Sum(v => v.Cur), tm = byGas.Values.Sum(v => v.Max);
        var all = sums.Concat(rows.OrderBy(r => r.Product).ThenBy(r => r.Progress)).ToList();
        string summary = string.Join("  ", sums.Select(s => $"{Short1(s.Name)} {s.State}"));
        return new InfoTileData(read.Count, tm > 0 ? tc / tm : 0, new(), all, byGas.Keys.OrderBy(k => k).ToList(), summary);
    });

    // ---- proof 31: history for GRAPH widgets - one sample every 10 s, last 15 minutes, shared per grid + widget ----

    // proof 31b: one sample every 2 s, one hour kept; a graph gets its window (LIVE 2 min / 15 min / 1 h) cut to <= 120 points
    private const long HistSampleMs = 2000;
    private const int HistKeep = 1800;
    internal const int GraphPoints = 120;
    internal static int RangeSamples(InfoTile t) => t.Has("rlive") ? 60 : t.Has("r1h") ? 1800 : 450;
    internal static string RangeLabel(InfoTile t) => t.Has("rlive") ? "-2 MIN" : t.Has("r1h") ? "-1 H" : "-15 MIN";
    private static readonly Dictionary<(object Grid, string Key), (long Last, List<(string Name, List<float> Vals)> S)> Hist = new();

    /// <summary>The values a widget graphs / shows as gauges (fractions 0..1, except DAMAGE: a count).</summary>
    internal static List<(string Name, float Val)> ChartValues(string kind, InfoTileData d)
    {
        var l = new List<(string, float)>();
        var rows = d.Machines ?? new();
        switch (kind)
        {
            case "power": case "twr": case "flight": case "reserves": case "cmass":
                foreach (var r in rows.Where(r => r.Id.StartsWith("sum:"))) l.Add((r.Name, (float)Math.Max(0, r.Progress)));
                break;
            case "short":
                foreach (var r in rows.Take(15)) l.Add((r.Name.ToUpperInvariant(), (float)Math.Max(0, r.Progress)));
                break;
            case "never":
                foreach (var r in rows.Where(r => r.Id.StartsWith("sum:"))) l.Add((r.Name, (float)r.Progress));
                break;
            case "gas": case "gasprod":
            {
                // the total per gas, then each tank / maker (or group); same names get #2, #3
                foreach (var r in rows.Where(r => r.Id.StartsWith("sum:"))) l.Add((r.Name, (float)r.Progress));
                var seenG = new Dictionary<string, int>();
                foreach (var r in rows.Where(r => !r.Id.StartsWith("sum:")).Take(15))
                {
                    string nm = r.Name.ToUpperInvariant();
                    seenG[nm] = seenG.TryGetValue(nm, out var c) ? c + 1 : 1;
                    l.Add((seenG[nm] > 1 ? $"{nm} #{seenG[nm]}" : nm, (float)Math.Max(0, r.Progress)));
                }
                break;
            }
            case "cargo":
                // the total, then each container (same names get #2, #3 so each keeps its own colour / history)
                l.Add(("TOTAL", (float)d.Fill));
                var seen = new Dictionary<string, int>();
                foreach (var r in rows.Where(r => !r.Id.StartsWith("sum:")).Take(15))
                {
                    string nm = r.Name.ToUpperInvariant();
                    seen[nm] = seen.TryGetValue(nm, out var c) ? c + 1 : 1;
                    l.Add((seen[nm] > 1 ? $"{nm} #{seen[nm]}" : nm, (float)r.Progress));
                }
                break;
            case "battery": case "flow":
                foreach (var r in rows) l.Add((r.Name, (float)r.Progress));
                break;
            case "docked":   // each ship's POWER, HYDROGEN and OXYGEN (the ones with a fill), named "SHIP VALUE"
                foreach (var r in rows.Where(r => r.Progress >= 0 && r.Id.Count(c => c == '.') >= 2)) l.Add(($"{r.Product} {r.Name.Trim()}", (float)r.Progress));
                break;
            case "prod": l.Add(("WORKING", rows.Count == 0 ? 0 : rows.Count(r => r.Level == 0) / (float)rows.Count)); break;
            case "damage": l.Add(("INTEGRITY", d.Blocks == 0 ? 1 : 1 - rows.Count(r => r.Level is 1 or 2) / (float)d.Blocks)); break;
        }
        return l;
    }

    /// <summary>The chart values a widget draws: its ChartValues less the ones hidden from its menu (HIDE THIS VALUE
    /// hides the value's row id, or its name when it has no row - the cargo TOTAL).</summary>
    internal static List<(string Name, float Val)> ShownValues(InfoTile t, InfoTileData d)
    {
        var rows = d.Machines ?? new();
        bool Hid(string id) => t.Items.Any(z => z.Id == id && z.Target < 0);
        return ChartValues(t.Kind, d).Where(v =>
        {
            var r = rows.FirstOrDefault(r => (r.Id.StartsWith("sum:") || t.Kind is "battery" or "flow" or "docked") && r.Name == v.Name)
                 ?? (t.Kind is "cargo" or "gas" or "gasprod" ? rows.FirstOrDefault(r => !r.Id.StartsWith("sum:") && r.Name.ToUpperInvariant() == v.Name) : null);
            return !Hid(InfoTile.Key(v.Name)) && !(r != null && Hid(r.Id));
        }).ToList();
    }

    private static List<(string, float[])> RecordHistory(Entity lcd, InfoTile t, InfoTileData d)
    {
        object grid = (object?)Find<CubeBlockComponent>(lcd)?.Grid ?? lcd;
        var k = (grid, t.Kind + "|" + t.Search + "|" + t.Type);
        long now = Environment.TickCount64;
        if (!Hist.TryGetValue(k, out var h)) { if (Hist.Count > 300) Hist.Clear(); h = (0, new()); }
        if (now - h.Last >= HistSampleMs)
        {
            foreach (var (name, val) in ChartValues(t.Kind, d))
            {
                var s = h.S.FirstOrDefault(x => x.Name == name);
                if (s.Vals == null) { s = (name, new List<float>()); h.S.Add(s); }
                s.Vals.Add(val);
                if (s.Vals.Count > HistKeep) s.Vals.RemoveRange(0, s.Vals.Count - HistKeep);
            }
            h.Last = now;
            Hist[k] = h;
        }
        if (!t.Has("graph")) return new();   // only graphs need the history on screen
        int want = RangeSamples(t);
        return h.S.Select(s =>
        {
            int from = Math.Max(0, s.Vals.Count - want), n = s.Vals.Count - from;
            int step = Math.Max(1, (int)Math.Ceiling(want / (double)GraphPoints));
            var outv = new List<float>();
            for (int j = from + (n - 1) % step; j < s.Vals.Count; j += step) outv.Add(s.Vals[j]);   // last point is always "now"
            return (s.Name, outv.ToArray());
        }).ToList();
    }

    private static string Short1(string gas) => gas.Contains("HYDRO") ? "H2" : gas.Contains("OXY") ? "O2" : gas.Length > 6 ? gas[..6] : gas;

    /// <summary>DAMAGE: damaged / unfinished blocks, worst first (with OFF: also blocks that are off or not working).</summary>
    private static InfoTileData DamageTile(Entity lcd, InfoTile t) => SharedTile(lcd, t, (t.Has("gauge") || t.Has("number")) ? 500 : 3000, () =>
    {
        var rows = new List<InfoMachine>();
        var blocks = GridFunctional(lcd);
        foreach (var b in blocks)
        {
            if (!Matches(b, t, out var row)) continue;
            double hp = 1;
            try { if (Find<CubeBlockComponent>(b) is { } cb) hp = cb.EffectiveBuildProgress; } catch { }
            bool damaged = hp < 0.995 || !row.Functional;
            bool off = row.Enabled == false || !row.Working;
            if (!damaged && !(t.Has("off") && off)) continue;
            string state = !row.Functional ? "BROKEN" : damaged ? $"{hp * 100:0}%" : row.Enabled == false ? "OFF" : "NOT WORKING";
            rows.Add(new InfoMachine(row.Name, null, null, hp, state, !row.Functional ? 2 : damaged ? 1 : 3, BlockId(b), row.Type));
        }
        rows.Sort((a, b) => a.Level != b.Level ? (a.Level == 2 ? -1 : b.Level == 2 ? 1 : a.Level.CompareTo(b.Level)) : a.Progress.CompareTo(b.Progress));
        int bad = rows.Count(r => r.Level <= 2 && r.Level >= 1);
        var types = blocks.Select(b => BlockRow(b).Type).Where(x => x != "").Distinct().OrderBy(x => x).ToList();
        return new InfoTileData(blocks.Count, 0, new(), rows, types, bad == 0 ? "ALL SYSTEMS NOMINAL" : $"{bad} DAMAGED");
    });
}
