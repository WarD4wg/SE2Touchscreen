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
        var k = (grid, t.Kind + "|" + t.Search + "|" + t.Type + "|" + t.Flags);
        long now = Environment.TickCount64;
        if (GridTileCache.TryGetValue(k, out var c) && now - c.At < every) return c.Data;
        if (GridTileCache.Count > 500) GridTileCache.Clear();
        var d = read();
        GridTileCache[k] = (now, d);
        return d;
    }

    private static List<Entity> GridFunctional(Entity lcd) => (_functionalBlocks ?? new()).Where(e => SameSystemAs(e, lcd)).ToList();

    // proof 32: a SYSTEM = this grid plus every grid joined to it by a rotor, hinge, piston or locked connector.
    // Widgets read the whole system (a docked ship or a rotor arm counts); OS screens / takeover stay per grid.
    private static Dictionary<object, object>? _sysParent;   // grid -> parent grid (union-find), rebuilt each scan
    private static int _sysLinks;

    private static object SysRoot(object g)
    {
        while (_sysParent!.TryGetValue(g, out var p) && !ReferenceEquals(p, g)) g = p;
        return g;
    }

    private static void BuildSystems()
    {
        _sysParent = new();
        _sysLinks = 0;
        foreach (var e in _functionalBlocks ?? new())
        {
            try
            {
                if (Find<Keen.Game2.Simulation.WorldObjects.CubeBlocks.MechanicalBlocks.MechanicalBlockComponent>(e) is not { } m) continue;
                if (m.ConnectedEntity is not { } other) continue;
                var ga = Find<CubeBlockComponent>(e)?.Grid; var gb = Find<CubeBlockComponent>(other)?.Grid;
                if (ga == null || gb == null || ReferenceEquals(ga, gb)) continue;
                object ra = SysRoot(ga), rb = SysRoot(gb);
                if (!ReferenceEquals(ra, rb)) { _sysParent[ra] = rb; _sysLinks++; }
            }
            catch { }
        }
        if (LoggedRes.Add("sys:" + _sysLinks)) Log.Write($"Proof 32: {_sysLinks} grid link(s) (rotors / pistons / connectors) joined into systems");
    }

    private static bool SameSystemAs(Entity a, Entity b)
    {
        var ga = Find<CubeBlockComponent>(a)?.Grid; var gb = Find<CubeBlockComponent>(b)?.Grid;
        if (ga == null || gb == null) return false;
        if (ReferenceEquals(ga, gb)) return true;
        if (_sysParent == null) { if (_functionalBlocks == null) return false; BuildSystems(); }
        return ReferenceEquals(SysRoot(ga), SysRoot(gb));
    }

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

    /// <summary>POWER: generation vs use, battery charge (bar), then generators and batteries.</summary>
    private static InfoTileData PowerTile(Entity lcd, InfoTile t) => SharedTile(lcd, t, t.Has("gauge") ? 500 : 2000, () =>
    {
        double gen = 0, genMax = 0, use = 0, stored = 0, storedMax = 0;
        string unit = "";
        var gens = new List<InfoMachine>();
        var bats = new List<InfoMachine>();
        var users = new List<InfoMachine>();
        int hit = 0;
        foreach (var b in GridFunctional(lcd))
        {
            if (!Matches(b, t, out var row)) continue;
            bool counted = false;
            double bGen = 0, bGenMax = 0, bUse = 0;
            foreach (var f in FlowsOf(b))
            {
                if (!IsPowerName(f.Name)) continue;
                counted = true;
                if (unit == "") unit = f.Unit;
                if (f.Consumer) bUse += f.Cur; else { bGen += f.Cur; bGenMax += f.Max; }
            }
            bool battery = false;
            if (!IsTank(b) && b.Components.OfType<ResourceContainerComponent>().FirstOrDefault() is { } rc)
            {
                double cur = 0, max = 0;
                try { cur = (double)rc.CurrentChargeValue; max = (double)rc.MaxChargeValue; } catch { }
                if (max > 0)
                {
                    battery = true; counted = true;
                    stored += cur; storedMax += max;
                    double f = cur / max;
                    bats.Add(new InfoMachine(row.Name, null, null, f, $"{f * 100:0}%", !row.Functional ? 2 : f < 0.15 ? 1 : 0, BlockId(b), $"{Short(cur)} / {Short(max)}"));
                }
            }
            if (!counted) continue;
            hit++;
            gen += bGen; genMax += bGenMax; use += bUse;
            if (!battery && bGenMax > 0)
            {
                double f = bGen / bGenMax;
                gens.Add(new InfoMachine(row.Name, null, null, f, $"{Short(bGen)} {unit}".Trim(), !row.Functional ? 2 : row.Working ? 0 : 3, BlockId(b), $"{Short(bGen)} / {Short(bGenMax)} {unit}".Trim()));
            }
            if (!battery && bUse > 0)
                users.Add(new InfoMachine(row.Name, null, null, 0, $"{Short(bUse)} {unit}".Trim(), 3, BlockId(b), ""));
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
        return new InfoTileData(hit, storedMax > 0 ? stored / storedMax : 0, new(), rows, new(),
                                $"+{Short(gen)} / -{Short(use)} {unit}".Trim());
    });

    /// <summary>GAS: every tank - oxygen, hydrogen (whatever the tank holds), fill per gas and per tank.</summary>
    private static InfoTileData GasTile(Entity lcd, InfoTile t) => SharedTile(lcd, t, t.Has("gauge") ? 500 : 2000, () =>
    {
        var byGas = new Dictionary<string, (double Cur, double Max)>();
        var rows = new List<InfoMachine>();
        int hit = 0;
        foreach (var b in GridFunctional(lcd))
        {
            if (!IsTank(b) || b.Components.OfType<ResourceContainerComponent>().FirstOrDefault() is not { } rc) continue;
            string gas = ResName(rc).ToUpperInvariant();
            if (t.Type != "" && !gas.Equals(t.Type, StringComparison.OrdinalIgnoreCase)) continue;
            var row = BlockRow(b);
            if (t.Search != "" && !row.Name.Contains(t.Search, StringComparison.OrdinalIgnoreCase)) continue;
            double cur = 0, max = 0;
            try { cur = (double)rc.CurrentChargeValue; max = (double)rc.MaxChargeValue; } catch { }
            var g = byGas.TryGetValue(gas, out var x) ? x : (0, 0);
            byGas[gas] = (g.Cur + cur, g.Max + max);
            double f = max > 0 ? cur / max : 0;
            rows.Add(new InfoMachine(row.Name, null, gas, f, $"{f * 100:0}%", !row.Functional ? 2 : f < 0.1 ? 1 : 0, BlockId(b), $"{Amount(cur)} / {Amount(max)} L"));
            hit++;
        }
        var sums = byGas.OrderBy(k => k.Key).Select(k => new InfoMachine(k.Key, null, null, k.Value.Max > 0 ? k.Value.Cur / k.Value.Max : 0,
            $"{(k.Value.Max > 0 ? k.Value.Cur / k.Value.Max * 100 : 0):0}%", k.Value.Max > 0 && k.Value.Cur / k.Value.Max < 0.1 ? 1 : 0, "sum:" + k.Key,
            $"{Amount(k.Value.Cur)} / {Amount(k.Value.Max)} L")).ToList();
        double tc = byGas.Values.Sum(v => v.Cur), tm = byGas.Values.Sum(v => v.Max);
        var all = sums.Concat(rows.OrderBy(r => r.Product).ThenBy(r => r.Progress)).ToList();
        string summary = string.Join("  ", sums.Select(s => $"{Short1(s.Name)} {s.State}"));
        return new InfoTileData(hit, tm > 0 ? tc / tm : 0, new(), all, byGas.Keys.OrderBy(k => k).ToList(), summary);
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
            case "power": case "gas":
                foreach (var r in rows.Where(r => r.Id.StartsWith("sum:"))) l.Add((r.Name, (float)r.Progress));
                break;
            case "cargo": l.Add(("FILL", (float)d.Fill)); break;
            case "prod": l.Add(("WORKING", rows.Count == 0 ? 0 : rows.Count(r => r.Level == 0) / (float)rows.Count)); break;
            case "damage": l.Add(("INTEGRITY", d.Blocks == 0 ? 1 : 1 - rows.Count(r => r.Level is 1 or 2) / (float)d.Blocks)); break;
        }
        return l;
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
    private static InfoTileData DamageTile(Entity lcd, InfoTile t) => SharedTile(lcd, t, t.Has("gauge") ? 500 : 3000, () =>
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
