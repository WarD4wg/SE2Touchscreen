using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Production.ItemConverters;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.ResourceDistribution.Resources;
using Keen.Game2.Simulation.WorldObjects.Items;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Components;
using SE2Core;
using static Keen.Game2.Simulation.WorldObjects.CubeBlocks.Production.ItemConverters.ItemConverterComponent;

namespace SE2Touchscreen.Game;

/// <summary>
/// Round 4 apps (Rikki 2026-12-08): ALERTS, RESERVES, SHORTAGES, PRODUCTION QUEUE, CARGO MASS. Rows reuse InfoMachine
/// (name, item, product, progress 0..1 or -1 = no bar, state word, level 0 good / 1 warn / 2 bad / 3 muted, id, detail).
/// </summary>
internal static partial class Hooks
{
    private static readonly List<(string Id, double Target)> NoItems = new();

    /// <summary>How long: 2 H 14 M, 35 MIN, 40 S (99+ H past that).</summary>
    private static string Span(double secs) => secs >= 99 * 3600 ? "99+ H" : secs >= 3600 ? $"{(int)(secs / 3600)} H {(int)(secs % 3600 / 60)} M" : secs >= 60 ? $"{(int)(secs / 60)} MIN" : $"{Math.Max(0, (int)secs)} S";

    // ---------------------------------------------------------------- ALERTS

    internal static readonly (string Label, string Flag)[] AlertSources =
        { ("POWER", "nopow"), ("TANKS", "nogas"), ("DAMAGE", "nodmg"), ("MACHINES", "noprod"), ("SHORTAGES", "noquota") };

    /// <summary>ALERTS: everything that needs attention, worst first - low or overloaded power, low tanks, damaged
    /// blocks, machines waiting, items below quota. SHOW chips turn a source off (nopow / nogas / nodmg / noprod / noquota).</summary>
    private static InfoTileData AlertsTile(Session server, Entity lcd, InfoTile t, Dictionary<string, double> quotas)
    {
        var rows = new List<InfoMachine>();
        void Add(string key, string text, string val, int lv, string cat) => rows.Add(new InfoMachine(text, null, cat, -1, val, lv, "al:" + key, cat));
        if (!t.Has("nopow"))
        {
            var p = PowerTile(lcd, new InfoTile("power", 2, 1, "", "", "", NoItems));
            foreach (var r in p.Machines ?? new())
            {
                if (r.Id == "sum:bat" && r.Progress < 0.15) Add("bat", "BATTERIES LOW", r.State, r.Progress < 0.05 ? 2 : 1, "POWER");
                if (r.Id == "sum:use" && r.Level >= 1) Add("use", r.Level == 2 ? "POWER OVERLOAD" : "POWER USE HIGH", r.State, r.Level, "POWER");
            }
        }
        if (!t.Has("nogas"))
        {
            var gt = GasTile(lcd, new InfoTile("gas", 2, 1, "", "", "", NoItems));
            foreach (var r in (gt.Machines ?? new()).Where(r => r.Id.StartsWith("sum:") && r.Level >= 1))
                Add("gas." + InfoTile.Key(r.Name), $"{r.Name} LOW", r.State, r.Progress < 0.03 ? 2 : 1, "TANKS");
        }
        if (!t.Has("nodmg"))
        {
            var dt = DamageTile(lcd, new InfoTile("damage", 2, 1, "", "", "", NoItems));
            var dr = dt.Machines ?? new();
            int broken = dr.Count(r => r.Level == 2), hurt = dr.Count(r => r.Level == 1);
            if (broken > 0) Add("broken", broken == 1 ? $"{dr.First(r => r.Level == 2).Name.ToUpperInvariant()} BROKEN" : $"{broken} BLOCKS BROKEN", "", 2, "DAMAGE");
            if (hurt > 0) Add("hurt", hurt == 1 ? $"{dr.First(r => r.Level == 1).Name.ToUpperInvariant()} DAMAGED" : $"{hurt} BLOCKS DAMAGED", "", 1, "DAMAGE");
        }
        if (!t.Has("noprod"))
        {
            var pt = ProdTile(server, lcd, new InfoTile("prod", 2, 1, "", "", "", NoItems));
            foreach (var r in (pt.Machines ?? new()).Where(r => r.Level is 1 or 2))
                Add("m." + r.Id, r.Name.ToUpperInvariant(), r.State, r.Level, "MACHINES");
        }
        if (!t.Has("noquota"))
        {
            var sh = ShortRows(lcd, quotas);
            int under = sh.Count(r => !r.Id.StartsWith("max."));
            if (under > 0) Add("quota", under == 1 ? $"{sh.First(r => !r.Id.StartsWith("max.")).Name.ToUpperInvariant()} BELOW QUOTA" : $"{under} ITEMS BELOW QUOTA", "", 1, "SHORTAGES");
        }
        rows = rows.OrderByDescending(r => r.Level).ThenBy(r => r.Name).ToList();
        int n = rows.Count;
        if (n == 0) rows.Add(new InfoMachine("ALL SYSTEMS NORMAL", null, "", -1, "", 0, "al:ok", ""));
        return new InfoTileData(n, 0, new(), rows, new(), n == 0 ? "ALL CLEAR" : $"{n} ALERT{(n == 1 ? "" : "S")}");
    }

