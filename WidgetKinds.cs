namespace SE2Touchscreen;

/// <summary>
/// One sheet per widget kind: every fact about a kind lives here and nowhere
/// else - its name, its home category (the code on its header and in ADD APP), its starting tile, how often the
/// server reads it, whether screens share that read, and which options it has.
///
/// The settings page and the right-click menu both ask <see cref="WidgetKind.Has"/>, so they can never disagree.
/// An option is listed only where it changes what the widget shows.
///
/// To add a widget: one line in <see cref="WidgetKinds.All"/>, its id in a category's list in
/// <see cref="WidgetKinds.Categories"/>, and its reader in Game\InfoServer.cs (ReadTile).
/// </summary>
internal static class WidgetKinds
{
    /// <summary>The ADD APP categories, in screen order. Each lists its apps in card order; an app may sit in more
    /// than one (BATTERY MODE is under CONTROLS and POWER) but keeps its home code everywhere.</summary>
    internal static readonly WidgetCategory[] Categories =
    {
        new("controls", "CONTROLS", "CTL", "switch", "door", "conn", "battmode", "tankmode", "light", "dockreq", "timer", "event"),
        new("power", "POWER", "PWR", "power", "reserves", "switch", "battery", "battmode", "flow"),
        new("gas", "GAS", "GAS", "gas", "tankmode", "reserves", "gasprod"),
        new("cargo", "CARGO", "CRG", "cargo", "count", "finder", "short", "cmass"),
        new("prod", "PRODUCTION", "FAB", "prod", "monitor", "queue", "short"),
        new("machine", "THIS BLOCK", "FAB", "mpower", "mjob", "mneeds", "msrc", "mmode", "mpick", "mqueue"),
        new("ship", "SHIP", "SHP", "alerts", "twr", "reserves", "cmass", "docked", "damage", "flight", "docktree", "actmap"),
        new("sensors", "SENSORS", "SNS", "radar", "ore", "sig"),
        new("general", "GENERAL", "GEN", "clock", "alerts", "notice", "weather", "timeclock"),
        new("help", "HELP", "HLP"),   // no widgets: link cards (Discord, README, mod pack), drawn by AddApp from HelpLink
    };

    // options, short names so each kind fits on one line
    private const WidgetOption F = WidgetOption.FindBy, S = WidgetOption.Select, L = WidgetOption.ChartLook,
        P = WidgetOption.PerRow, B = WidgetOption.Buttons, N = WidgetOption.None;
    private const int Never = 0;

