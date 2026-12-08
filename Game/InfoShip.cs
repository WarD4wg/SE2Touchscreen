using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Production.ItemConverters;
using Keen.Game2.Simulation.WorldObjects.Shared.Movement;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Core.Game.GameSystems.Gravity;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Physics.Data;
using SE2Core;

namespace SE2Touchscreen.Game;

/// <summary>
/// C3 THRUST RATIOS (from the mockup): can the ship lift off here? LIFT RATIO = thrust / hover, HOVER = the thrust
/// needed to hang still (mass x gravity). Thrust is the game's own grid totals (MaxThrustData, newtons per direction
/// of the grid), summed over the screen's system and turned to the cockpit's UP (BELLY) or FORWARD (MAIN, flag "main").
/// Rows (ids sum:...) - SHOW flags: noratio / nothr / nohov / nospare (on by default), smass / scargo / sgrav (off).
/// </summary>
internal static partial class Hooks
{
    internal static readonly (string Id, string Label, string Flag, bool Default)[] TwrMetrics =
    {
        ("ratio", "LIFT RATIO", "noratio", true), ("thr", "THRUST", "nothr", true), ("hov", "HOVER", "nohov", true),
        ("spare", "SPARE LIFT", "nospare", true), ("mass", "MASS", "smass", false), ("cargo", "MAX EXTRA CARGO", "scargo", false),
        ("grav", "GRAVITY", "sgrav", false),
    };

    internal static bool TwrShows(InfoTile t, (string Id, string Label, string Flag, bool Default) m) => m.Default ? !t.Has(m.Flag) : t.Has(m.Flag);

    private static string Force(double n) => n >= 1e6 ? $"{n / 1e6:0.00} MN" : n >= 1e3 ? $"{n / 1e3:0.0} kN" : $"{n:0} N";
    private static string Tonnes(double kg) => kg >= 1e6 ? $"{kg / 1e6:0.0} KT" : $"{kg / 1000:0.0} T";

    /// <summary>The ship's thrust along the cockpit's UP (or FORWARD), its mass and gravity, summed over the screen's
    /// system (sub grids may be turned: each direction counts by how much it points the wanted way).</summary>
    private static (HubGrid? Main, Entity Ref, double Thrust, double Mass, double G) LiftOf(Entity lcd, bool fwd)
    {
        var sys = SystemNow(lcd);
        var main = sys.FirstOrDefault(s => s.L == Link.Main).G;
        if (main == null) return (null, lcd, 0, 0, 0);
        Entity refB = IsCockpit(lcd) ? lcd : main.Functional.FirstOrDefault(IsCockpit) ?? lcd;
        double thrust = 0, mass = 0, g = 0;
        try
        {
            var cb = Find<CubeBlockComponent>(refB)!;
            var dirB = fwd ? cb.BlockOrientation.Forward : cb.BlockOrientation.Up;
            Vector3 want = WorldTransform.TransformDirection(dirB.GetVector(), main.Grid.Entity.Data.GetWorldTransform());
            foreach (var (hg, _) in sys)
            {
                var ge = hg.Grid.Entity;
                if (ge.Data.TryGet<RigidBodyMassProperties>(out var mp)) mass += mp.Mass;
                if (g == 0 && ge.Data.TryGet<GravityEffectData>(out var gd)) g = gd.GravitySum.Length();
                if (!ge.Data.TryGet<MaxThrustData>(out var mt)) continue;
                var wt = ge.Data.GetWorldTransform();
                var reg = mt.Regular;
                foreach (var d in Enum.GetValues<Base6Directions.Direction>())
                {
                    float val;
                    try { val = reg.GetDirectionValue(d); } catch { continue; }
                    float along = Vector3.Dot(WorldTransform.TransformDirection(d.GetVector(), wt), want);
                    if (along > 0.01f) thrust += Math.Abs(val) * along;
                }
            }
        }
        catch (Exception ex)
        {
            if (LoggedRes.Add("twr")) Log.Write($"C3 thrust ratios: read failed: {ex.GetType().Name}: {ex.Message}");
        }
        return (main, refB, thrust, mass, g);
    }