    // ---------------------------------------------------------------- SHORTAGES

    /// <summary>Items below their grid quota (MIN), and over a MAX (id "max."+item), over the screen's system.</summary>
    private static List<InfoMachine> ShortRows(Entity lcd, Dictionary<string, double> quotas)
    {
        var rows = new List<InfoMachine>();
        if (quotas.Count == 0) return rows;
        var have = Totals(InventoryFor(lcd, null).SelectMany(InventoriesOf)).ToDictionary(p => p.Id, p => p.Amount);
        foreach (var (id, q) in quotas)
        {
            if (q <= 0) continue;
            if (id.StartsWith("max."))
            {
                string it = id[4..];
                double h0 = have.TryGetValue(it, out var a0) ? a0 : 0;
                if (h0 > q) rows.Add(new InfoMachine(NameOfItem(it), it, "OVER", Math.Min(1, q / h0), $"+{Amount(h0 - q)}", 1, id, $"{Amount(h0)} / MAX {Amount(q)}"));
                continue;
            }
            double h = have.TryGetValue(id, out var a) ? a : 0;
            if (h < q) rows.Add(new InfoMachine(NameOfItem(id), id, "SHORT", h / q, $"-{Amount(q - h)}", h <= 0 ? 2 : 1, id, $"{Amount(h)} / {Amount(q)}"));
        }
        return rows.OrderByDescending(r => r.Level).ThenBy(r => r.Progress).ToList();
    }

    /// <summary>SHORTAGES: every item below its quota (worst first) and by how much; items over a MAX after them.</summary>
    private static InfoTileData ShortTile(Entity lcd, InfoTile t, Dictionary<string, double> quotas)
    {
        var rows = ShortRows(lcd, quotas);
        if (t.Has("nomax")) rows = rows.Where(r => !r.Id.StartsWith("max.")).ToList();
        int under = rows.Count(r => !r.Id.StartsWith("max."));
        return new InfoTileData(rows.Count, 0, new(), rows, new(), quotas.Count == 0 ? "NO QUOTAS SET" : under == 0 ? "ALL STOCKED" : $"{under} SHORT");
    }

    // ---------------------------------------------------------------- RESERVES