    /// <summary>Every widget kind. Refresh = how often the server reads it (ms); Live = read every 500 ms when its
    /// LOOK is GAUGE or NUMBER. Share: Grid = every screen on the grid with the same settings shares one read.</summary>
    internal static readonly WidgetKind[] All =
    {
        //  id          label                 what it does                          home        W  H  starting flags   refresh live   share                     options
        new("cargo",    "CARGO FILL",         "HOW FULL EACH CONTAINER IS",         "cargo",    2, 1, "",              3000, true,  WidgetShare.Grid,         F | S | L | P),
        new("prod",     "MACHINES",           "JOB AND STATE OF EACH MACHINE",      "prod",     2, 2, "idle",          1000, true,  WidgetShare.Grid,         F | S | L | P),
        new("count",    "ITEM COUNT",         "EVERY ITEM, ITS AMOUNT",             "cargo",    2, 1, "quota,bar",     3000, true,  WidgetShare.Grid,         F | P),
        new("power",    "POWER OVERVIEW",     "GENERATED, USED, STORED",            "power",    2, 2, "",              2000, true,  WidgetShare.Grid,         F | S | L | P),
        new("battery",  "BATTERIES",          "CHARGE OR FLOW OF EACH BATTERY",     "power",    2, 1, "",              2000, true,  WidgetShare.Grid,         F | S | L | P),
        new("clock",    "CLOCK",              "STATION TIME",                       "general",  1, 1, "",              1000, false, WidgetShare.Grid,         N),
        new("finder",   "ITEM FINDER",        "WHERE AN ITEM IS",                   "cargo",    2, 1, "",              3000, true,  WidgetShare.Grid,         F | P),
        new("docked",   "DOCKED SHIPS",       "WHO IS DOCKED, THEIR STATE",         "ship",     2, 1, "",              3000, true,  WidgetShare.Grid,         L | P),
        new("notice",   "NOTICE BOARD",       "TEXT YOU WRITE",                     "general",  2, 1, "",              3000, true,  WidgetShare.Screen,       N),
        new("twr",      "TAKE-OFF MONITOR",   "CAN YOU LIFT OFF HERE?",             "ship",     2, 1, "",               100, false, WidgetShare.CockpitOwn,   L | P),
        new("gasprod",  "GAS PRODUCTION",     "GENERATOR OUTPUT",                   "gas",      2, 1, "",              2000, true,  WidgetShare.Grid,         F | S | L | P),
        new("flight",   "FLIGHT STATUS",      "SPEED, MASS, THRUST",                "ship",     2, 1, "",               100, false, WidgetShare.CockpitOwn,   L | P),
        new("alerts",   "ALERTS",             "EVERYTHING THAT NEEDS ATTENTION",    "general",  2, 1, "",              2000, false, WidgetShare.Grid,         P),
        new("reserves", "RESERVES",           "HOW LONG POWER AND GAS LAST",        "power",    2, 1, "",              2000, false, WidgetShare.Grid,         F | S | L | P),
        new("short",    "SHORTAGES",          "ITEMS BELOW QUOTA",                  "cargo",    2, 1, "",              3000, true,  WidgetShare.Grid,         L | P),
        new("queue",    "PRODUCTION QUEUE",   "WHAT EACH MACHINE MAKES NEXT",       "prod",     2, 1, "",              1000, false, WidgetShare.Grid,         F | S | P),
        new("cmass",    "CARGO MASS",         "CARGO VS WHAT YOU CAN LIFT",         "cargo",    2, 1, "",              1000, false, WidgetShare.CockpitOwn,   L | P),
        new("monitor",  "BLOCK MONITOR",      "ANY BLOCK IN DETAIL",                "prod",     2, 1, "pick",          2000, true,  WidgetShare.Grid,         F | S | P),
        new("flow",     "POWER FLOW +/-",     "CHARGING OR DRAINING",               "power",    2, 1, "",              2000, true,  WidgetShare.Grid,         F | S | L | P),
        new("gas",      "TANKS",              "FILL OF EACH TANK",                  "gas",      2, 1, "",              2000, true,  WidgetShare.Grid,         F | S | L | P),
        new("damage",   "DAMAGE REPORT",      "DAMAGED BLOCKS, WORST FIRST",        "ship",     2, 1, "",              3000, true,  WidgetShare.Grid,         F | S | L | P),
        // buttons (InfoControls.cs): a press acts on the block
        new("switch",   "POWER SWITCH",       "ON / OFF BUTTON FOR EACH BLOCK",     "controls", 2, 1, "",               500, false, WidgetShare.Grid,         F | S | P | B),
        new("door",     "DOOR CONTROL",       "OPEN / CLOSE FOR EACH DOOR",         "controls", 2, 1, "",               500, false, WidgetShare.Grid,         F | S | P | B),
        new("conn",     "CONNECTOR",          "LOCKED / UNLOCKED",                  "controls", 2, 1, "",               500, false, WidgetShare.Grid,         F | S | P | B),
        new("battmode", "BATTERY MODE",       "AUTO / RECHARGE / DISCHARGE",        "controls", 2, 1, "",               500, false, WidgetShare.Grid,         F | S | P | B),
        new("tankmode", "TANK MODE",          "AUTO / FILL / EMPTY",                "controls", 2, 1, "",               500, false, WidgetShare.Grid,         F | S | P | B),
        new("light",    "LIGHTS",             "ON / OFF FOR EACH LIGHT",            "controls", 2, 1, "",               500, false, WidgetShare.Grid,         F | S | P | B),
        // THIS BLOCK (MachineScreens.cs): act on the block the screen is on; never shared between screens
        new("mjob",     "ACTIVE RECIPE",      "WHAT THIS MACHINE MAKES NOW",        "machine",  2, 1, "",               500, false, WidgetShare.Screen,       P),
        new("mneeds",   "REQUIREMENTS",       "INPUTS PER CRAFT, HAVE / NEED",      "machine",  2, 1, "",               500, false, WidgetShare.Screen,       P),
        new("msrc",     "SOURCE PRIORITY",    "WHICH SOURCE IT USES FIRST",         "machine",  2, 1, "blist",          500, false, WidgetShare.Screen,       P | B),
        new("mmode",    "MODE",               "QUEUE / ASSIGN, REQUESTS",           "machine",  2, 1, "blist",          500, false, WidgetShare.Screen,       P | B),
        new("mpower",   "POWER",              "ON / OFF AND STATE",                 "machine",  1, 1, "",               500, false, WidgetShare.Screen,       P | B),
        new("mpick",    "PRODUCT PICKER",     "QUEUE OR ASSIGN A PRODUCT",          "machine",  4, 2, "blist,per3",     500, false, WidgetShare.Screen,       P | B),
        new("mqueue",   "QUEUE",              "JOBS WAITING, CLICK TO REMOVE",      "machine",  2, 1, "blist",          500, false, WidgetShare.Screen,       P | B),
        // not built yet: ADD APP shows them as SOON
        new("dockreq",  "DOCKING REQUEST",    "ASK TO DOCK",                        "controls", 2, 1, "",             Never, false, WidgetShare.Grid,         N, Built: false),
        new("timer",    "TIMER BLOCK",        "START, STOP AND COUNTDOWN",          "controls", 2, 1, "",             Never, false, WidgetShare.Grid,         N, Built: false),
        new("event",    "EVENT CONTROLLER",   "WHEN THIS HAPPENS, DO THAT",         "controls", 2, 1, "",             Never, false, WidgetShare.Grid,         N, Built: false),
        new("radar",    "RADAR",              "NEARBY GRIDS",                       "sensors",  2, 1, "",             Never, false, WidgetShare.Grid,         N, Built: false),
        new("ore",      "ORE SCANNER",        "ORE AROUND YOU",                     "sensors",  2, 1, "",             Never, false, WidgetShare.Grid,         N, Built: false),
        new("sig",      "SIGNATURES",         "HEAT AND DRIVE",                     "sensors",  2, 1, "",             Never, false, WidgetShare.Grid,         N, Built: false),
        new("docktree", "DOCKING TREE",       "WHAT IS DOCKED TO WHAT, AS A TREE",  "ship",     2, 1, "",             Never, false, WidgetShare.Grid,         N, Built: false),
        new("actmap",   "ACTIVITY MAP",       "WHAT IS WORKING WHERE ON THE SHIP",  "ship",     2, 1, "",             Never, false, WidgetShare.Grid,         N, Built: false),
        new("timeclock", "TIME CLOCK",        "CLOCK IN AND OUT, PAID PER MINUTE",  "general",  2, 1, "",             Never, false, WidgetShare.Grid,         N, Built: false),
        new("weather",  "WEATHER",            "OUTSIDE CONDITIONS",                 "general",  2, 1, "",             Never, false, WidgetShare.Grid,         N, Built: false),
    };

