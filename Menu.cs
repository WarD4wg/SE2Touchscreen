using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SE2Touchscreen;

/// <summary>One stocked item type in a machine (plain data, published by the Game\ side from the server).</summary>
internal sealed record StockItem(string Id, string Name, int Count, int Price);

/// <summary>What a machine has, the buyer's balance (null = unknown) and the owner/admin facts the screen needs.</summary>
internal sealed record Stock(IReadOnlyList<StockItem> Items, double? Balance, bool CanAdmin, bool HasPin, int Takings)
{
    public bool SameAs(Stock o) => Balance == o.Balance && CanAdmin == o.CanAdmin && HasPin == o.HasPin &&
                                   Takings == o.Takings && Items.SequenceEqual(o.Items);
}

/// <summary>Requests from the screen, handled on the server by the Game\ side.</summary>
internal abstract record Request(string MachineKey) : ScreenRequest;
internal sealed record BuyRequest(string MachineKey, string ItemId, string ItemName, int Price) : Request(MachineKey);
internal sealed record PinRequest(string MachineKey, string Pin, bool SetNew) : Request(MachineKey);
internal sealed record PriceRequest(string MachineKey, string ItemId, int Delta) : Request(MachineKey);
internal sealed record WithdrawRequest(string MachineKey) : Request(MachineKey);

internal enum Mode { Shop, PinEntry, PinNew, Admin }

/// <summary>
/// A machine's own saved settings (server side). Stored as text on the machine's LCD surface, which the game
/// saves with the world: "VEND:" + JSON. The PIN is only kept as a salted hash.
/// </summary>
internal sealed class MachineData
{
    public const string Prefix = "VEND:";
    public string Id { get; set; } = "";
    public string? PinHash { get; set; }
    public Dictionary<string, int> Prices { get; set; } = new();
    /// <summary>Proof 1: draw item icons on the tiles.</summary>
    public bool ShowIcons { get; set; } = true;
    /// <summary>Proof 1: a mod PNG drawn by asset id in the header corner ("" = off). Default: the Cement item icon.</summary>
    public string TestImage { get; set; } = "d5c95b0e-3899-418f-8620-e6a219905b81";
    public int Takings { get; set; }
    /// <summary>A check over the takings made with the server's own secret (<see cref="SealWith"/>): the record lives in
    /// the LCD's text, so takings whose seal does not match were edited by hand and are not paid out.</summary>
    public string? Seal { get; set; }

    /// <summary>The machine's saved settings: a new record when the text holds none, null when a record is there but
    /// cannot be read (then nothing may be saved over it).</summary>
    public static MachineData? Parse(string? text)
    {
        if (text == null || !text.StartsWith(Prefix, StringComparison.Ordinal)) return new MachineData();
        try { return JsonSerializer.Deserialize<MachineData>(text[Prefix.Length..]); }
        catch (Exception) { return null; }   // any reader error: the record is left as it is
    }

    public string SealWith(string secret) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("eros-takings:" + secret + ":" + Id + ":" + Takings)))[..24];

    /// <summary>Just the id, without parsing everything (client side, every frame).</summary>
    public static string? IdOf(string? text)
    {
        if (text == null || !text.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        int i = text.IndexOf("\"Id\":\"", StringComparison.Ordinal);
        if (i < 0) return null;
        i += 6; int j = text.IndexOf('"', i);
        return j > i ? text[i..j] : null;
    }

    public string Serialize() => Prefix + JsonSerializer.Serialize(this);

    public string Hash(string pin) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("eros-automat:" + Id + ":" + pin)))[..24];
}

/// <summary>
/// The vending touchscreen's own logic (no game types). Layout in screen pixels (512x800 render target),
/// which button the crosshair is over in each mode, selection, paging, PIN entry, the buy and admin flows,
/// status text, and a version that changes whenever the picture must change (Game\ redraws the LCD then).
/// Machines are identified by a string key (Game\ uses the machine's saved id, else its world position).
/// </summary>
internal static class Menu
{
    public const float W = 512, H = 800;
    public const int Cols = 3, Rows = 6, Slots = Cols * Rows, KeypadKeys = 12;
    public const int MaxPin = 8, MinPin = 4;

