using SE2Core;

namespace SE2Touchscreen;

/// <summary>
/// The only web links the plugin can open: a fixed list, opened in the player's own default browser. Shown as cards
/// under ADD APP > HELP (and Discord on SYSTEM > HELP). Only on the local client, only from a deliberate second press
/// ("link:&lt;id&gt;" after "ask:link:&lt;id&gt;"), never from a saved screen text or a server message. An id that is not
/// in <see cref="Links"/>, or a link without a URL yet, opens nothing. No network code.
/// </summary>
internal static class HelpLink
{
    public const string Discord = "https://discord.gg/6DXJWHvVxT";
    /// <summary>The invite as the screen shows it (no https://).</summary>
    public const string DiscordText = "DISCORD.GG/6DXJWHvVxT";
    public const string Readme = "https://github.com/WarD4wg/SE2Touchscreen#readme";
    public const string Website = "https://ward4wg.github.io/se2-expanse-mods/";
    /// <summary>The Expanse RP mod pack on the Steam Workshop: fill in when it is published ("" = COMING SOON).</summary>
    public const string ModPack = "";

    /// <summary>One link card: id (press "link:id"), URL, colour (0xRRGGBB), glyph name and its three lines.</summary>
    public sealed record Link(string Id, string Url, uint Color, string Glyph, string Title, string Line1, string Line2);

    public static readonly Link[] Links =
    {
        new("discord", Discord, 0x5865F2, "discord", "DISCORD", "HELP  //  SUBMIT A BUG  //  IDEAS", DiscordText),
        new("readme", Readme, 0xFF8A1E, "readme", "README", "HOW TO USE IT (GITHUB)", "GITHUB.COM/WARD4WG/SE2TOUCHSCREEN"),
        new("website", Website, 0x3CE6E6, "web", "EXPANSE RP WEBSITE", "THE EXPANSE RP MODS FOR SPACE ENGINEERS 2", "WARD4WG.GITHUB.IO/SE2-EXPANSE-MODS"),
        new("modpack", ModPack, 0x66C0F4, "steam", "EXPANSE RP MOD PACK", "STEAM WORKSHOP", "MORE SCREENS: DOOR PANELS, LAPTOP AND MORE"),
    };

    public static string Version => typeof(HelpLink).Assembly.GetName().Version?.ToString(3) ?? "?";

    private static string? _logDir;
    /// <summary>The settings / log folder, for the HELP page (read once; the folder is fixed after start).</summary>
    public static string LogDir => _logDir ??= DataFolder.Dir;

    private static long _lastOpen;

    /// <summary>Opens one listed link in the default browser, off the game thread; at most once every 5 s.</summary>
    public static void Open(string id)
    {
        string url = Array.Find(Links, l => l.Id == id)?.Url ?? "";
        if (!url.StartsWith("https://")) return;   // not listed, or no URL yet
        long now = Environment.TickCount64;
        if (now - _lastOpen < 5000) return;
        _lastOpen = now;
        Log.Write($"HELP: opening {id} ({url}) in the default browser.");
        Task.Run(() =>
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (Exception ex) { Log.Write($"HELP: could not open the browser: {ex.GetType().Name}: {ex.Message}"); }
        });
    }
}