    private static readonly Dictionary<string, WidgetKind> ById = All.ToDictionary(k => k.Id);

    /// <summary>The kind's sheet. An unknown id (a save from a newer or older plugin) reads as CARGO FILL, the
    /// widget an unknown kind has always become.</summary>
    internal static WidgetKind Of(string id) => ById.TryGetValue(id, out var k) ? k : ById["cargo"];

    /// <summary>The code on a widget's header and its ADD APP card: its home category's (CTL, PWR, ...).</summary>
    internal static string CodeOf(string id) => Categories.First(c => c.Id == Of(id).Home).Code;

    internal static bool IsButtons(string id) => Of(id).Has(WidgetOption.Buttons);

    // ---- facts a few kinds share (kept here, not as kind names spread through the code) ----
    /// <summary>Reads item amounts: re-read when the grid's items change.</summary>
    internal static bool ReadsItems(string id) => id is "cargo" or "count" or "short" or "alerts" or "cmass";
    /// <summary>Shows the grid's quotas: re-read when a quota changes.</summary>
    internal static bool UsesQuotas(string id) => id is "count" or "short" or "alerts";
    /// <summary>Its products open the product pop-up (THIS BLOCK pick and job).</summary>
    internal static bool HasProductPopup(string id) => id is "mpick" or "mjob";
    /// <summary>Has a whole-system fill bar over its LIST look (power, gas).</summary>
    internal static bool HasFillBar(string id) => id is "power" or "gas";
    internal static bool IsThisBlock(string id) => Of(id).Home == "machine";
}