    // button ids (tiles are 0..11)
    public const int BuyButton = 100, Prev = 101, Next = 102, Service = 103, Withdraw = 104, NewPin = 105;
    public const int Adjust0 = 110;   // 110..113 = -10, -1, +1, +10
    public static readonly int[] AdjustSteps = { -10, -1, 1, 10 };

    // ---- layout (pixels) ----
    // Eros Automat layout (after the user's menu art): LED panels either side of the central display,
    // the BUY button is the footer's "CREDIT PAYMENT" box
    public static readonly (float X, float Y, float W, float H) Status = (100, 102, 312, 92);
    public static readonly (float X, float Y, float W, float H) LedLeft = (12, 102, 80, 92), LedRight = (420, 102, 80, 92);
    public static readonly (float X, float Y, float W, float H) Buy = (340, 750, 160, 42);
    // tile grid measured from the user's Eros mockup (3 x 6 labels, price pill under each)
    public const float GridX = 46.4f, GridTop = 196.8f, ColPitch = 144.8f, RowPitch = 92.4f;
    public const float TileW = 133.6f, TileH = 67.2f, StripGap = 4.4f, PriceStripH = 14f;
    public static readonly (float X, float Y, float W, float H) PrevBtn = (12, 751, 42, 40);
    public static readonly (float X, float Y, float W, float H) NextBtn = (58, 751, 42, 40);
    public static readonly (float X, float Y, float W, float H) ServiceBtn = (236, 751, 98, 40);   // shop: SERVICE, admin: NEW PIN
    /// <summary>Proof 7: the display window inside the TS_Eros_Vending picture (menu pixels; art 1024x1600 = 2x).</summary>
    public static readonly (float X, float Y, float W, float H) ArtDisplay = (174, 108, 164, 64);
    public static readonly (float X, float Y, float W, float H) WithdrawBtn = (106, 751, 126, 40);

    public static (float X, float Y, float W, float H) AdjustBtn(int i) => (Status.X + 8 + i * 75, Status.Y + 48, 70, 36);

    public static (float X, float Y, float W, float H) Tile(int slot)
    {
        int col = slot % Cols, row = slot / Cols;
        return (GridX + col * ColPitch, GridTop + row * RowPitch, TileW, TileH);
    }

    /// <summary>Keypad label for a tile in the PIN modes.</summary>
    public static string KeyLabel(int slot) => slot < 9 ? (slot + 1).ToString() : slot == 9 ? "CLR" : slot == 10 ? "0" : "OK";

    public static int HitTest(Mode mode, float px, float py)
    {
        if (In(Buy, px, py)) return BuyButton;
        if (mode is Mode.Shop or Mode.Admin)
        {
            if (In(PrevBtn, px, py)) return Prev;
            if (In(NextBtn, px, py)) return Next;
            if (In(ServiceBtn, px, py)) return mode == Mode.Shop ? Service : NewPin;
        }
        if (mode == Mode.Admin)
        {
            if (In(WithdrawBtn, px, py)) return Withdraw;
            for (int i = 0; i < 4; i++) if (In(AdjustBtn(i), px, py)) return Adjust0 + i;
        }
        int n = mode is Mode.PinEntry or Mode.PinNew ? KeypadKeys : Slots;
        for (int i = 0; i < n; i++)
        {
            var t = Tile(i);
            if (px >= t.X && px <= t.X + t.W && py >= t.Y && py <= t.Y + t.H + StripGap + PriceStripH) return i;
        }
        return -1;
    }

    private static bool In((float X, float Y, float W, float H) r, float px, float py) =>
        px >= r.X && px <= r.X + r.W && py >= r.Y && py <= r.Y + r.H;

    // ---- state ----
    private sealed class Screen
    {
        public Mode Mode;
        public int Page;
        public string Pin = "";
        public DateTime LastPress = DateTime.UtcNow;
    }

