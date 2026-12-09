using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using System.Diagnostics;
using System.Reflection;
using Keen.Game2.Client.GameSystems.Interaction;
using Keen.Game2.Client.GameSystems.PlayerControl;
using Keen.Game2.Simulation.GameSystems.Economy;
using Keen.Game2.Simulation.GameSystems.Ownership;
using Keen.Game2.Simulation.GameSystems.Player;
using Keen.Game2.Simulation.WorldObjects.Characters;
using Keen.Game2.Simulation.WorldObjects.Items;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Scenes;
using System.Runtime.CompilerServices;
using Keen.Game2.Client.WorldObjects.CubeBlocks.Render.Lcd;
using Keen.Game2.Simulation.GameSystems.EntityDetection;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Lcd;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Core.Input;
using Keen.VRage.DCS.Components;
using Keen.VRage.Input;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Library.Utils;
using Keen.VRage.Render.Contracts;
using SE2Core;
using Keen.Game2.Client.UI.TerminalScreen.ControlPanel.Converters;
using Keen.VRage.UI.Shared.ObjectInspector.PropertyElements.BaseTypes.Enums;

namespace SE2Touchscreen.Game;

/// <summary>Proof 2, game side: touchscreens on any LCD surface whose Content is "Themed UI" (see AnyScreen.cs).</summary>
internal static partial class Hooks
{
    /// <summary>
    /// The extra LCD Content value. The game's enum only has None (0) and TextAndImage (1); the value 2 is
    /// stored, synced and saved as a plain number (EnumSerializer falls back to numbers for unnamed values),
    /// and the game renders any non-None surface, so our panel draws over an empty text layer.
    /// </summary>
    internal const LcdPanelContent ThemedContent = (LcdPanelContent)2;   // "Themed UI"; 3 Belter, 4 Eros (Skin.cs)

    public static Feature ThemedOption = null!;
    private static MethodInfo? _registerOption;

    private static void DeclareThemedOption()
    {
        // Terminal: a third entry in the LCD surface's Content dropdown.
        ThemedOption = Feature.Define("Themed UI content option", f =>
        {
            f.Postfix(typeof(EnumPropertyElement), "ReloadOptions", typeof(Hooks), nameof(ReloadOptionsPostfix));
            f.Postfix(typeof(EnumToLocalizeConverter), "Convert", typeof(Hooks), nameof(EnumLabelPostfix));
            _registerOption = (MethodInfo?)f.NeedMethod(typeof(EnumPropertyElement), "RegisterOption");
        });
    }

    /// <summary>UI thread: add the themed entries (one per skin) to any LcdPanelContent option list.</summary>
    private static void ReloadOptionsPostfix(EnumPropertyElement __instance)
    {
        var opts = __instance.Options;
        if (opts.Count == 0 || opts[0].Value is not LcdPanelContent) return;
        var have = opts.Select(o => o.Value is LcdPanelContent c ? (byte)c : (byte)255).ToHashSet();
        for (byte b = Skins.First; b <= Skins.Last; b++)
        {
            if (have.Contains(b)) continue;
            var v = (LcdPanelContent)b;
            var opt = new OptionViewModel(v, __instance.Value is LcdPanelContent cur && cur == v);
            opts.Add(opt);
            _registerOption!.Invoke(__instance, new object[] { opt });
        }
    }

    private static void EnumLabelPostfix(object? value, ref object? __result)
    {
        if (value is LcdPanelContent c && Skins.IsThemed((byte)c)) __result = Skins.Label((byte)c);
    }

    private static readonly ConditionalWeakTable<Entity, string> EntityIds = new();
    private static int _nextEntityId;
    private static readonly HashSet<string> LoggedScreens = new();

    /// <summary>Client-side id for an entity (only used to tell screens apart on this client).</summary>
    private static string EntityKey(Entity e)
    {
        if (!EntityIds.TryGetValue(e, out var id)) { id = "e" + Interlocked.Increment(ref _nextEntityId); EntityIds.AddOrUpdate(e, id); }
        return id;
    }

    /// <summary>Proof 28: the screen (block + surface) the server is working on right now, so code that asks
    /// "this block's themed screen" gets that surface and not just the block's first one.</summary>
    [ThreadStatic] private static Entity? _ctxE;
    [ThreadStatic] private static int _ctxS;

    private static void Ctx(Entity? e, int surface) { _ctxE = e; _ctxS = surface; }

    /// <summary>The surface the server works on for this block: the current screen's, else the first themed one (else 0).</summary>
    private static int CurSurface(Entity e) => e == _ctxE ? _ctxS : TaggedSurface(e)?.Surface ?? 0;

    /// <summary>Per-screen key for server-side state (navigation, caches).</summary>
    private static (Entity, int) Sk(Entity e) => (e, CurSurface(e));

    /// <summary>The block's themed surface: the one the server is working on (proof 28), else the first surface set
    /// to a themed Content (never the vending machine's own screen).</summary>
    private static (LcdMultiPanelComponent Lcd, int Surface)? TaggedSurface(Entity? e)
    {
        if (e == null || VendingLcdOf(e) != null) return null;
        var lcd = Find<LcdMultiPanelComponent>(e);
        if (lcd == null) return null;
        try
        {
            if (e == _ctxE && _ctxS < lcd.SurfaceCount && Skins.IsThemed((byte)lcd.GetSurfaceState(_ctxS).Content)) return (lcd, _ctxS);
            for (int i = 0; i < lcd.SurfaceCount; i++)
                if (Skins.IsThemed((byte)lcd.GetSurfaceState(i).Content)) return (lcd, i);
        }
        catch { }
        return null;
    }