    /// <summary>RESERVES: how long the batteries and each gas last at the current use (net of what comes in), with the
    /// fill as the bar. Charging / filling: FILLING, and how long to full.</summary>
    private static InfoTileData ReservesTile(Entity lcd, InfoTile t) => SharedTile(lcd, t, 2000, () =>
    {
        double bc = 0, bm = 0, bnet = 0;   // bnet > 0 = draining
        var gas = new SortedDictionary<string, (double Cur, double Max, double Net)>();
        foreach (var b in FunctionalFor(lcd, t))
        {
            if (!Matches(b, t, out _) || b.Components.OfType<ResourceContainerComponent>().FirstOrDefault() is not { } rc) continue;
            double cur = 0, max = 0;
            try { cur = (double)rc.CurrentChargeValue; max = (double)rc.MaxChargeValue; } catch { }
            if (max <= 0) continue;
            double net = 0;
            foreach (var f in FlowsOf(b)) net += f.Consumer ? -f.Cur : f.Cur;
            // by what it holds, not the block's name: electricity = POWER, anything else (H2, O2, H3, diesel, mod
            // resources...) its own row
            string gn = ResName(rc).ToUpperInvariant();
            if (IsPowerName(gn) || gn == "?" && !IsTank(b)) { bc += cur; bm += max; bnet += net; continue; }
            var x = gas.TryGetValue(gn, out var gv) ? gv : (0, 0, 0);
            gas[gn] = (x.Cur + cur, x.Max + max, x.Net + net);
        }
        var rows = new List<InfoMachine>();
        void Row(string key, string name, double cur, double max, double net, double perSec)
        {
            double f = max > 0 ? cur / max : 0;
            string st; int lv;
            if (net > 1e-6) { double s = cur / (net * perSec); st = Span(s); lv = s < 900 ? 2 : s < 3600 ? 1 : 0; }
            else if (net < -1e-6) { st = "FILLING"; lv = 0; }
            else { st = "STEADY"; lv = f < 0.15 ? 1 : 0; }
            string detail = net < -1e-6 ? $"FULL IN {Span((max - cur) / (-net * perSec))}" : $"{f * 100:0}% LEFT";
            rows.Add(new InfoMachine(name, null, null, f, st, lv, "sum:" + key, detail));
        }
        // a battery holds MWh and flows MW (hours), a tank holds L and flows L/s (seconds)
        if (bm > 0 && !t.Has("nopwr")) Row("pwr", "POWER", bc, bm, bnet, 1.0 / 3600);
        foreach (var (gn, v) in gas)
        {
            bool h2 = gn.Contains("HYDRO"), o2 = gn.Contains("OXY");
            if (h2 && t.Has("noh2") || o2 && t.Has("noo2")) continue;
            Row(InfoTile.Key(gn), h2 ? "HYDROGEN" : o2 ? "OXYGEN" : gn, v.Cur, v.Max, v.Net, 1);
        }
        if (LoggedRes.Add("res:" + (Environment.TickCount64 / 60000) + ":" + (HubOf(lcd)?.Name ?? "")))
            Log.Write($"Reserves '{HubOf(lcd)?.Name}': batteries {bc:F3} / {bm:F3}, net out {bnet:F4}; " + string.Join(", ", gas.Select(k => $"{k.Key} {k.Value.Cur:F0} / {k.Value.Max:F0}, net out {k.Value.Net:F3}")));
        var worst = rows.Where(r => r.State is not ("FILLING" or "STEADY")).OrderBy(r => r.Level == 2 ? 0 : r.Level == 1 ? 1 : 2).FirstOrDefault();
        return new InfoTileData(rows.Count, 0, new(), rows, new(), worst != null ? $"{worst.Name} {worst.State}" : rows.Count == 0 ? "NOTHING STORED" : "NOTHING DRAINING");
    });

    // ---------------------------------------------------------------- PRODUCTION QUEUE