    private static readonly object Gate = new();
    private static string? _aimKey;                 // machine under the crosshair
    private static int _hover = -1;
    private static float _px = -1, _py = -1;
    private static string? _selKey; private static string? _selItem;   // selected item (by id, survives restock)
    private static int _flash = -1; private static DateTime _flashAt;
    private static int _version = 1;
    private static readonly Dictionary<string, Stock> StockByMachine = new();
    private static readonly Dictionary<string, Screen> Screens = new();
    private static readonly TimeSpan AdminTimeout = TimeSpan.FromSeconds(90);

    private static Screen ScreenOf(string key)
    {
        if (!Screens.TryGetValue(key, out var s)) Screens[key] = s = new Screen();
        return s;
    }

    private static Stock StockOf(string key) =>
        StockByMachine.TryGetValue(key, out var s) ? s : new Stock(Array.Empty<StockItem>(), null, false, false, 0);

    private static int PageCount(Stock s) => Math.Max(1, (s.Items.Count + Slots - 1) / Slots);

    /// <summary>Server side publishes a machine's stock (only bumps the version when it changed).</summary>
    public static void PublishStock(string key, Stock stock)
    {
        lock (Gate)
        {
            if (StockByMachine.TryGetValue(key, out var old) && old.SameAs(stock)) return;
            StockByMachine[key] = stock;
            _version++;
        }
    }

    /// <summary>Drop machines that no longer exist.</summary>
    public static void PruneStock(IEnumerable<string> live)
    {
        var keep = new HashSet<string>(live);
        lock (Gate)
            foreach (var k in StockByMachine.Keys.Where(k => !keep.Contains(k)).ToList()) { StockByMachine.Remove(k); Screens.Remove(k); _version++; }
    }

    public static void SetAim(string? key, float px, float py)
    {
        lock (Gate)
        {
            int hover = key == null || px < 0 ? -1 : HitTest(ScreenOf(key).Mode, px, py);
            bool moved = Tuning.Current.DebugCursorDot && (Math.Abs(px - _px) > 2 || Math.Abs(py - _py) > 2);
            if (key != _aimKey || hover != _hover || moved)
            {
                _aimKey = key; _hover = hover; _px = px; _py = py;
                _version++;
            }
        }
    }

    /// <summary>True when the crosshair is on this machine's screen.</summary>
    public static bool OnScreen(string key) { lock (Gate) return key == _aimKey && _px >= 0; }

    /// <summary>Press key went down while aiming at this machine's screen.</summary>
    public static void TryPress(string key)
    {
        lock (Gate)
        {
            if (key != _aimKey || _px < 0) return;
            var sc = ScreenOf(key);
            var stock = StockOf(key);
            sc.LastPress = DateTime.UtcNow;
            int h = _hover;
            switch (sc.Mode)
            {
                case Mode.Shop: PressShop(key, sc, stock, h); break;
                case Mode.Admin: PressAdmin(key, sc, stock, h); break;
                default: PressKeypad(key, sc, h); break;
            }
            if (h != -1) { _flash = h; _flashAt = DateTime.UtcNow; }
            _version++;
        }
    }

    private static StockItem? ItemAt(Stock s, Screen sc, int slot)
    {
        int i = sc.Page * Slots + slot;
        return slot >= 0 && slot < Slots && i < s.Items.Count ? s.Items[i] : null;
    }

    private static StockItem? Selected(string key, Stock s) => _selKey == key ? s.Items.FirstOrDefault(i => i.Id == _selItem) : null;

    private static bool Paging(Screen sc, Stock s, int h)
    {
        if (h == Prev) { sc.Page = Math.Max(0, sc.Page - 1); return true; }
        if (h == Next) { sc.Page = Math.Min(PageCount(s) - 1, sc.Page + 1); return true; }
        return false;
    }

    private static void PressShop(string key, Screen sc, Stock s, int h)
    {
        if (Paging(sc, s, h)) return;
        if (h == BuyButton)
        {
            var sel = Selected(key, s);
            if (sel == null) SetStatus("Select an item first");
            else { ScreenRequests.Send(new BuyRequest(key, sel.Id, sel.Name, sel.Price), key); SetStatus($"Vending {sel.Name}..."); }
        }
        else if (h == Service)
        {
            if (!s.CanAdmin) SetStatus("Service: owner only");
            else { sc.Mode = s.HasPin ? Mode.PinEntry : Mode.PinNew; sc.Pin = ""; SetStatus(""); }
        }
        else if (h >= 0 && h < Slots)
        {
            var it = ItemAt(s, sc, h);
            if (it == null) { SetStatus("Empty slot"); return; }
            _selKey = key; _selItem = it.Id;
            SetStatus(it.Count > 0 ? $"{it.Name}  -  {it.Price} cr  -  press BUY" : $"{it.Name} is sold out");
        }
    }

