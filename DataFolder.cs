namespace SE2Touchscreen;

/// <summary>
/// Where the plugin keeps its own files: the game's user data folder + "Touchscreen" (usually
/// %APPDATA%\SpaceEngineers2\Touchscreen, the logs' folder too). Never next to the DLL: a plugin loader may keep the
/// DLL in a read-only folder (Program Files), or load it from memory with no folder at all.
/// Files: touchscreen.json (settings), keys.json / keys.log (key bindings), screens.user.json (extra screen
/// rectangles), machine-defaults.json, vending-secret.txt, logs.
/// </summary>
internal static class DataFolder
{
    private static string _dir = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SpaceEngineers2", "Touchscreen");

    /// <summary>The folder (made if missing). Until the engine is up it is the default under %APPDATA%.</summary>
    public static string Dir { get { try { Directory.CreateDirectory(_dir); } catch { } return _dir; } }   // read-only: callers' own reads fail and say so

    public static string Path(string file) => System.IO.Path.Combine(Dir, file);

    /// <summary>Points the folder at the game's own user data folder once the engine is up (the plugin entry point
    /// calls it). A different folder than the default takes the default's files along on first use.</summary>
    public static void UseGameFolder(string? gameAppData)
    {
        if (string.IsNullOrWhiteSpace(gameAppData)) return;
        string dir = System.IO.Path.Combine(gameAppData, "Touchscreen");
        if (string.Equals(System.IO.Path.GetFullPath(dir).TrimEnd('\\', '/'), System.IO.Path.GetFullPath(_dir).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase)) return;
        string old = _dir;
        _dir = dir;
        foreach (var f in new[] { "touchscreen.json", "keys.json", "screens.user.json", "machine-defaults.json", "vending-secret.txt" })
            CopyIfMissing(System.IO.Path.Combine(old, f), f);
    }

    /// <summary>Settings files used to live next to the DLL (test builds): take them over once, so nothing set by
    /// hand is lost. The old file stays where it was.</summary>
    public static void TakeOverFrom(string? oldDir)
    {
        if (string.IsNullOrEmpty(oldDir)) return;
        foreach (var f in new[] { "touchscreen.json", "keys.json", "screens.user.json" })
            CopyIfMissing(System.IO.Path.Combine(oldDir, f), f);
    }

    private static void CopyIfMissing(string from, string file)
    {
        try
        {
            string to = Path(file);
            if (File.Exists(from) && !File.Exists(to)) { File.Copy(from, to); SE2Core.Log.Write($"Settings: took over {from} -> {to}"); }
        }
        catch (Exception ex) { SE2Core.Log.Write($"Settings: could not take over {from}: {ex.Message}"); }
    }
}
