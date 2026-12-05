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

namespace SE2Touchscreen.Game;

/// <summary>Proof 2, game side: touchscreens on any LCD surface tagged "#UI" (see AnyScreen.cs).</summary>
internal static partial class Hooks
{
    private static readonly DigitalInput CalibrateKey = PluginKeys.Get("calibrate", "Keyboard::Home");
    private static bool _calWasDown;
    private static bool _loggedHitMode;
    private static readonly string CalLabel = PluginKeys.Label("calibrate", "Keyboard::Home");
    private static readonly ConditionalWeakTable<Entity, string> EntityIds = new();
    private static int _nextEntityId;
    private static readonly HashSet<string> LoggedScreens = new();

    /// <summary>Client-side id for an entity (only used to tell screens apart on this client).</summary>
    private static string EntityKey(Entity e)
    {
        if (!EntityIds.TryGetValue(e, out var id)) { id = "e" + Interlocked.Increment(ref _nextEntityId); EntityIds.AddOrUpdate(e, id); }
        return id;
    }

    /// <summary>The block's first surface whose text starts with "#UI" (never the vending machine's own screen).</summary>
    private static (LcdMultiPanelComponent Lcd, int Surface)? TaggedSurface(Entity? e)
    {
        if (e == null || VendingLcdOf(e) != null) return null;
        var lcd = Find<LcdMultiPanelComponent>(e);
        if (lcd == null) return null;
        try
        {
            for (int i = 0; i < lcd.SurfaceCount; i++)
                if (AnyScreen.IsTagged(lcd.GetSurfaceState(i).Text)) return (lcd, i);
        }
        catch { }
        return null;
    }

    private static string ScreenKey(Entity e, int surface) => EntityKey(e) + "#" + surface;

    /// <summary>Aim at tagged screens, and the calibrate key. Returns the aimed screen key and whether the aim is on it.</summary>
    private static (string? Key, bool On) AimAny(in DetectionBatch det)
    {
        bool calDown;
        try { calDown = Singleton<InputDeviceManager>.Instance.Keyboard?.GetDigitalState(CalibrateKey) ?? false; }
        catch { calDown = false; }
        bool calPressed = calDown && !_calWasDown;
        _calWasDown = calDown;

        if (det.Entities == null) { AnyScreen.SetAim(null, -1, -1); return (null, false); }
        for (int i = 0; i < det.Entities.Length; i++)
        {
            var e = det.Entities[i];
            if (TaggedSurface(e) is not { } ts) continue;

            WorldTransform block = e.Data.GetWorldTransform();
            var inv = Quaternion.Inverse(block.Orientation);
            Vector3D o = Vector3D.Transform(det.DetectionOrigin.Position - block.Position, inv);
            Vector3 d = Vector3.Transform(det.DetectionOrigin.Orientation.GetForward(), inv);
            string calKey = AnyScreen.CalKey(ts.Lcd.Definition.Guid, ts.Surface);
            string key = ScreenKey(e, ts.Surface);
            if (LoggedScreens.Add(calKey))
                Log.Write($"Proof 2: aiming at tagged screen {calKey} ('{ts.Lcd.GetSurfaceEffectiveDisplayName(ts.Surface)}', {ts.Lcd.SurfaceCount} surface(s)); calibrated: {AnyScreen.CalOf(calKey) != null}");

            if (calPressed && det.Positions != null && i < det.Positions.Length)
            {
                Vector3D hit = Vector3D.Transform(det.Positions[i] - block.Position, inv);
                AnyScreen.AddCorner(calKey, new[] { hit.X, hit.Y, hit.Z });
                Log.Write($"Proof 2: corner at block-local ({hit.X:F3},{hit.Y:F3},{hit.Z:F3}) for {calKey}");
            }

            if (AnyScreen.CalOf(calKey) is { } cal)
            {
                // Prefer the game's own raycast hit on this block (same source as the calibration corners);
                // fall back to our ray/plane intersection only when the batch has no hit position.
                (double U, double V)? uv;
                if (det.Positions != null && i < det.Positions.Length)
                {
                    Vector3D hp = Vector3D.Transform(det.Positions[i] - block.Position, inv);
                    uv = AnyScreen.HitPoint(cal, new[] { hp.X, hp.Y, hp.Z });
                    if (!_loggedHitMode) { _loggedHitMode = true; Log.Write("Proof 2: aim uses the game's raycast hit point."); }
                }
                else uv = AnyScreen.Hit(cal, new[] { o.X, o.Y, o.Z }, new double[] { d.X, d.Y, d.Z }, Tuning.Current.MaxDistance);
                if (uv is { } h) { AnyScreen.SetAim(key, h.U, h.V); return (key, true); }
            }
            AnyScreen.SetAim(key, -1, -1);
            return (key, false);
        }
        AnyScreen.SetAim(null, -1, -1);
        return (null, false);
    }

