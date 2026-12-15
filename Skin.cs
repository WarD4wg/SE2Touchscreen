namespace SE2Touchscreen;

/// <summary>Extra decoration a skin draws on top of its colours.</summary>
internal enum Decor { Plain, Belter, Eros }

/// <summary>
/// Proof 5: a screen skin = palette + decoration style. Panels are drawn with the skin's colours, so the same
/// panel (vending, block panel, later the PDA) can look Belter, Eros, MCRN... Colours are 0xRRGGBB.
/// </summary>
internal sealed record Skin(
    string Name, Decor Decor,
    uint Bg, uint Panel, uint Line, uint Text, uint Muted,
    uint Accent, uint Good, uint Warn, uint Bad,
    uint BtnOn, uint BtnOff, uint TabActive, uint Strip, uint Running);

internal static class Skins
{
    // Plain: the proof-3 look.
    public static readonly Skin Plain = new("Standard", Decor.Plain,
        Bg: 0x0b1226, Panel: 0x060c18, Line: 0x3a4a6a, Text: 0xe8eeff, Muted: 0x8a9cc0,
        Accent: 0x7fd8ff, Good: 0x6ae07a, Warn: 0xffd84a, Bad: 0xff6050,
        BtnOn: 0x2f9a4a, BtnOff: 0x9a2f2f, TabActive: 0x1f4e9a, Strip: 0x141c30, Running: 0x1f3a2a);

    // Belter terminal: near-black hull steel, burnt-orange accents, teal readouts, hazard stripes.
    public static readonly Skin Belter = new("Belter", Decor.Belter,
        Bg: 0x090c0b, Panel: 0x0d1211, Line: 0x3d4a44, Text: 0xf2e6d2, Muted: 0x8f9c94,
        Accent: 0xec7d1a, Good: 0x2fd6c8, Warn: 0xffc23a, Bad: 0xff4a32,
        BtnOn: 0x1d6f66, BtnOff: 0x8a2a14, TabActive: 0x7a3e0c, Strip: 0x151b18, Running: 0x14312d);

    // Eros Automat: deep navy with bubbles, white chevron logo, warm gold highlights (from the user's menu art).
    public static readonly Skin Eros = new("Eros Automat", Decor.Eros,
        Bg: 0x0a1630, Panel: 0x071022, Line: 0x34466e, Text: 0xf4f1e6, Muted: 0x8ea3c8,
        Accent: 0x9ed4ff, Good: 0x7ae38a, Warn: 0xffcf4a, Bad: 0xff5a48,
        BtnOn: 0x2f8f4a, BtnOff: 0x9a2f2f, TabActive: 0x24407a, Strip: 0x101a33, Running: 0x1e3a2c);

    /// <summary>LCD Content values used for themed screens (the game's own are 0 None, 1 TextAndImage). Only Terminal (7,
    /// shown as "Themed: Info") is offered now; screens saved with any other themed value are moved to it (AutoOs).</summary>
    public const byte First = 2, Last = 8, Clock = 5, Production = 6, Terminal = 7, Info = 8;

    public static bool IsThemed(byte content) => content is >= First and <= Last;

    /// <summary>Proof 24: the OS style set once per grid (later: from the owning faction).</summary>
    public static Skin ByStyle(string style) => style switch { "eros" => Eros, "standard" => Plain, _ => Belter };

    public static Skin ForContent(byte content) => content switch { 3 or 6 or 7 or 8 => Belter, 4 => Eros, _ => Plain };

    /// <summary>The one content mode the Content dropdown offers: the OS (dashboard, widgets, apps).</summary>
    public const byte Offered = Terminal;

    public static string Label(byte content) => content switch { 3 => "Themed: Belter", 4 => "Themed: Eros", 5 => "Themed: Time Clock", 6 => "Themed: Production", 7 => "Themed: Info", 8 => "Themed: Info (old)", _ => "Themed UI" };
}