    private static void PressKeypad(string key, Screen sc, int h)
    {
        if (h == BuyButton) { sc.Mode = Mode.Shop; sc.Pin = ""; SetStatus("Cancelled"); return; }
        if (h < 0 || h >= KeypadKeys) return;
        if (h == 9) { sc.Pin = ""; return; }
        if (h == 11)
        {
            if (sc.Pin.Length < MinPin) { SetStatus($"PIN needs {MinPin}-{MaxPin} digits"); return; }
            ScreenRequests.Send(new PinRequest(key, sc.Pin, sc.Mode == Mode.PinNew), key);
            sc.Pin = "";
            SetStatus("Checking...");
            return;
        }
        if (sc.Pin.Length < MaxPin) sc.Pin += h == 10 ? "0" : (h + 1).ToString();
    }

    private static void PressAdmin(string key, Screen sc, Stock s, int h)
    {
        if (Paging(sc, s, h)) return;
        if (h == BuyButton) { sc.Mode = Mode.Shop; SetStatus("Service mode closed"); return; }
        if (h == NewPin) { sc.Mode = Mode.PinNew; sc.Pin = ""; SetStatus(""); return; }
        if (h == Withdraw) { ScreenRequests.Send(new WithdrawRequest(key), key); SetStatus("Withdrawing..."); return; }
        if (h >= Adjust0 && h < Adjust0 + 4)
        {
            var sel = Selected(key, s);
            if (sel == null) SetStatus("Select an item to price");
            else ScreenRequests.Send(new PriceRequest(key, sel.Id, AdjustSteps[h - Adjust0]), key);
            return;
        }
        if (h >= 0 && h < Slots)
        {
            var it = ItemAt(s, sc, h);
            if (it == null) { SetStatus("Empty slot"); return; }
            _selKey = key; _selItem = it.Id;
            SetStatus("");
        }
    }

    /// <summary>Result of a request, from the server side: the answer for the player who pressed, and a mode that
    /// switches the machine's screen (PIN accepted -> Admin).</summary>
    public static void Result(Request r, string message, Mode? mode = null)
    {
        ScreenRequests.Answer(r.Screen, r.Who, message);
        lock (Gate)
        {
            if (mode is { } m) { var sc = ScreenOf(r.MachineKey); sc.Mode = m; sc.Pin = ""; sc.LastPress = DateTime.UtcNow; }
            _version++;
        }
    }

    private static readonly TimeSpan StatusKeep = TimeSpan.FromSeconds(6);
    // card 5: this client's own feedback, for the local player on the machine they aim at
    private static void SetStatus(string s) => ScreenRequests.Answer(_aimKey ?? "", ScreenRequests.LocalPlayer, s);

    public readonly record struct View(
        Mode Mode, IReadOnlyList<StockItem> PageItems, int Page, int PageCount, double? Balance,
        bool CanAdmin, bool HasPin, int Takings, StockItem? Selected, int PinLength,
        int Hover, float Px, float Py, int Flash, string Status, int Version);

    public static View ViewFor(string key)
    {
        lock (Gate)
        {
            var now = DateTime.UtcNow;
            if (_flash != -1 && now - _flashAt > TimeSpan.FromSeconds(0.3)) { _flash = -1; _version++; }
            var sc = ScreenOf(key);
            var stock = StockOf(key);
            if (sc.Mode != Mode.Shop && (now - sc.LastPress > AdminTimeout || !stock.CanAdmin))
            { sc.Mode = Mode.Shop; sc.Pin = ""; _version++; }
            int pages = PageCount(stock);
            if (sc.Page >= pages) sc.Page = pages - 1;
            var pageItems = stock.Items.Skip(sc.Page * Slots).Take(Slots).ToList();
            bool aimed = key == _aimKey;
            return new View(sc.Mode, pageItems, sc.Page, pages, stock.Balance, stock.CanAdmin, stock.HasPin, stock.Takings,
                Selected(key, stock), sc.Pin.Length,
                aimed ? _hover : -1, aimed ? _px : -1, aimed ? _py : -1, aimed ? _flash : -1, ScreenRequests.LineFor(key, ScreenRequests.LocalPlayer, StatusKeep), _version + ScreenRequests.VersionOf(key, StatusKeep));
        }
    }
}