    /// <summary>Proof 28: EVERY themed surface of the block (cockpits, a machine's main and keyboard screens...).</summary>
    private static List<(LcdMultiPanelComponent Lcd, int Surface)> TaggedSurfaces(Entity? e)
    {
        var list = new List<(LcdMultiPanelComponent, int)>();
        if (e == null || VendingLcdOf(e) != null) return list;
        var lcd = Find<LcdMultiPanelComponent>(e);
        if (lcd == null) return list;
        try
        {
            for (int i = 0; i < lcd.SurfaceCount; i++)
                if (Skins.IsThemed((byte)lcd.GetSurfaceState(i).Content)) list.Add((lcd, i));
        }
        catch { }
        return list;
    }

    /// <summary>Is this surface of the block themed?</summary>
    private static (LcdMultiPanelComponent Lcd, int Surface)? TaggedSurfaceAt(Entity? e, int surface)
    {
        foreach (var ts in TaggedSurfaces(e)) if (ts.Surface == surface) return ts;
        return null;
    }

    /// <summary>Proof 28: secondary screens too small for the whole OS (keyboard strips, 256 px squares) show a
    /// compact status strip instead.</summary>
    private static bool SmallScreen(float w, float h) => w < 400 || h < 200 || w / h >= 2.9f;

    // proof 32: a block's grid + cell - the same on the client and server copies, and it doesn't change when the ship moves
    private static readonly ConditionalWeakTable<Entity, string> BlockKeys = new();

    private static string BlockKey(Entity e, bool fresh = false)
    {
        if (!fresh && BlockKeys.TryGetValue(e, out var k)) return k;
        string grid = "";
        try { grid = Find<CubeBlockComponent>(e)?.Grid?.DisplayName.EvaluateText() ?? ""; } catch { }
        string cell = BlockId(e);
        k = cell == "" ? "" : grid + "|" + cell;
        BlockKeys.AddOrUpdate(e, k);
        return k;
    }

    private static string ScreenKey(Entity e, int surface) => EntityKey(e) + "#" + surface;

    /// <summary>Aim at tagged screens: the view ray against the screen rectangle measured from the block model.</summary>
    /// <summary>Proof 23b: themed screens this client drew lately (big screens are out of the game's short interaction ray).</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Entity, long> SeenScreens = new();

    // proof 26c: the LCD's own FONT SIZE setting (pixels) sizes widget rows; widgets with more rows than fit flip pages,
    // so those screens redraw every few seconds even when nothing else changes
    [ThreadStatic] private static float _lcdFontPx;
    [ThreadStatic] private static bool _wantsPaging;
    [ThreadStatic] private static float _uiScale;   // step 2: 1 = normal, up to 2.6 on physically small screens
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(Entity, int), byte> PagingScreens = new();
    private const long PageMs = 4000;
    private const double ScreenReach = 8;   // metres; the old 3 m limit made large LCDs need you to stand at the glass

    // proof 32: the render camera's transform (updated every frame by the particle system's camera observer)
    private static FieldInfo? _camField; private static bool _camLooked;
    private static WorldTransform? CameraTransform()
    {
        try
        {
            var pe = Sessions.Client?.SessionComponents.TryGet<Keen.VRage.Game.Client.Effects.Components.ParticleEffectsSessionComponent>();
            if (pe == null) return null;
            if (!_camLooked)
            {
                _camLooked = true;
                _camField = pe.GetType().GetField("_cameraTransform", BindingFlags.Instance | BindingFlags.NonPublic);
                Log.Write($"Proof 32: camera transform {(_camField != null ? "found" : "NOT found - alt-look aim off")}");
            }
            if (_camField?.GetValue(pe) is WorldTransform wt && wt.Position != Vector3D.Zero) return wt;
        }
        catch { }
        return null;
    }

    // proof 33b: diagnostics - while seated / free looking, log the ray and what each screen made of it (every 2 s)
    internal static bool _diagSeated;
    private const bool DiagAim = false;   // proof 33b diagnostics (seated aim confirmed working) - set true to log again
    private static long _lastDiagMs;