    private static InfoTileData TwrTile(Entity lcd, InfoTile t)
    {
        var sys = SystemNow(lcd);
        bool fwd = t.Has("main");
        var (main, refB, thrust, mass, g) = LiftOf(lcd, fwd);
        if (main == null) return new InfoTileData(0, 0, new(), new(), new(), "NO GRID");
        double hov = mass * g, ratio = hov > 0 ? thrust / hov : 0, spare = thrust - hov;
        double liftKg = g > 0 ? thrust / g : 0, extraKg = Math.Max(0, liftKg - mass);
        if (LoggedRes.Add("twr:" + (Environment.TickCount64 / 60000) + ":" + main.Name))
            Log.Write($"C3 thrust ratios '{main.Name}' ({(fwd ? "MAIN" : "BELLY")}, ref '{BlockRow(refB).Name}'): thrust {thrust:F0} N, mass {mass:F0} kg, gravity {g:F2} m/s2, ratio {ratio:F2}");
        string src = fwd ? "MAIN" : "BELLY";
        var rows = new List<InfoMachine>();
        foreach (var m in TwrMetrics)
        {
            if (!TwrShows(t, m)) continue;
            (double p, string s, int lv) v = m.Id switch
            {
                "ratio" => (Math.Min(1, ratio / 3), g <= 0.01 ? "NO GRAVITY" : $"{ratio:0.00} ×", g <= 0.01 ? 0 : ratio < 1 ? 2 : ratio < 1.2 ? 1 : 0),
                "thr" => (thrust > 0 ? Math.Min(1, hov / thrust) : 0, Force(thrust), thrust <= 0 ? 2 : 0),
                "hov" => (thrust > 0 ? Math.Min(1, hov / thrust) : 1, Force(hov), hov > thrust ? 2 : hov > thrust * 0.8 ? 1 : 0),
                "spare" => (thrust > 0 ? Math.Max(0, spare / thrust) : 0, (spare >= 0 ? "+" : "-") + Force(Math.Abs(spare)), spare < 0 ? 2 : 0),
                "mass" => (liftKg > 0 ? Math.Min(1, mass / liftKg) : 1, Tonnes(mass), liftKg > 0 && mass > liftKg ? 2 : 0),
                "cargo" => (liftKg > 0 ? extraKg / liftKg : 0, Tonnes(extraKg), extraKg <= 0 ? 2 : 0),
                _ => (Math.Min(1, g / 9.81 / 2), $"{g / 9.81:0.00} G", 0),
            };
            rows.Add(new InfoMachine(m.Label, null, src, v.p, v.s, v.lv, "sum:" + m.Id, src));
        }
        return new InfoTileData(sys.Count, 0, new(), rows, new(), g <= 0.01 ? $"NO GRAVITY  ·  {src}" : $"{ratio:0.00} ×  ·  {src}");
    }

    /// <summary>C3 GAS PRODUCTION: what each gas maker (O2 / H2 generator ...) gives out now against its most, per block
    /// or per group (FIND BY GROUP), with a total per gas first (sum:GAS, selected rows only).</summary>
    private static InfoTileData GasProdTile(Entity lcd, InfoTile t) => SharedTile(lcd, t, (t.Has("gauge") || t.Has("number")) ? 500 : 2000, () =>
    {
        var read = new Dictionary<Entity, List<(string Gas, string Unit, double Out, double Max)>>();
        var ok = new Dictionary<Entity, (bool Ok, bool Working)>();
        foreach (var b in GridFunctional(lcd))
        {
            if (IsTank(b) || !Matches(b, t, out var row)) continue;
            var outs = FlowsOf(b).Where(f => !f.Consumer && !IsPowerName(f.Name)).GroupBy(f => f.Name.ToUpperInvariant())
                .Select(gr => (gr.Key, gr.First().Unit, gr.Sum(f => f.Cur), gr.Sum(f => f.Max))).ToList();
            if (outs.Count == 0) continue;
            read[b] = outs;
            ok[b] = (row.Functional, row.Working);
        }
        var units = ReadUnits(read.Keys.ToList(), t);
        var counted = new HashSet<Entity>();
        foreach (var u in units) if (UnitCounts(u.Id, t)) counted.UnionWith(u.Blocks);
        var byGas = new SortedDictionary<string, (string Unit, double Out, double Max)>();
        foreach (var b in counted)
            foreach (var (gas, unit, o, m) in read[b])
            {
                var x = byGas.TryGetValue(gas, out var v) ? v : (unit, 0, 0);
                byGas[gas] = (x.Unit, x.Out + o, x.Max + m);
            }
        var rows = byGas.Select(k => new InfoMachine(k.Key, null, null, k.Value.Max > 0 ? Math.Min(1, k.Value.Out / k.Value.Max) : 0,
            $"{Amount(k.Value.Out)} {k.Value.Unit}".Trim(), k.Value.Out <= 0 ? 3 : 0, "sum:" + k.Key, $"{Amount(k.Value.Out)} / {Amount(k.Value.Max)} {k.Value.Unit}".Trim())).ToList();
        foreach (var (id, name, bs) in units)
        {
            var all = bs.SelectMany(b => read[b]).ToList();
            double o = all.Sum(f => f.Out), m = all.Sum(f => f.Max);
            string unit = all.FirstOrDefault().Unit ?? "", gases = string.Join(" + ", all.Select(f => Short1(f.Gas)).Distinct());
            bool working = bs.Any(b => ok[b].Working), broken = bs.Any(b => !ok[b].Ok);
            rows.Add(new InfoMachine(name, null, gases, m > 0 ? Math.Min(1, o / m) : 0, o > 0 ? $"{Amount(o)} {unit}".Trim() : working ? "IDLE" : "OFF",
                broken ? 2 : o > 0 ? 0 : 3, id, $"{gases}  ·  {Amount(o)} / {Amount(m)} {unit}".Trim()));
        }
        return new InfoTileData(read.Count, 0, new(), rows, byGas.Keys.ToList(), string.Join("  ", byGas.Select(k => $"{Short1(k.Key)} {Amount(k.Value.Out)}")));
    });

