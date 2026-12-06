using System.Text;

namespace SE2Touchscreen;

/// <summary>
/// Proof 24 (plain logic): what an OS screen saves, in the LCD surface's unused Text field (saves with the world and
/// with blueprints). OS keys first (home=, style=), then one [section] per app holding that app's own text:
/// <code>
/// EO_OS v1
/// home=dash
/// style=belter
/// [dash]
/// EO_INFO v1
/// full=0
/// tile=...
/// </code>
/// Older saves are read too: a bare "EO_INFO v1" text (proof 23 info screens) becomes the [dash] section; any other
/// text is kept untouched in [legacy].
/// </summary>
internal sealed class OsText
{
    public const string Header = "EO_OS v1";
    private readonly Dictionary<string, string> _keys = new();
    private readonly Dictionary<string, string> _sections = new();

    public static OsText Parse(string? text)
    {
        var o = new OsText();
        if (string.IsNullOrWhiteSpace(text)) return o;
        if (!text.StartsWith(Header))
        {
            o._sections[text.StartsWith("EO_INFO") ? "dash" : "legacy"] = text;
            return o;
        }
        string? sec = null;
        var body = new StringBuilder();
        void Flush() { if (sec != null) o._sections[sec] = body.ToString(); body.Clear(); }
        foreach (var raw in text.Split('\n').Skip(1))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length > 2 && line[0] == '[' && line[^1] == ']') { Flush(); sec = line[1..^1]; continue; }
            if (sec != null) { body.Append(line).Append('\n'); continue; }
            int eq = line.IndexOf('=');
            if (eq > 0) o._keys[line[..eq].Trim()] = line[(eq + 1)..].Trim();
        }
        Flush();
        return o;
    }

    public string Get(string key, string fallback = "") => _keys.TryGetValue(key, out var v) ? v : fallback;
    public void Set(string key, string value) { if (value == "") _keys.Remove(key); else _keys[key] = Clean(value); }

    public string Section(string name) => _sections.TryGetValue(name, out var v) ? v : "";
    public void SetSection(string name, string text) { if (string.IsNullOrWhiteSpace(text)) _sections.Remove(name); else _sections[name] = text; }

    public bool IsEmpty => _keys.Count == 0 && _sections.Count == 0;

    public string Serialize()
    {
        if (IsEmpty) return "";
        var sb = new StringBuilder(Header).Append('\n');
        foreach (var (k, v) in _keys.OrderBy(k => k.Key)) sb.Append(k).Append('=').Append(v).Append('\n');
        foreach (var (k, v) in _sections.OrderBy(k => k.Key))
        {
            sb.Append('[').Append(k).Append("]\n");
            // a section line must never look like a section header
            foreach (var line in v.TrimEnd('\n').Split('\n')) sb.Append(line.StartsWith("[") ? " " + line : line).Append('\n');
        }
        return sb.ToString();
    }

    private static string Clean(string s) => new string(s.Where(c => c is not ('\n' or '\r' or '=' or '[' or ']')).ToArray());
}