    private static (string? Key, bool On) AimAny(in DetectionBatch det)
    {
        long now = Environment.TickCount64;
        System.Text.StringBuilder? diag = null;
        // proof 32: aim along the CAMERA when it looks elsewhere than the interaction ray (cockpit alt-look / free look),
        // so side screens can be reached without turning the ship
        Vector3D rayO = det.DetectionOrigin.Position; Vector3 rayF = det.DetectionOrigin.Orientation.GetForward();
        bool camRay = false;
        if (CameraTransform() is { } cam)
        {
            var camF = cam.Orientation.GetForward();
            if (Vector3.Dot(camF, rayF) < 0.995f)   // more than ~6 degrees apart
            {
                rayO = cam.Position; rayF = camF; camRay = true;
                if (LoggedScreens.Add("camray")) Log.Write("Proof 32: free look - aiming along the camera");
            }
        }
        AnyScreen.SetCamera(new[] { rayO.X, rayO.Y, rayO.Z }, new double[] { rayF.X, rayF.Y, rayF.Z });   // proof 28c
        if (DiagAim && (camRay || _diagSeated) && now - _lastDiagMs > 2000)
        {
            _lastDiagMs = now;
            diag = new System.Text.StringBuilder($"Proof 33b aim: seated={_diagSeated} camRay={camRay} det=({det.DetectionOrigin.Position.X:F1},{det.DetectionOrigin.Position.Y:F1},{det.DetectionOrigin.Position.Z:F1}) "
                + $"ray=({rayO.X:F1},{rayO.Y:F1},{rayO.Z:F1}) fwd=({rayF.X:F2},{rayF.Y:F2},{rayF.Z:F2}) seen={SeenScreens.Count} hits={det.Entities?.Length ?? 0}");
        }
        foreach (var kv in SeenScreens) if (now - kv.Value > 5000) SeenScreens.TryRemove(kv.Key, out _);

        // candidates: what the interaction ray touched, plus every themed screen drawn in the last few seconds
        var cands = new List<Entity>();
        if (det.Entities != null) foreach (var e in det.Entities) if (e != null && !cands.Contains(e)) cands.Add(e);
        foreach (var e in SeenScreens.Keys) if (!cands.Contains(e)) cands.Add(e);

        // the nearest thing the interaction ray hit that is not a themed screen (walls in front of a screen block it)
        double blocker = double.MaxValue;
        if (!camRay && det.Entities != null && det.Positions != null)
            for (int i = 0; i < det.Entities.Length && i < det.Positions.Length; i++)
                if (TaggedSurface(det.Entities[i]) == null)
                    blocker = Math.Min(blocker, (det.Positions[i] - det.DetectionOrigin.Position).Length());

        string? missKey = null;
        (Entity E, string Key, double U, double V, double K)? best = null;
        double reach = Math.Max(Tuning.Current.MaxDistance, ScreenReach)
                       + (camRay ? (rayO - det.DetectionOrigin.Position).Length() : 0);   // 3rd person: camera sits behind
        foreach (var e in cands)
        foreach (var ts in TaggedSurfaces(e))
        {
            // proof 31b: a screen seen a moment ago may belong to a ship that was just removed - drop it, don't fail
            WorldTransform block;
            try { block = e.Data.GetWorldTransform(); }
            catch { SeenScreens.TryRemove(e, out _); break; }
            var inv = Quaternion.Inverse(block.Orientation);
            Vector3D o = Vector3D.Transform(rayO - block.Position, inv);
            Vector3 d = Vector3.Transform(rayF, inv);
            string calKey = AnyScreen.CalKey(ts.Lcd.Definition.Guid, ts.Surface);
            string key = ScreenKey(e, ts.Surface);
            var cal = AnyScreen.CalOf(calKey);
            if (LoggedScreens.Add(calKey))
                Log.Write($"Proof 2: aiming at tagged screen {calKey} ('{ts.Lcd.GetSurfaceEffectiveDisplayName(ts.Surface)}', {ts.Lcd.SurfaceCount} surface(s)); rectangle: {cal?.Source ?? "NONE"}");
            if (det.Entities != null && Array.IndexOf(det.Entities, e) >= 0) missKey ??= key;

            // a switched-off / unpowered block's screen is dark (the game stops drawing it): no touch targets there -
            // except a terminal screen that is switched off: it shows its STANDBY page with POWER UP (proof 16)
            var state = ts.Lcd.GetSurfaceState(ts.Surface);
            if (diag != null && diag.Length < 3000)
            {
                var hh = cal == null ? null : AnyScreen.Hit(cal, new[] { o.X, o.Y, o.Z }, new double[] { d.X, d.Y, d.Z }, 1000);
                diag.Append($"\n   {key} s{ts.Surface} dist={(rayO - block.Position).Length():F1} cal={(cal != null)} dark={e.Data.Has<DisabledTag>()} "
                    + (hh is { } q ? $"HIT k={q.K:F2} u={q.U:F2} v={q.V:F2}" : "miss"));
            }
            bool dark = e.Data.Has<DisabledTag>() && !((byte)state.Content == Skins.Terminal
                                                        && Find<PowerableBlockComponent>(e) is { Enabled: false });
            if (dark || cal == null) continue;
            if (AnyScreen.Hit(cal, new[] { o.X, o.Y, o.Z }, new double[] { d.X, d.Y, d.Z }, reach) is not { } h) continue;
            if (h.K > blocker + 0.15) continue;   // something solid in front
            if (best == null || h.K < best.Value.K)
            {
                var (cu, cv) = AnyScreen.Unrotate((int)state.Orientation, h.U, h.V);   // LCD Orientation setting
                best = (e, key, cu, cv, h.K);
            }
        }
        if (diag != null) { diag.Append($"\n   -> {(best is { } bb ? bb.Key : "nothing")} (reach {reach:F1}, blocker {(blocker == double.MaxValue ? "none" : blocker.ToString("F1"))})"); Log.Write(diag.ToString()); }
        if (best is { } b)
        {
            AnyScreen.SetAim(b.Key, WorldPos(b.E), b.U, b.V, BlockKey(b.E));
            return (b.Key, true);
        }
        AnyScreen.SetAim(missKey, null, -1, -1);
        return (missKey, false);
    }