    /// <summary>C3 BLOCK MONITOR: any block in detail - SHOW (flags): ON / OFF and JOB on by default (nomon / nojob),
    /// MODE, ITEMS and POWER off (smode / sitems / spow). The bar is the job's progress when there is one.</summary>
    internal static readonly (string Label, string Flag, bool Default)[] MonFields =
        { ("ON / OFF", "nomon", true), ("MODE", "smode", false), ("ITEMS", "sitems", false), ("JOB", "nojob", true), ("POWER", "spow", false) };

    private static InfoTileData MonitorTile(Entity lcd, InfoTile t)
    {
        bool On(string flag) => MonFields.First(f => f.Flag == flag) is var f && (f.Default ? !t.Has(flag) : t.Has(flag));
        var rows = new List<InfoMachine>();
        var blocks = GridFunctional(lcd).Where(b => Matches(b, t, out _)).ToList();
        foreach (var (id, name, bs) in ReadUnits(blocks, t))
        {
            var b = bs[0];   // a group shows its first block's details with the group's name
            var row = BlockRow(b);
            var parts = new List<string>();
            double? bar = null;
            int lv = !row.Functional ? 2 : row.Enabled == false ? 3 : row.Working ? 0 : 1;
            if (On("nomon")) parts.Add(!row.Functional ? "BROKEN" : row.Enabled == false ? "OFF" : row.Working ? "ON" : "NOT WORKING");
            if (On("smode"))
            {
                foreach (var k in new[] { "door", "conn", "battmode", "tankmode" })
                    if (ControlFits(b, k)) { parts.Add(ControlState(b, k).State); break; }
            }
            if (On("sitems"))
            {
                double n = 0;
                foreach (var inv in InventoriesOf(b)) foreach (var st in inv.Items) n += (double)st.Amount;
                if (InventoriesOf(b).Any()) parts.Add($"ITEMS {Amount(n)}");
            }
            if (On("nojob") && Find<ItemConverterComponent>(b) != null)
            {
                try
                {
                    var j = JobOf(b);
                    if (j.Recipe != null) { parts.Add($"JOB {j.Progress * 100:0}%"); bar = j.Progress; }
                    else parts.Add("NO JOB");
                }
                catch { }
            }
            if (On("spow"))
            {
                double use = FlowsOf(b).Where(f => f.Consumer && IsPowerName(f.Name)).Sum(f => f.Cur);
                string unit = FlowsOf(b).FirstOrDefault(f => IsPowerName(f.Name)).Unit ?? "";
                parts.Add($"{Short(use)} {unit}".Trim());
            }
            rows.Add(new InfoMachine(name, null, null, bar ?? -1, string.Join("  ·  ", parts), lv, id, BlockMeta(b)));
        }
        return new InfoTileData(blocks.Count, 0, new(), rows, new());
    }