    /// <summary>PRODUCTION QUEUE: each machine - what it makes now (or what it waits on), then its queue, indented.</summary>
    private static InfoTileData QueueTile(Session server, Entity lcd, InfoTile t)
    {
        _hubServer = server;
        var rows = new List<InfoMachine>();
        int n = 0;
        var machines = ConvertersFor(lcd, t).Where(e => Matches(e, t, out _)).ToList();
        var counted = CountedOf(lcd, machines, t);   // SELECT: ticked rows only (a ship row brings its machines)
        foreach (var e in machines)
        {
            if (!counted.Contains(e)) continue;
            var row = BlockRow(e);
            n++;
            var job = JobOf(e);
            string problem = "";
            if (e.Data.TryGet<RecipeFailureReasonData>(out var f) && f.FailureReason != FailureReasons.None)
                problem = f.FailureReason.ToString().ToUpperInvariant().Replace(", ", " / ").Replace("MISSINGITEMS", "MISSING ITEMS").Replace("INVENTORYFULL", "OUTPUT FULL").Replace("MISSINGRESOURCE", "NO POWER");
            string id = BlockId(e);
            var (st, lv) = !row.Functional ? ("DAMAGED", 2) : row.Enabled == false ? ("OFF", 3)
                : job.Recipe != null && job.Crafting ? ($"{job.Recipe.ToUpperInvariant()} {job.Progress * 100:0}%", 0)
                : job.Recipe != null || job.Next != null ? (problem != "" ? "WAITING: " + problem : "WAITING", 1) : ("IDLE", 3);
            rows.Add(new InfoMachine(row.Name.ToUpperInvariant(), job.RecipeOut, null, job.Recipe != null && job.Crafting ? job.Progress : -1, st, lv, id, ""));
            var q = new List<(ItemRecipeDefinition Recipe, int Times)>();
            try { q = QueueOf(e); } catch { }
            int k = 0;
            foreach (var (r, times) in q)
            {
                string nm = "?";
                try { nm = r.Outputs.Length > 0 ? r.Outputs[0].Item.DisplayName.EvaluateText() : "?"; } catch { }
                if (k == 0 && job.Recipe != null && nm.Equals(job.Recipe, StringComparison.OrdinalIgnoreCase) && times <= 1) { k++; continue; }   // the job running now
                if (k++ >= 4) break;
                rows.Add(new InfoMachine("  " + nm.ToUpperInvariant(), r.Outputs.Length > 0 ? r.Outputs[0].Item.Guid.ToString() : null, null, -1, $"× {times}", 3, $"{id}.q{k}", ""));
            }
        }
        int busy = rows.Count(r => r.Level == 0 && !r.Name.StartsWith("  "));
        return new InfoTileData(n, 0, new(), rows, new(), $"{busy} / {n} BUSY");
    }

    // ---------------------------------------------------------------- CARGO MASS

    /// <summary>CARGO MASS: what the cargo weighs, the whole ship, what the belly (or main) thrust can lift here and
    /// what is left of it. In space only the masses.</summary>
    private static InfoTileData CargoMassTile(Entity lcd, InfoTile t)
    {
        bool fwd = t.Has("main");
        var (main, _, thrust, mass, g) = LiftOf(lcd, fwd);
        if (main == null) return new InfoTileData(0, 0, new(), new(), new(), "NO GRID");
        double cargo = 0;
        foreach (var b in InventoryFor(lcd, t))
            foreach (var inv in InventoriesOf(b))
                try { cargo += inv.DynamicMass; } catch { }
        double lift = g > 0.01 ? thrust / g : 0, spare = lift - mass;
        var rows = new List<InfoMachine>
        {
            new("CARGO", null, null, lift > 0 ? Math.Min(1, cargo / lift) : -1, Tonnes(cargo), 0, "sum:cargo", ""),
            new("SHIP TOTAL", null, null, lift > 0 ? Math.Min(1, mass / lift) : -1, Tonnes(mass), lift > 0 && mass > lift * 0.9 ? (mass > lift ? 2 : 1) : 0, "sum:mass", ""),
        };
        if (lift > 0)
        {
            rows.Add(new InfoMachine("CAN LIFT", null, null, 1, Tonnes(lift), 0, "sum:lift", fwd ? "MAIN" : "BELLY"));
            rows.Add(new InfoMachine("ROOM LEFT", null, null, Math.Max(0, spare / lift), (spare >= 0 ? "" : "-") + Tonnes(Math.Abs(spare)), spare < 0 ? 2 : spare < lift * 0.1 ? 1 : 0, "sum:spare", ""));
        }
        return new InfoTileData(rows.Count, 0, new(), rows, new(), lift > 0 ? (spare >= 0 ? $"{Tonnes(spare)} LEFT" : "TOO HEAVY") : $"CARGO {Tonnes(cargo)}");
    }
}