    /// <summary>Redraw tagged surfaces when the panel changed (called from TickFsrMask postfix).</summary>
    private static readonly ConditionalWeakTable<LcdPanelSurfaceRenderComponent, Dictionary<int, int>> DrawnScreens = new();
    private static double _drawMs, _drawWorst, _paintMs, _paintWorst; private static int _draws, _paints; private static long _drawLogAt; private static string _drawWorstKey = "";
    private static string _paintWorstKey = "";
    private static readonly Dictionary<string, int> _lastVer = new();
    private static readonly Dictionary<string, (int Aim, int Data)> _drawsBy = new();
    private static void NoteDraw(double ms, Entity owner, int surface)
    {
        _paintMs += ms; _paints++;
        if (ms <= _paintWorst) return;
        _paintWorst = ms;
        string name = "";
        try { if (TaggedSurfaceAt(owner, surface) is { } ts) name = ts.Lcd.GetSurfaceEffectiveDisplayName(ts.Surface); } catch { }
        _paintWorstKey = $"{ScreenKey(owner, surface)} '{name}'";
    }

    private static void TickAny(LcdPanelSurfaceRenderComponent r)
    {
        var e = r.Entity;
        var all = TaggedSurfaces(e);
        if (all.Count == 0) return;
        SeenScreens[e] = Environment.TickCount64;   // proof 23b: aimable from further than the interaction ray
        // proof 28b: each screen redraws only when ITS picture would change (its own data, or it is the one aimed at)
        var drawn = DrawnScreens.GetOrCreateValue(r);
        double[]? pos = null;
        LcdPanelSurfaceContext[]? ctxs = null;
        foreach (var ts in all)
        {
            pos ??= WorldPos(e);
            string key = ScreenKey(e, ts.Surface);
            // proof 28c: screens out of view wait (they redraw as soon as they come into view)
            if (!AnyScreen.InView(pos) && !AnyScreen.OnScreen(key)) continue;
            int now = unchecked(AnyScreen.VersionFor(key) * 31 + BlockPanel.SigOf(pos, ts.Surface, BlockKey(e))
                      + (PagingScreens.ContainsKey((e, ts.Surface)) ? (int)(Environment.TickCount64 / PageMs) * 7919 : 0)
                      + (AnyScreen.ManagedTarget(key) is int mt ? BlockPanel.SigOf(pos, mt, BlockKey(e)) * 17 : 0)   // step 3: the screen it edits
                      + (OwnDoorState(e) is { } own ? own.Word.GetHashCode() : 0));   // a door's own panel follows the door
            if (drawn.TryGetValue(ts.Surface, out int was) && was == now) continue;
            drawn[ts.Surface] = now;
            // lag hunt: was it the aim (cursor / hover / menu) or the screen's data that changed?
            int ver = AnyScreen.VersionFor(key);
            bool aimRedraw = _lastVer.TryGetValue(key, out int lv) && lv != ver;
            _lastVer[key] = ver;
            var by = _drawsBy.TryGetValue(key, out var b) ? b : default;
            _drawsBy[key] = aimRedraw ? (by.Aim + 1, by.Data) : (by.Aim, by.Data + 1);
            ctxs ??= _surfaces!.GetValue(r) as LcdPanelSurfaceContext[];
            if (ctxs == null) return;
            long t0 = Stopwatch.GetTimestamp();
            foreach (var ctx in ctxs)
                if (ctx.SurfaceIndex == ts.Surface) _rebuild!.Invoke(r, new object[] { ctx });
            // lag hunt: how often and how long screens redraw (logged at most every 10 s)
            double ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            _drawMs += ms; _draws++;
            if (ms > _drawWorst) { _drawWorst = ms; _drawWorstKey = key; }
            long nowMs = Environment.TickCount64;
            if (nowMs - _drawLogAt > 10000)
            {
                if (_draws > 0 && _drawLogAt > 0)
                {
                    string top = string.Join(", ", _drawsBy.OrderByDescending(p => p.Value.Aim + p.Value.Data).Take(6)
                        .Select(p => $"{p.Key} {p.Value.Aim + p.Value.Data} ({p.Value.Aim} aim, {p.Value.Data} data)"));
                    Log.Write($"Lag hunt: {_draws} screen redraws on {_drawsBy.Count} screens in {(nowMs - _drawLogAt) / 1000.0:F0} s, {_drawMs:F0} ms total, worst {_drawWorst:F1} ms on {_drawWorstKey}; drawing {_paints} pictures {_paintMs:F0} ms, worst {_paintWorst:F1} ms on {_paintWorstKey}; most redrawn: {top}");
                }
                _drawLogAt = nowMs; _draws = 0; _drawMs = 0; _drawWorst = 0; _paints = 0; _paintMs = 0; _paintWorst = 0; _drawsBy.Clear();
            }
        }
    }