/// <summary>An ADD APP category: its id, name, header code and its apps (kind ids) in card order.</summary>
internal sealed record WidgetCategory(string Id, string Label, string Code, params string[] Kinds)
{
    /// <summary>The category's icon is drawn by name; every category's icon has its id's name.</summary>
    public string Glyph => Id == "machine" ? "prod" : Id;
}

/// <summary>Which options a widget kind offers, on its settings page and in its right-click menu alike.</summary>
[Flags]
internal enum WidgetOption
{
    None = 0,
    /// <summary>FIND BY (GRID / GROUP / BLOCK) and WHICH GRID: the widget lists blocks it found. Without it the
    /// widget reads the whole ship, and its header has no filter line.</summary>
    FindBy = 1,
    /// <summary>ON THE WIDGET: ALL matches, or only the ones ticked (SELECT).</summary>
    Select = 2,
    /// <summary>LOOK: LIST / GAUGE / NUMBER / GRAPH (and TIME on a graph).</summary>
    ChartLook = 4,
    /// <summary>PER ROW: how many rows, gauges or buttons side by side.</summary>
    PerRow = 8,
    /// <summary>A widget of buttons: button LOOK (TILES / LIST / COMPACT) and colours, a press acts on the block.</summary>
    Buttons = 16,
}

/// <summary>Which screens share one server read of a widget (same settings, same owner).</summary>
internal enum WidgetShare
{
    /// <summary>Every screen on the grid: ten screens showing a ship's power read it once.</summary>
    Grid,
    /// <summary>This screen only (its own text, or the block the screen is on).</summary>
    Screen,
    /// <summary>On a cockpit, this screen only (the cockpit's own lift direction); elsewhere the grid.</summary>
    CockpitOwn,
}

/// <summary>One widget kind's sheet. See <see cref="WidgetKinds.All"/>.</summary>
internal sealed record WidgetKind(string Id, string Label, string Blurb, string Home, int W, int H, string Flags,
    int RefreshMs, bool Live, WidgetShare Share, WidgetOption Options, bool Built = true)
{
    public bool Has(WidgetOption o) => (Options & o) == o;

    /// <summary>Shows the ship's motion (speed, lift): read every 100 ms while seen, so it keeps up with the HUD.</summary>
    public bool Motion => Id is "flight" or "twr";

    /// <summary>How often the server reads it now: GAUGE and NUMBER looks are live.</summary>
    public int RefreshFor(bool gaugeOrNumber) => Live && gaugeOrNumber ? 500 : RefreshMs;
}
