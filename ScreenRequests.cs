using System.Collections.Concurrent;

namespace SE2Touchscreen;

/// <summary>
/// Card 5 (Rikki 2026-12-14): every press on any screen (touchscreens and vending) is a request that says who pressed
/// and which screen sent it. The server handles them in order from one queue, checks the game's own permissions for
/// the player who pressed, and answers that player on that screen only.
///
/// Multiplayer has no network link for this yet: <see cref="ScreenRequests.Send"/> (client to server) and
/// <see cref="ScreenRequests.Answer"/> (server to client) are the two places it will go.
/// </summary>
internal abstract record ScreenRequest
{
    /// <summary>The player who pressed (the game identity as a number; 0 = unknown).</summary>
    public long Who { get; set; }
    /// <summary>The screen that sent it: a touchscreen's "entity#surface" key, or the vending machine's key.</summary>
    public string Screen { get; set; } = "";
}

internal static class ScreenRequests
{
    /// <summary>The local player (set by the Game\ side each second; 0 out of world).</summary>
    public static long LocalPlayer;

    public static readonly ConcurrentQueue<ScreenRequest> Queue = new();

    /// <summary>Send a press from this client: it names the local player and the screen it came from.</summary>
    public static void Send(ScreenRequest r, string screen)
    {
        r.Who = LocalPlayer;
        r.Screen = screen;
        Queue.Enqueue(r);
    }

    // the answers: one status line per screen and player ("" screen = wherever that player looks)
    private static readonly object Gate = new();
    private static readonly Dictionary<(string Screen, long Who), (string Text, DateTime At)> Lines = new();
    private static readonly Dictionary<string, int> Changes = new();   // per screen: goes up when a line appears or goes
    private static void Changed(string screen) => Changes[screen] = Changes.GetValueOrDefault(screen) + 1;

    /// <summary>A screen that is gone: its status lines and change count go too.</summary>
    public static void Forget(string screen)
    {
        lock (Gate)
        {
            Changes.Remove(screen);
            foreach (var k in Lines.Keys.Where(k => k.Screen == screen).ToList()) Lines.Remove(k);
        }
    }

    /// <summary>Show <paramref name="text"/> to <paramref name="who"/> on <paramref name="screen"/>.</summary>
    public static void Answer(string screen, long who, string text)
    {
        lock (Gate) { Lines[(screen, who)] = (text, DateTime.UtcNow); Changed(screen); }
    }

    /// <summary>The status line <paramref name="who"/> sees on <paramref name="screen"/>, kept for <paramref name="keep"/>.</summary>
    public static string LineFor(string screen, long who, TimeSpan keep)
    {
        lock (Gate)
        {
            string best = ""; DateTime at = DateTime.MinValue;
            foreach (var k in new[] { (screen, who), ("", who) })
            {
                if (!Lines.TryGetValue(k, out var l)) continue;
                if (DateTime.UtcNow - l.At > keep) { Lines.Remove(k); Changed(k.Item1); continue; }
                if (l.At > at) { best = l.Text; at = l.At; }
            }
            return best;
        }
    }

    /// <summary>What <paramref name="screen"/>'s status line depends on, so only that screen redraws when a line
    /// appears there or is due to go (an expired line counts as a change until it is drawn away).</summary>
    public static int VersionOf(string screen, TimeSpan keep)
    {
        lock (Gate)
        {
            int v = Changes.GetValueOrDefault(screen) * 31 + Changes.GetValueOrDefault("");
            foreach (var (k, l) in Lines)
                if ((k.Screen == screen || k.Screen == "") && DateTime.UtcNow - l.At > keep) v++;
            return v;
        }
    }
}