/// <summary>
/// Hot-reloaded tuning (touchscreen.json next to the DLL). Screen rectangle in the BLOCK's local
/// frame (metres): X right, Y up, Z = screen plane; u runs from X1 (u=0) to X0 (u=1) on this model.
/// Prices: item display name -> credits; anything not listed costs DefaultPrice.
/// </summary>
internal sealed class Tuning
{
    public double X0 { get; set; } = -0.285;
    public double X1 { get; set; } = 0.535;
    public double Y0 { get; set; } = -0.395;
    public double Y1 { get; set; } = 0.875;
    public double Z { get; set; } = 0.05;
    public bool FlipU { get; set; } = false;
    public bool FlipV { get; set; } = false;
    /// <summary>Debug: draw a red dot where the player aims on a screen. Off by default (the HUD crosshair shows it);
    /// with it off the cursor moving alone never redraws a screen (only a new hover target does).</summary>
    public bool DebugCursorDot { get; set; } = false;
    public float MaxDistance { get; set; } = 3f;
    public int DefaultPrice { get; set; } = 10;
    public Dictionary<string, int> Prices { get; set; } = new();
    /// <summary>Proof 1: draw item icons on the tiles.</summary>
    public bool ShowIcons { get; set; } = true;
    /// <summary>LCD screens show our colours brighter than drawn (sRGB encoded twice); colours are pre-darkened by
    /// this power so the screen matches the design. 1 = off.</summary>
    public float LcdGamma { get; set; } = 2.2f;
    /// <summary>Proof 10 test switch: treat the local player as having no access, to see the biometric lock screen.</summary>
    public bool PretendNoAccess { get; set; } = false;
    /// <summary>Proof 29 (server setting): every screen in the world runs the OS automatically - new blocks too. A screen a
    /// player switches back to text / images stays that way (its text keeps the OS marker).</summary>
    public bool OsOnEveryScreen { get; set; } = true;
    /// <summary>Proof 1: a mod PNG drawn by asset id in the header corner ("" = off). Default: the Cement item icon.</summary>
    public string TestImage { get; set; } = "d5c95b0e-3899-418f-8620-e6a219905b81";

    public int PriceOf(string name) => Prices.TryGetValue(name, out var p) ? p : DefaultPrice;

    public static Tuning Current { get; private set; } = new();
    private static string? _path;
    private static DateTime _stamp;
    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true };

    public static void Init(string dir)
    {
        _path = Path.Combine(dir, "touchscreen.json");
        if (!File.Exists(_path)) File.WriteAllText(_path, JsonSerializer.Serialize(Current, Pretty));
        Reload();
        // Write back so new settings (DefaultPrice, Prices) appear in an older file.
        try { File.WriteAllText(_path, JsonSerializer.Serialize(Current, Pretty)); _stamp = File.GetLastWriteTimeUtc(_path); } catch { }
    }

    public static void Reload()
    {
        if (_path == null || !File.Exists(_path)) return;
        var t = File.GetLastWriteTimeUtc(_path);
        if (t == _stamp) return;
        _stamp = t;
        try
        {
            Current = JsonSerializer.Deserialize<Tuning>(File.ReadAllText(_path)) ?? new Tuning();
            SE2Core.Log.Write($"Tuning loaded: screen X {Current.X0}..{Current.X1} Y {Current.Y0}..{Current.Y1} Z {Current.Z}, {Current.Prices.Count} prices, default {Current.DefaultPrice}");
        }
        catch (Exception ex) { SE2Core.Log.Write($"touchscreen.json invalid, keeping old values: {ex.Message}"); }
    }
}