    /// <summary>Redraw tagged surfaces when the panel changed (called from TickFsrMask postfix).</summary>
    private static void TickAny(LcdPanelSurfaceRenderComponent r)
    {
        var e = r.Entity;
        if (TaggedSurface(e) is not { } ts) return;
        var drawn = DrawnVersion.GetOrCreateValue(r);
        int now = AnyScreen.Version;
        if (drawn.Value == now) return;
        drawn.Value = now;
        if (_surfaces!.GetValue(r) is LcdPanelSurfaceContext[] s)
            foreach (var ctx in s)
                if (ctx.SurfaceIndex == ts.Surface) _rebuild!.Invoke(r, new object[] { ctx });
    }

    /// <summary>Draw the test panel on a tagged surface (render target pixels).</summary>
    private static void RenderAny(Entity owner, LcdContentRendererSessionComponent session, IDrawBatch batch, LcdPanelSurfaceContext surface)
    {
        if (TaggedSurface(owner) is not { } ts || surface.SurfaceIndex != ts.Surface) return;
        var ui = ((RenderContracts)_rendererContracts!.GetValue(session)!).GetUISystem();
        var font = ui.GetFont(Singleton<DefinitionManager>.Instance.GetConfiguration<LcdCoreConfiguration>().Fonts[0]);
        float W = surface.Definition.Resolution.X, H = surface.Definition.Resolution.Y;
        string calKey = AnyScreen.CalKey(ts.Lcd.Definition.Guid, ts.Surface);
        var v = AnyScreen.ViewFor(ScreenKey(owner, ts.Surface));
        bool calibrated = AnyScreen.CalOf(calKey) != null;
        if (LoggedScreens.Add("draw:" + calKey)) Log.Write($"Proof 2: drawing tagged screen {calKey}, RT {W}x{H}");

        float u(double x) => (float)(x * W);
        float vv(double y) => (float)(y * H);
        float th = Math.Min(W, H);

        Fill(batch, 0, 0, W, H, Navy);
        Fill(batch, 0, 0, W, H * 0.012f, Cyan);
        Text(batch, font, "THEMED UI // TEST PANEL", W / 2, H * 0.04f, th * 0.07f, TextCol, true, W * 0.9f);
        Text(batch, font, ts.Lcd.GetSurfaceEffectiveDisplayName(ts.Surface).ToUpperInvariant(), W / 2, H * 0.13f, th * 0.045f, Muted, true, W * 0.9f);
        string status = v.Status != "" ? v.Status
            : !calibrated ? $"NOT CALIBRATED: aim at TOP-LEFT corner, press {CalLabel} ({AnyScreen.CornersSoFar(calKey)}/3)"
            : "AIM AND PRESS F";
        Text(batch, font, status.ToUpperInvariant(), W / 2, H * 0.205f, th * 0.04f, calibrated ? Cyan : Gold, true, W * 0.92f);

        for (int i = 0; i < AnyScreen.Buttons; i++)
        {
            var b = AnyScreen.Button(i);
            bool on = v.Toggles[i], hov = v.Hover == i;
            Fill(batch, u(b.X), vv(b.Y), u(b.W), vv(b.H), hov ? Cyan : Line);
            float bw = th * (hov ? 0.012f : 0.006f);
            Fill(batch, u(b.X) + bw, vv(b.Y) + bw, u(b.W) - 2 * bw, vv(b.H) - 2 * bw, on ? BtnGreen : PanelBg);
            Text(batch, font, $"{i + 1}  {(on ? "ON" : "OFF")}", u(b.X + b.W / 2), vv(b.Y + b.H / 2) - th * 0.04f, th * 0.08f, TextCol, true, u(b.W) * 0.9f);
        }

        if (v.U >= 0) Fill(batch, u(v.U) - th * 0.01f, vv(v.V) - th * 0.01f, th * 0.02f, th * 0.02f, C(0xff, 0x40, 0x40));
    }
}