    /// <summary>C3 FLIGHT STATUS: SPEED, VERTICAL (up + / down -, in gravity), MASS, THRUST and ACCEL (forward: the
    /// cockpit's MAIN), on by default (flags nospd / novert / nomass / nothrust / noacc); GRAVITY off (sgravf).
    /// Speed is the screen grid's body velocity; thrust and mass are summed over the system like THRUST RATIOS.</summary>
    internal static readonly (string Id, string Label, string Flag, bool Default)[] FlightMetrics =
    {
        ("spd", "SPEED", "nospd", true), ("vert", "VERTICAL", "novert", true), ("mass", "MASS", "nomass", true),
        ("thr", "THRUST", "nothrust", true), ("acc", "ACCEL", "noacc", true), ("grav", "GRAVITY", "sgravf", false),
    };

    private static InfoTileData FlightTile(Entity lcd, InfoTile t)
    {
        var sys = SystemNow(lcd);
        var main = sys.FirstOrDefault(s => s.L == Link.Main).G;
        if (main == null) return new InfoTileData(0, 0, new(), new(), new(), "NO GRID");
        Entity refB = IsCockpit(lcd) ? lcd : main.Functional.FirstOrDefault(IsCockpit) ?? lcd;
        double thrust = 0, mass = 0, speed = 0, vert = 0, g = 0;
        try
        {
            var cb = Find<CubeBlockComponent>(refB)!;
            var mwt = main.Grid.Entity.Data.GetWorldTransform();
            Vector3 want = WorldTransform.TransformDirection(cb.BlockOrientation.Forward.GetVector(), mwt);
            Vector3 gv = Vector3.Zero, vel = Vector3.Zero;
            if (main.Grid.Entity.Data.TryGet<RigidBodyData>(out var rb)) vel = rb.LinearVelocity;
            foreach (var (hg, _) in sys)
            {
                var ge = hg.Grid.Entity;
                if (ge.Data.TryGet<RigidBodyMassProperties>(out var mp)) mass += mp.Mass;
                if (gv == Vector3.Zero && ge.Data.TryGet<GravityEffectData>(out var gd)) gv = gd.GravitySum;
                if (!ge.Data.TryGet<MaxThrustData>(out var mt)) continue;
                var wt = ge.Data.GetWorldTransform();
                var reg = mt.Regular;
                foreach (var d in Enum.GetValues<Base6Directions.Direction>())
                {
                    float val;
                    try { val = reg.GetDirectionValue(d); } catch { continue; }
                    float along = Vector3.Dot(WorldTransform.TransformDirection(d.GetVector(), wt), want);
                    if (along > 0.01f) thrust += Math.Abs(val) * along;
                }
            }
            speed = vel.Length();
            g = gv.Length();
            if (g > 0.01) vert = -Vector3.Dot(vel, gv) / g;   // up = against gravity
        }
        catch (Exception ex)
        {
            if (LoggedRes.Add("flight")) Log.Write($"C3 flight status: read failed: {ex.GetType().Name}: {ex.Message}");
        }
        double acc = mass > 0 ? thrust / mass : 0;
        if (LoggedRes.Add("flt:" + (Environment.TickCount64 / 60000) + ":" + main.Name))
            Log.Write($"C3 flight status '{main.Name}': speed {speed:F1} m/s, vertical {vert:F1}, mass {mass:F0} kg, forward thrust {thrust:F0} N, gravity {g:F2}");
        var rows = new List<InfoMachine>();
        foreach (var m in FlightMetrics)
        {
            if (!(m.Default ? !t.Has(m.Flag) : t.Has(m.Flag))) continue;
            if (m.Id == "vert" && g <= 0.01) continue;   // no up or down in space
            (double p, string s, int lv) v = m.Id switch
            {
                "spd" => (Math.Min(1, speed / 100), $"{speed:0.0} M/S", 0),
                "vert" => (Math.Min(1, Math.Abs(vert) / 50), $"{(vert >= 0 ? "+" : "-")}{Math.Abs(vert):0.0} M/S", vert < -10 ? 1 : 0),
                "mass" => (0, Tonnes(mass), 0),
                "thr" => (0, Force(thrust), thrust <= 0 ? 2 : 0),
                "acc" => (Math.Min(1, acc / 20), $"{acc:0.0} M/S/S", 0),
                _ => (Math.Min(1, g / 9.81 / 2), $"{g / 9.81:0.00} G", 0),
            };
            rows.Add(new InfoMachine(m.Label, null, null, v.p, v.s, v.lv, "sum:" + m.Id, ""));
        }
        return new InfoTileData(sys.Count, 0, new(), rows, new(), $"{speed:0} M/S");
    }
}
