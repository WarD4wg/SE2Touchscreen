using System.Text.Json;

namespace SE2Touchscreen;

/// <summary>
/// Proof 2 (plain logic, no game types): a touchscreen on ANY LCD surface whose text starts with "#UI".
/// Where each screen sits comes from the block models: the screen glass rectangle of every vanilla LCD surface,
/// in the block's own frame, keyed by LCD definition + surface index (embedded screens.json). The aim is a ray
/// against that exact plane, so it stays right from any viewing position.
/// The panel itself is a test page: six toggle buttons, a status line and the cursor.
/// </summary>
internal static class AnyScreen
{
    public const string Tag = "#UI";

    public static bool IsTagged(string? text) => text != null && text.TrimStart().StartsWith(Tag, StringComparison.OrdinalIgnoreCase);

    // ---------------- screen geometry ----------------

    /// <summary>A screen rectangle: top-left corner P0 and the edges U (to top-right) and V (to bottom-left), block frame, metres.</summary>
    internal sealed class Cal
    {
        public double[] P0 { get; set; } = new double[3];
        public double[] U { get; set; } = new double[3];
        public double[] V { get; set; } = new double[3];
        public string? Source { get; set; }
    }

    private static Dictionary<string, Cal> _cals = new();
    private static readonly object Gate = new();

    public static string CalKey(Guid lcdDef, int surface) => $"{lcdDef}#{surface}";

    /// <summary>
    /// Loads the screen rectangles measured from the block models (embedded screens.json, made by
    /// ExpandedOverhaul_tools\eo_screens_build.py), then screens.user.json next to the DLL on top, if present.
    /// </summary>
    public static void Init(string dir)
    {
        try
        {
            using var s = typeof(AnyScreen).Assembly.GetManifestResourceStream("SE2Touchscreen.screens.json");
            if (s != null) _cals = JsonSerializer.Deserialize<Dictionary<string, Cal>>(s) ?? new();
        }
        catch (Exception ex) { SE2Core.Log.Write($"embedded screens.json unreadable: {ex.Message}"); }
        try
        {
            var user = Path.Combine(dir, "screens.user.json");
            if (File.Exists(user))
                foreach (var kv in JsonSerializer.Deserialize<Dictionary<string, Cal>>(File.ReadAllText(user)) ?? new())
                    _cals[kv.Key] = kv.Value;
        }
        catch (Exception ex) { SE2Core.Log.Write($"screens.user.json unreadable: {ex.Message}"); }
        SE2Core.Log.Write($"Screen rectangles loaded: {_cals.Count}");
    }

    public static Cal? CalOf(string calKey) { lock (Gate) return _cals.TryGetValue(calKey, out var c) ? c : null; }

    /// <summary>Ray (block frame) against a screen rectangle: (u, v) in 0..1 from the top-left, or null when it misses.</summary>
    public static (double U, double V)? Hit(Cal c, double[] o, double[] d, double maxDist)
    {
        var n = Cross(c.U, c.V);
        double dn = Dot(d, n);
        if (Math.Abs(dn) < 1e-9) return null;
        double k = Dot(Sub(c.P0, o), n) / dn;
        if (k <= 0 || k > maxDist) return null;
        var p = new[] { o[0] + d[0] * k, o[1] + d[1] * k, o[2] + d[2] * k };
        var r = Sub(p, c.P0);
        double u = Dot(r, c.U) / Dot(c.U, c.U), v = Dot(r, c.V) / Dot(c.V, c.V);
        return u is >= 0 and <= 1 && v is >= 0 and <= 1 ? (u, v) : null;
    }

    private static double[] Sub(double[] a, double[] b) => new[] { a[0] - b[0], a[1] - b[1], a[2] - b[2] };
    private static double Dot(double[] a, double[] b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
    private static double[] Cross(double[] a, double[] b) => new[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] };

    // ---------------- the test panel ----------------

    public const int Buttons = 6;
    private static string? _aimKey;          // screen under the crosshair ("entity#surface")
    private static double _u = -1, _v = -1;
    private static int _hover = -1;
    private static readonly Dictionary<string, bool[]> Toggles = new();
    private static string _status = "";
    private static DateTime _statusAt;
    private static int _version = 1;

    public static int Version { get { lock (Gate) return _version; } }

    /// <summary>Button rectangles in 0..1 screen units: 2 columns x 3 rows under a header.</summary>
    public static (double X, double Y, double W, double H) Button(int i)
    {
        int col = i % 2, row = i / 2;
        return (0.06 + col * 0.47, 0.30 + row * 0.21, 0.41, 0.17);
    }

    private static int HitButton(double u, double v)
    {
        for (int i = 0; i < Buttons; i++)
        {
            var b = Button(i);
            if (u >= b.X && u <= b.X + b.W && v >= b.Y && v <= b.Y + b.H) return i;
        }
        return -1;
    }

    public static void SetAim(string? key, double u, double v)
    {
        lock (Gate)
        {
            int hover = key == null || u < 0 ? -1 : HitButton(u, v);
            bool moved = Math.Abs(u - _u) > 0.004 || Math.Abs(v - _v) > 0.004;
            if (key != _aimKey || hover != _hover || moved) { _aimKey = key; _u = u; _v = v; _hover = hover; _version++; }
        }
    }

    public static bool OnScreen(string key) { lock (Gate) return key == _aimKey && _u >= 0; }

    public static void Press(string key)
    {
        lock (Gate)
        {
            if (key != _aimKey || _u < 0) return;
            if (_hover < 0) { SetStatus("Tap a button"); return; }
            var t = TogglesOf(key);
            t[_hover] = !t[_hover];
            SetStatus($"Button {_hover + 1} {(t[_hover] ? "ON" : "OFF")}");
        }
    }

    private static bool[] TogglesOf(string key)
    {
        if (!Toggles.TryGetValue(key, out var t)) Toggles[key] = t = new bool[Buttons];
        return t;
    }

    private static void SetStatus(string s) { _status = s; _statusAt = DateTime.UtcNow; _version++; }

    public readonly record struct View(bool[] Toggles, int Hover, double U, double V, string Status, int Version);

    public static View ViewFor(string key)
    {
        lock (Gate)
        {
            if (_status != "" && DateTime.UtcNow - _statusAt > TimeSpan.FromSeconds(8)) { _status = ""; _version++; }
            bool aimed = key == _aimKey;
            return new View((bool[])TogglesOf(key).Clone(), aimed ? _hover : -1, aimed ? _u : -1, aimed ? _v : -1,
                            _status, _version);
        }
    }
}
