using Keen.VRage.Core;
using Keen.VRage.Core.Plugins;
using Keen.VRage.Library.Utils;
using SE2Core;

namespace SE2Touchscreen;

/// <summary>
/// SE2 prototype: Touchscreen.
///
/// Every LCD can become a touchscreen: aim and click to use it. See docs\HOW_IT_WORKS.md for how it works.
///
/// Layout (keeps game updates cheap - see the skill's "Surviving game updates"):
///   Game\      the ONLY code that touches the game: feature declarations + hooks (Game\Hooks.cs)
///              and reads/writes of game state. A game update means fixing this folder.
///   *.cs       the prototype's own logic, on plain data. No Keen.* namespaces except math.
///   SE2Core\   shared core, vendored from the skill (log, sessions, features, compat). Don't edit.
///
/// Load: SpaceEngineers2.exe "-plugins:C:\path\to\SE2Touchscreen.dll"
/// Log:  %APPDATA%\SpaceEngineers2\Touchscreen\Touchscreen*.log
/// </summary>
public class TouchscreenPlugin : IPlugin, IDisposable
{
    private readonly Timer _timer;
    private const string LoadedMark = "SE2Touchscreen.Loaded";
    /// <summary>The DLL's folder, or null when a loader loaded it from memory.</summary>
    private static string? DllFolder => typeof(TouchscreenPlugin).Assembly.Location is { Length: > 0 } loc ? Path.GetDirectoryName(loc) : null;
    private bool _installed;
    private int _tickQueued;
    private volatile bool _disposed;

    public TouchscreenPlugin(PluginHost host)
    {
        // Keep the constructor tiny. The game relaunches itself once at startup, so this runs in
        // a bootstrapper process too, long before the engine or Avalonia exist. Never patch,
        // bind ports or touch game/Avalonia types here.
        Log.Init("Touchscreen");
        Log.Write($"Plugin loaded, version {typeof(TouchscreenPlugin).Assembly.GetName().Version?.ToString(3)}.");
        // Loaded twice (a -plugins: launch option and a plugin loader both, so two copies of this DLL): only the
        // first copy runs, or every hook would be patched twice. A static would not see the other copy (each loaded
        // copy has its own statics), so the mark goes on the process's AppDomain.
        if (AppDomain.CurrentDomain.GetData(LoadedMark) != null)
        {
            Log.Write("Another copy of the plugin is already running in this game - this copy stays off.");
            _disposed = true;
            _timer = new Timer(_ => { });
            return;
        }
        AppDomain.CurrentDomain.SetData(LoadedMark, true);
        _timer = new Timer(_ => Pump(), null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(1));
    }

    /// <summary>Keeps the newest few log files (two per launch: the game starts twice) and deletes older ones.</summary>
    private static void PruneOldLogs()
    {
        const int Keep = 10;
        try
        {
            if (Path.GetDirectoryName(Log.Path) is not { } dir) return;
            foreach (var old in new DirectoryInfo(dir).GetFiles("Touchscreen_*.log").OrderByDescending(f => f.LastWriteTimeUtc).Skip(Keep))
                try { old.Delete(); } catch { }   // in use or read-only: try again next launch
        }
        catch (Exception ex) { Log.Write($"Old log cleanup failed: {ex.Message}"); }
    }

    private void Pump()
    {
        try
        {
            // Only the process that brings up the engine gets past this check.
            if (!_disposed && VRageCore.HasValue)
            {
                if (!_installed)
                {
                    _installed = true;
                    // our files go in the game's user data folder (+ Touchscreen), settings from older builds taken over
                    try { DataFolder.UseGameFolder(Singleton<VRageCore>.Instance.AppDataPath); }
                    catch (Exception ex) { Log.Write($"Game data folder unknown, using {DataFolder.Dir}: {ex.Message}"); }
                    DataFolder.TakeOverFrom(DllFolder);
                    Log.Write($"Settings folder: {DataFolder.Dir}");
                    // Declares every feature, checks all its game hooks/members exist, then patches
                    // only the features that are complete. Logs one ON/OFF line per feature.
                    try { Feature.InstallAll(new HarmonyLib.Harmony("se2.Touchscreen".ToLowerInvariant())); }
                    catch (Exception ex) { Log.Write($"Install failed: {ex}"); }
                    try { Tuning.Init(DataFolder.Dir); }
                    catch (Exception ex) { Log.Write($"Tuning init failed: {ex.Message}"); }
                    try { AnyScreen.Init(DataFolder.Dir); }
                    catch (Exception ex) { Log.Write($"Screen calibration init failed: {ex.Message}"); }
                    PruneOldLogs();
                }

                // Game state is only safe to touch on the engine thread: queue a 1 Hz tick there.
                if (Interlocked.CompareExchange(ref _tickQueued, 1, 0) == 0)
                {
                    Singleton<VRageCore>.Instance.UpdateQueue.Enqueue(() =>
                    {
                        Interlocked.Exchange(ref _tickQueued, 0);
                        if (_disposed)
                            return;
                        try { Sessions.Refresh(); }
                        catch (Exception ex) { Log.Write($"Session refresh failed: {ex.Message}"); }
                        global::SE2Touchscreen.Game.Hooks.Tick();
                    });
                }
            }
        }
        catch (Exception ex)
        {
            Log.Write($"Pump error: {ex.Message}");
        }
        Log.Flush();
    }

    public void Dispose()
    {
        _disposed = true;
        _timer.Dispose();
        Log.Close();
    }
}
