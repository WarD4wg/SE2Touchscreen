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
    internal const LcdPanelContent ThemedContent = (LcdPanelContent)2;
    private const string ThemedLabel = "Themed UI";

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

    /// <summary>UI thread: add "Themed UI" to any LcdPanelContent option list.</summary>
    private static void ReloadOptionsPostfix(EnumPropertyElement __instance)
    {
        var opts = __instance.Options;
        if (opts.Count == 0 || opts[0].Value is not LcdPanelContent) return;
        foreach (var o in opts) if (o.Value is LcdPanelContent c && c == ThemedContent) return;
        var themed = new OptionViewModel(ThemedContent, __instance.Value is LcdPanelContent cur && cur == ThemedContent);
        opts.Add(themed);
        _registerOption!.Invoke(__instance, new object[] { themed });
    }

    private static void EnumLabelPostfix(object? value, ref object? __result)
    {
        if (value is LcdPanelContent c && c == ThemedContent) __result = ThemedLabel;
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

    /// <summary>The block's first surface set to Content "Themed UI" (never the vending machine's own screen).</summary>
    private static (LcdMultiPanelComponent Lcd, int Surface)? TaggedSurface(Entity? e)
    {
        if (e == null || VendingLcdOf(e) != null) return null;
        var lcd = Find<LcdMultiPanelComponent>(e);
        if (lcd == null) return null;
        try
        {
            for (int i = 0; i < lcd.SurfaceCount; i++)
                if (lcd.GetSurfaceState(i).Content == ThemedContent) return (lcd, i);
        }
        catch { }
        return null;
    }

    private static string ScreenKey(Entity e, int surface) => EntityKey(e) + "#" + surface;

    /// <summary>Aim at tagged screens: the view ray against the screen rectangle measured from the block model.</summary>
    private static (string? Key, bool On) AimAny(in DetectionBatch det)
    {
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
            var cal = AnyScreen.CalOf(calKey);
            if (LoggedScreens.Add(calKey))
                Log.Write($"Proof 2: aiming at tagged screen {calKey} ('{ts.Lcd.GetSurfaceEffectiveDisplayName(ts.Surface)}', {ts.Lcd.SurfaceCount} surface(s)); rectangle: {cal?.Source ?? "NONE"}");

            if (cal != null && AnyScreen.Hit(cal, new[] { o.X, o.Y, o.Z }, new double[] { d.X, d.Y, d.Z }, Tuning.Current.MaxDistance) is { } h)
            {
                AnyScreen.SetAim(key, h.U, h.V);
                return (key, true);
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
            : !calibrated ? "NO SCREEN DATA FOR THIS SURFACE"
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