    /// <summary>Draw the block panel (proof 3) on a themed surface, in render-target pixels, and record its touch targets.</summary>
    private static void RenderAny(Entity owner, LcdContentRendererSessionComponent session, IDrawBatch batch, LcdPanelSurfaceContext surface)
    {
        if (TaggedSurfaceAt(owner, surface.SurfaceIndex) is not { } ts) return;
        _cullY0 = _cullY1 = 0;   // a picture that threw mid-list must not leave culling on
        _ox = _oy = 0;
        var ui = ((RenderContracts)_rendererContracts!.GetValue(session)!).GetUISystem();
        var font = ui.GetFont(Singleton<DefinitionManager>.Instance.GetConfiguration<LcdCoreConfiguration>().Fonts[0]);
        float W = surface.Definition.Resolution.X, H = surface.Definition.Resolution.Y;
        var orient = ts.Lcd.GetSurfaceState(ts.Surface).Orientation;
        _lcdFontPx = ts.Lcd.GetSurfaceState(ts.Surface).FontSize;
        _wantsPaging = false;
        if (orient is LcdScreenOrientation.Deg90 or LcdScreenOrientation.Deg270) (W, H) = (H, W);   // proof 23b: the game swaps the render target
        string calKey = AnyScreen.CalKey(ts.Lcd.Definition.Guid, ts.Surface);
        // a glass that shows only a window of its picture (vanilla Terminal panels): the canvas is that window
        if (AnyScreen.CalOf(calKey)?.Win is { Length: 4 } win && orient == LcdScreenOrientation.Deg0)
        {
            float u0 = (float)Math.Clamp(win[0], 0, 1), u1 = (float)Math.Clamp(win[1], 0, 1), v0 = (float)Math.Clamp(win[2], 0, 1), v1 = (float)Math.Clamp(win[3], 0, 1);
            if (u1 - u0 > 0.05f && v1 - v0 > 0.05f) { _ox = u0 * W; _oy = (1 - v1) * H; W *= u1 - u0; H *= v1 - v0; }
        }
        string key = ScreenKey(owner, ts.Surface);
        var v = AnyScreen.ViewFor(key);
        var st = BlockPanel.StateNear(WorldPos(owner), ts.Surface, BlockKey(owner));
        var sk = Skins.ForContent((byte)ts.Lcd.GetSurfaceState(ts.Surface).Content);
        if (st?.Os is { } osInfo && (byte)ts.Lcd.GetSurfaceState(ts.Surface).Content is Skins.Terminal or Skins.Info) sk = Skins.ByStyle(osInfo.Style);   // proof 24: the grid's style
        // the skin's palette, under the names the drawing below uses (locals shadow the vending colours)
        ColorSRGB Navy = Hex(sk.Bg), PanelBg = Hex(sk.Panel), Line = Hex(sk.Line), TextCol = Hex(sk.Text), Muted = Hex(sk.Muted),
            Cyan = Hex(sk.Accent), Green = Hex(sk.Good), Amber = Hex(sk.Warn), Gold = Hex(sk.Warn), Red = Hex(sk.Bad),
            BtnGreen = Hex(sk.BtnOn), BtnRed = Hex(sk.BtnOff), Strip = Hex(sk.Strip), TabOn = Hex(sk.TabActive), RunBg = Hex(sk.Running);
        // step 2: physically small glass (cockpit screens) - scale the UI up so text is at least ~1 cm tall
        _uiScale = 1;
        if (AnyScreen.CalOf(calKey) is { } glass)
        {
            double gu = Math.Sqrt(glass.U.Sum(x => x * x)), gv = Math.Sqrt(glass.V.Sum(x => x * x)), side = Math.Min(gu, gv);
            if (side > 0.01) _uiScale = (float)Math.Clamp(0.020 / (0.036 * side), 1.0, 2.6);   // 33c: 2 cm - read from a seat
        }
        if (LoggedScreens.Add("draw:" + calKey)) Log.Write($"Proof 3: drawing block panel on {calKey}, RT {W}x{H}, state {(st != null ? "found" : "not yet")}, UI scale {_uiScale:F2}");
        var btns = new List<AnyScreen.Btn>();

        void B(string id, float x, float y, float w, float h, string label, ColorSRGB fill, float px, bool enabled = true)
        {
            bool hov = v.Hover == id && enabled;
            Fill(batch, x, y, w, h, hov ? Cyan : Line);
            float bw = Math.Max(2, h * (hov ? 0.07f : 0.035f));
            Fill(batch, x + bw, y + bw, w - 2 * bw, h - 2 * bw, enabled ? fill : PanelBg);
            Text(batch, font, label, x + w / 2, y + (h - px) / 2, px, enabled ? TextCol : Line, true, w * 0.9f);
            if (enabled) btns.Add(new AnyScreen.Btn(id, x / W, y / H, w / W, h / H));
        }

        _drawOwner = owner; _drawSurface = ts.Surface;
        // step 3: a cockpit's other screens show only their widgets (no header); the main display sets them up
        if (st != null && IsOsContent((byte)ts.Lcd.GetSurfaceState(ts.Surface).Content) && CockpitMain(owner, ts.Lcd) is int cmain and >= 0 && cmain != ts.Surface)
        {
            RenderCockpitScreen(batch, font, W, H, st, v, sk, key, btns, ScreenKey(owner, cmain), ts.Surface);
            Finish();
            return;
        }

        // a door's own little panel: one big door button and nothing else (Rikki 2026-12-09)
        if (_ox + _oy > 0 && OwnDoorState(owner) is { } door)
        {
            bool hov = v.Hover == "door", open = door.Word is "OPEN" or "OPENING", moving = door.Level == 2;
            var col = moving ? Amber : open ? BtnGreen : BtnRed;
            Fill(batch, 0, 0, W, H, Navy);
            float m = W * 0.06f, bw = Math.Max(2, W * (hov ? 0.035f : 0.02f));
            Fill(batch, m, m, W - 2 * m, H - 2 * m, hov ? Cyan : Line);
            Fill(batch, m + bw, m + bw, W - 2 * (m + bw), H - 2 * (m + bw), hov ? Hex(sk.Panel) : PanelBg);
            Fill(batch, m + bw, m + bw, W - 2 * (m + bw), H * 0.05f, col);
            Text(batch, font, "DOOR", W / 2, H * 0.22f, H * 0.07f, Muted, true, W * 0.7f);
            Text(batch, font, door.Word, W / 2, H * 0.36f, H * 0.13f, moving ? Amber : open ? Green : TextCol, true, W * 0.76f);
            Text(batch, font, moving ? "..." : open ? "PRESS TO CLOSE" : "PRESS TO OPEN", W / 2, H * 0.62f, H * 0.05f, hov ? Cyan : Muted, true, W * 0.76f);
            btns.Add(new AnyScreen.Btn("door", 0, 0, 1, 1));
            Finish();
            return;
        }

        bool small = SmallScreen(W, H);   // proof 28: keyboard strips / tiny screens get the compact strip below
        if (st?.Term != null && !small && (byte)ts.Lcd.GetSurfaceState(ts.Surface).Content is Skins.Terminal or Skins.Info)
        {
            RenderTerminal(batch, font, W, H, st, v, sk, key, btns);
            Finish();
            return;
        }
        if (st?.Info != null && !small && (byte)ts.Lcd.GetSurfaceState(ts.Surface).Content == Skins.Info)
        {
            RenderInfo(batch, font, W, H, st, v, sk, key, btns);
            Finish();
            return;
        }
        if (st?.Prod != null && !small && (byte)ts.Lcd.GetSurfaceState(ts.Surface).Content == Skins.Production)
        {
            RenderProduction(batch, font, W, H, st, v, sk, btns);
            Finish();
            return;
        }

        Fill(batch, 0, 0, W, H, Navy);
        bool compact = small;
        float hh = compact ? H * 0.40f : H * 0.15f;
        DecorBackground(batch, font, sk, W, H, hh);

        if (st == null)
        {
            Text(batch, font, "CONNECTING...", W / 2, H / 2 - H * 0.05f, H * 0.1f, Muted, true, W * 0.9f);
            Finish();
            return;
        }

        // header: name + state word
        var (word, level) = BlockPanel.StatusWord(st);
        var wordCol = level == 0 ? Green : level == 1 ? Amber : Red;
        float nameX = DecorLogo(batch, sk, W, H, hh);
        Text(batch, font, st.Name.ToUpperInvariant(), nameX, hh * 0.22f, hh * 0.45f, sk.Decor == Decor.Belter ? Cyan : TextCol, false, W * 0.62f - (nameX - W * 0.03f));
        Text(batch, font, word, W * 0.83f, hh * 0.27f, hh * 0.36f, wordCol, true, W * 0.3f);
        Fill(batch, W * 0.03f, hh, W * 0.94f, Math.Max(2, H * 0.004f), Line);

        if (st.Clock is { } ck)
        {
            float top = hh + H * 0.04f, kx = W * 0.03f, kw = W * 0.94f;
            int s = ck.Seconds;
            string time = $"{s / 3600:00}:{s / 60 % 60:00}:{s % 60:00}";
            string punch = ck.OnShift ? "CLOCK OUT" : "CLOCK IN";
            var punchCol = ck.OnShift ? BtnRed : BtnGreen;
            if (compact)
            {
                float bh = H - top - H * 0.08f;
                Text(batch, font, ck.OnShift ? time : "OFF SHIFT", kx, top + bh * 0.15f, bh * 0.55f, ck.OnShift ? Green : Muted, false, W * 0.6f);
                B("clock:punch", W * 0.68f, top, W * 0.29f, bh, punch, punchCol, bh * 0.32f);
            }
            else
            {
                // left: shift state, big timer, figures
                Text(batch, font, ck.OnShift ? "ON SHIFT" : "OFF SHIFT", kx, top, H * 0.05f, ck.OnShift ? Green : Muted, false, kw * 0.55f);
                Text(batch, font, time, kx, top + H * 0.07f, H * 0.15f, ck.OnShift ? TextCol : Line, false, kw * 0.58f);
                float y = top + H * 0.27f, px = H * 0.045f;
                void Row(string label, string value, ColorSRGB col)
                {
                    Text(batch, font, label, kx, y, px, Muted, false, kw * 0.25f);
                    Text(batch, font, value, kx + kw * 0.26f, y, px, col, false, kw * 0.32f);
                    y += px * 1.5f;
                }
                Row("RATE", $"{ck.Rate} CR / MIN", TextCol);
                Row("EARNED", $"{ck.Earned} CR", Gold);
                Row("YOUR CREDITS", ck.Balance is { } b ? $"{b:F0} CR" : "--", Green);
                if (ck.LastShift != "") Row("LAST SHIFT", ck.LastShift, Muted);

                // right: the punch button, owner controls under it
                float rx = kx + kw * 0.62f, rw = kw * 0.38f, ph = H * 0.30f;
                B("clock:punch", rx, top, rw, ph, punch, punchCol, ph * 0.2f);
                if (ck.CanAdmin)
                {
                    float oy = top + ph + H * 0.05f, oh = H * 0.09f, g = rw * 0.04f, half = (rw - g) / 2;
                    Text(batch, font, "OWNER", rx, oy - H * 0.045f, H * 0.035f, Muted, false, rw);
                    B("clock:rate-", rx, oy, half, oh, "RATE -", Strip, oh * 0.4f);
                    B("clock:rate+", rx + half + g, oy, half, oh, "RATE +", Strip, oh * 0.4f);
                }
                Text(batch, font, $"LEAVING {Tuning.Current.ClockRange:F0} M ENDS YOUR SHIFT  //  MAX {Tuning.Current.ClockMaxMinutes / 60} H PAID",
                     W / 2, H * 0.86f, H * 0.032f, Line, true, kw);
            }
            if (v.Status != "")
            {
                float sh = H * 0.08f;
                Fill(batch, 0, H - sh, W, sh, Strip);
                Text(batch, font, v.Status.ToUpperInvariant(), W / 2, H - sh + sh * 0.22f, sh * 0.55f, Gold, true, W * 0.9f);
            }
            DecorFrame(batch, font, sk, W, H);
            Finish();
            return;
        }

        if (compact)
        {
            float y = hh + H * 0.08f, bh = H - y - H * 0.08f;
            if (st.HasPowerSwitch)
                B("power", W * 0.72f, y, W * 0.25f, bh, st.Enabled ? "POWER ON" : "POWER OFF", st.Enabled ? BtnGreen : BtnRed, bh * 0.4f);
            string line = v.Status != "" ? v.Status : st.Problem ?? st.Activity ?? "";
            Text(batch, font, line.ToUpperInvariant(), W * 0.03f, y + bh * 0.25f, bh * 0.4f, st.Problem != null && v.Status == "" ? Gold : Cyan, false, W * 0.66f);
            Finish();
            return;
        }

        // page tabs (only the pages this block has)
        var tabs = BlockPanel.TabsOf(st);
        string tab = tabs.Contains(v.Tab) ? v.Tab : BlockPanel.TabStatus;
        float ty = hh + H * 0.025f, tH = H * 0.09f, gap = W * 0.015f;
        float tw = (W * 0.94f - gap * (tabs.Count - 1)) / tabs.Count;
        for (int i = 0; i < tabs.Count; i++)
            B("tab:" + tabs[i], W * 0.03f + i * (tw + gap), ty, tw, tH, BlockPanel.TabLabel(tabs[i]),
              tabs[i] == tab ? TabOn : Strip, tH * 0.45f);
        float cy = ty + tH + H * 0.03f, cb = H * 0.95f, lx = W * 0.03f, cw = W * 0.94f;

        switch (tab)
        {
            case BlockPanel.TabStatus:
            {
                float bx = lx, colX = lx;
                if (st.HasPowerSwitch)
                {
                    float bh = (cb - cy) * 0.42f;
                    B("power", lx, cy, cw * 0.32f, bh, st.Enabled ? "POWER ON" : "POWER OFF", st.Enabled ? BtnGreen : BtnRed, bh * 0.28f);
                    colX = lx + cw * 0.36f;
                }
                float y = cy, px = H * 0.05f;
                void Line1(string t, ColorSRGB c) { Text(batch, font, t, colX, y, px, c, false, lx + cw - colX); y += px * 1.45f; }
                Line1(st.Functional ? (st.Working ? "SYSTEMS NOMINAL" : "STANDBY") : "STRUCTURAL DAMAGE", st.Working ? Green : Amber);
                if (st.Activity != null) Line1(st.Activity, Cyan);
                if (st.Problem != null) Line1("BLOCKED: " + st.Problem, Gold);
                foreach (var inv in st.Inventories) Line1($"{inv.Label}  {inv.Fill * 100:F0}% FULL  ({inv.Items.Count} TYPES)", Muted);
                if (st.Queue != null) Line1($"QUEUE  {st.Queue.Count} JOB(S)", Muted);

                // what the panel was built from
                float py = Math.Max(y, st.HasPowerSwitch ? cy + (cb - cy) * 0.5f : y) + H * 0.02f;
                Text(batch, font, "DETECTED SYSTEMS", lx, py, H * 0.04f, Line, false);
                py += H * 0.055f;
                string all = string.Join("  /  ", st.Parts).ToUpperInvariant();
                foreach (var chunk in Wrap(all, 70))
                {
                    if (py > cb - H * 0.035f) break;
                    Text(batch, font, chunk, lx, py, H * 0.035f, Muted, false, cw);
                    py += H * 0.045f;
                }
                break;
            }
            case BlockPanel.TabInventory:
            {
                int n = Math.Min(3, st.Inventories.Count);
                float colW = (cw - gap * (n - 1)) / n, rowH = H * 0.075f;
                for (int c = 0; c < n; c++)
                {
                    var inv = st.Inventories[c];
                    float x = lx + c * (colW + gap), y = cy;
                    Text(batch, font, $"{inv.Label}  {inv.Fill * 100:F0}%", x, y, H * 0.045f, TextCol, false, colW);
                    y += H * 0.06f;
                    Fill(batch, x, y, colW, H * 0.018f, Strip);
                    Fill(batch, x, y, colW * (float)Math.Clamp(inv.Fill, 0, 1), H * 0.018f, inv.Fill > 0.9 ? Amber : Cyan);
                    y += H * 0.035f;
                    if (inv.Items.Count == 0) Text(batch, font, "EMPTY", x, y, H * 0.04f, Line, false);
                    int fit = (int)((cb - y) / rowH);
                    for (int i = 0; i < inv.Items.Count && i < fit; i++)
                    {
                        var it = inv.Items[i];
                        bool last = i == fit - 1 && inv.Items.Count > fit;
                        if (last) { Text(batch, font, $"+{inv.Items.Count - i} MORE", x, y + rowH * 0.2f, rowH * 0.5f, Muted, false); break; }
                        if (Tuning.Current.ShowIcons && IconOf(it.Id) is { } icon) Image(batch, icon, x, y + rowH * 0.05f, rowH * 0.9f, rowH * 0.9f, it.Name);
                        Text(batch, font, it.Name.ToUpperInvariant(), x + rowH * 1.05f, y + rowH * 0.22f, rowH * 0.48f, TextCol, false, colW * 0.62f);
                        string amt = Amount(it.Amount);
                        Text(batch, font, amt, x + colW - colW * 0.15f, y + rowH * 0.22f, rowH * 0.48f, Green, true, colW * 0.28f);
                        y += rowH;
                    }
                }
                break;
            }
            case BlockPanel.TabQueue:
            {
                var q = st.Queue!;
                float rowH = H * 0.09f, y = cy;
                if (q.Count == 0) Text(batch, font, "QUEUE EMPTY - ADD JOBS IN THE TERMINAL", W / 2, cy + H * 0.1f, H * 0.05f, Muted, true, cw);
                int fit = (int)((cb - H * 0.06f - y) / (rowH + H * 0.01f));
                for (int i = 0; i < q.Count && i < fit; i++)
                {
                    var e = q[i];
                    string id = e.Running ? "dq:run" : "dq:" + i;
                    bool hov = v.Hover == id;
                    Fill(batch, lx, y, cw, rowH, hov ? Cyan : Line);
                    float bw = Math.Max(2, rowH * (hov ? 0.07f : 0.035f));
                    Fill(batch, lx + bw, y + bw, cw - 2 * bw, rowH - 2 * bw, e.Running ? RunBg : PanelBg);
                    if (Tuning.Current.ShowIcons && e.ItemId != "" && IconOf(e.ItemId) is { } icon) Image(batch, icon, lx + rowH * 0.1f, y + rowH * 0.08f, rowH * 0.84f, rowH * 0.84f, e.Name);
                    Text(batch, font, e.Name.ToUpperInvariant(), lx + rowH * 1.1f, y + rowH * 0.25f, rowH * 0.48f, TextCol, false, cw * 0.5f);
                    Text(batch, font, $"x{e.Times}", lx + cw * 0.68f, y + rowH * 0.25f, rowH * 0.48f, Gold, true, cw * 0.12f);
                    Text(batch, font, e.Running ? "RUNNING" : "QUEUED", lx + cw * 0.86f, y + rowH * 0.28f, rowH * 0.4f, e.Running ? Green : Muted, true, cw * 0.2f);
                    btns.Add(new AnyScreen.Btn(id, lx / W, y / H, cw / W, rowH / H));
                    y += rowH + H * 0.01f;
                }
                if (q.Count > 0) Text(batch, font, "TAP A JOB TO REMOVE IT", W / 2, cb - H * 0.045f, H * 0.035f, Line, true, cw);
                break;
            }
        }

        if (v.Status != "")
        {
            float sh = H * 0.08f;
            Fill(batch, 0, H - sh, W, sh, Strip);
            Text(batch, font, v.Status.ToUpperInvariant(), W / 2, H - sh + sh * 0.22f, sh * 0.55f, Gold, true, W * 0.9f);
        }
        DecorFrame(batch, font, sk, W, H);
        Finish();

        void Finish()
        {
            if (_wantsPaging) PagingScreens[(owner, ts.Surface)] = 0; else PagingScreens.TryRemove((owner, ts.Surface), out _);
            AnyScreen.SetLayout(key, btns.ToArray(), Math.Min(W, H) < 360 || _uiScale > 1.2f);   // step 2: snap pointer on small screens
            if (v.U >= 0) Fill(batch, (float)(v.U * W) - H * 0.012f, (float)(v.V * H) - H * 0.012f, H * 0.024f, H * 0.024f, C(0xff, 0x40, 0x40));
        }
    }

    private static string Amount(double a) => a >= 1000 ? $"{a / 1000:F1}K" : a >= 100 || Math.Abs(a - Math.Round(a)) < 0.05 ? $"{a:F0}" : $"{a:F1}";

    private static IEnumerable<string> Wrap(string s, int max)
    {
        while (s.Length > max)
        {
            int cut = s.LastIndexOf(' ', max);
            if (cut <= 0) cut = max;
            yield return s[..cut];
            s = s[cut..].TrimStart();
        }
        if (s.Length > 0) yield return s;
    }
}
