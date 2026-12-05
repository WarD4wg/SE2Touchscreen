using Keen.Game2.Simulation.GameSystems.Ownership;
using Keen.Game2.Simulation.WorldObjects.Characters;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Lcd;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Systems;
using SE2Core;

namespace SE2Touchscreen.Game;

/// <summary>
/// Time clock prototype (LCD Content "Themed: Time Clock"): clock in, clock out, get paid rate x minutes from the
/// screen's payroll float into your credits - the vending machine's credit plumbing. Walking away ends the shift.
/// State lives in the surface's (unused) Text field, so it saves with the world. Local player only (like vending).
/// </summary>
internal static partial class Hooks
{
    private sealed class ClockData
    {
        public const string Header = "EO_TIMECLOCK v1";
        public int Rate = 2;          // credits per minute
        public int Float;             // payroll credits held by the clock
        public long StartTicks;       // UTC ticks when the local player clocked in, 0 = off shift
        public string Last = "";      // last shift summary

        public static ClockData Parse(string? text)
        {
            var d = new ClockData();
            if (text == null || !text.StartsWith(Header)) return d;
            foreach (var line in text.Split('\n'))
            {
                int eq = line.IndexOf('=');
                if (eq < 0) continue;
                string k = line[..eq].Trim(), v = line[(eq + 1)..].Trim();
                switch (k)
                {
                    case "rate": int.TryParse(v, out d.Rate); break;
                    case "float": int.TryParse(v, out d.Float); break;
                    case "start": long.TryParse(v, out d.StartTicks); break;
                    case "last": d.Last = v; break;
                }
            }
            d.Rate = Math.Clamp(d.Rate, 1, 100);
            return d;
        }

        public string Serialize() => $"{Header}\nrate={Rate}\nfloat={Float}\nstart={StartTicks}\nlast={Last}\n";

        public int Seconds => StartTicks == 0 ? 0 : (int)Math.Max(0, (DateTime.UtcNow.Ticks - StartTicks) / TimeSpan.TicksPerSecond);
        public int PaidMinutes => Math.Min(Seconds / 60, Math.Max(1, Tuning.Current.ClockMaxMinutes));
        public int Earned => PaidMinutes * Rate;
    }

    private static void SaveClock(LcdMultiPanelComponent lcd, int surface, ClockData d)
    {
        var state = lcd.GetSurfaceState(surface);
        state.Text = d.Serialize();
        lcd.SetSurfaceState(surface, in state);
    }

    /// <summary>The local player's character position, if it is in this world.</summary>
    private static Vector3D? LocalCharacterPos(Session server)
    {
        if (_localIdentity is not { } me) return null;
        foreach (var ch in server.GetEntitiesOfType<CharacterComponent>())
            if (Find<OwnershipComponent>(ch) is { } o && (long)o.Owner == (long)me) return ch.Data.GetWorldTransform().Position;
        return null;
    }

    /// <summary>Server scan: auto clock-out when the player walked away, then the screen's state.</summary>
    private static ClockInfo ClockScan(Session server, Entity e, LcdMultiPanelComponent lcd, int surface)
    {
        var d = ClockData.Parse(lcd.GetSurfaceState(surface).Text);
        if (d.StartTicks != 0 && LocalCharacterPos(server) is { } p)
        {
            double r = Tuning.Current.ClockRange;
            if ((p - e.Data.GetWorldTransform().Position).LengthSquared() > r * r)
            {
                string paid = ClockOut(server, d, "auto: left area");
                SaveClock(lcd, surface, d);
                AnyScreen.SetStatus("Shift ended - you left the area. " + paid);
            }
        }
        return new ClockInfo(d.StartTicks != 0, d.Seconds, d.Rate, d.Earned, d.Float, BalanceOf(server), CanAdmin(e), d.Last);
    }

    /// <summary>End the shift and pay what the float covers. Returns a short result for the status line.</summary>
    private static string ClockOut(Session server, ClockData d, string why)
    {
        int mins = d.PaidMinutes, owed = d.Earned;
        var credits = CreditsOf(server);
        int paid = credits == null ? 0 : Math.Min(owed, d.Float);
        if (paid > 0) { d.Float -= paid; credits!.ModifyCredits(paid); }
        d.StartTicks = 0;
        d.Last = $"{mins} MIN - PAID {paid} CR" + (paid < owed ? $" (FLOAT SHORT {owed - paid})" : "") + (why != "" ? $" [{why}]" : "");
        Log.Write($"Time clock: shift ended ({why}), {mins} min, owed {owed}, paid {paid}, float now {d.Float}.");
        return paid < owed ? $"Paid {paid} CR - float short {owed - paid}" : $"Paid {paid} CR";
    }

    private static void HandleClock(Session server, Entity e, string action)
    {
        if (TaggedSurface(e) is not { } ts || (byte)ts.Lcd.GetSurfaceState(ts.Surface).Content != Skins.Clock) { AnyScreen.SetStatus("Not a time clock"); return; }
        var d = ClockData.Parse(ts.Lcd.GetSurfaceState(ts.Surface).Text);
        switch (action)
        {
            case "punch":
                if (d.StartTicks == 0) { d.StartTicks = DateTime.UtcNow.Ticks; AnyScreen.SetStatus("Clocked in"); Log.Write("Time clock: clocked in."); }
                else AnyScreen.SetStatus(ClockOut(server, d, ""));
                break;
            case "rate+":
            case "rate-":
                if (!CanAdmin(e)) { AnyScreen.SetStatus("Owner only"); return; }
                d.Rate = Math.Clamp(d.Rate + (action == "rate+" ? 1 : -1), 1, 100);
                AnyScreen.SetStatus($"Rate {d.Rate} CR / min");
                break;
            case "deposit":
            {
                if (!CanAdmin(e)) { AnyScreen.SetStatus("Owner only"); return; }
                var credits = CreditsOf(server);
                if (credits == null) { AnyScreen.SetStatus("Payment system offline"); return; }
                const int amount = 100;
                if ((double)credits.Credits < amount) { AnyScreen.SetStatus($"Need {amount} CR to deposit"); return; }
                credits.ModifyCredits(-amount);
                d.Float += amount;
                AnyScreen.SetStatus($"Deposited {amount} CR to payroll");
                break;
            }
            default: return;
        }
        SaveClock(ts.Lcd, ts.Surface, d);
    }
}
