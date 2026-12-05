using Keen.Game2.Simulation.StreamedUI.Terminal.ControlPanel.BlockDetails.Lcd;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Lcd;
using Keen.VRage.Core.Render;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Library.Extensions;
using Keen.VRage.Library.Utils;
using SE2Core;

namespace SE2Touchscreen.Game;

/// <summary>
/// Proof 7: art-led skins. Any mod can add pictures to the game's LCD image list (LcdCoreConfiguration.Images, the
/// "Text and Images" picker). Pictures whose file name starts with "TS_" are touchscreen art: the plugin finds them
/// by name (e.g. TS_Eros_Vending = the Eros vending machine background) and hides them from the vanilla picker.
/// Missing art = the code-drawn look, so a partial art set still works.
/// </summary>
internal static partial class Hooks
{
    public const string ArtPrefix = "TS_";

    public static Feature HideArtInPicker = null!;

    private static Dictionary<string, ResourceHandle>? _skinArt;

    private static void DeclareSkinArt()
    {
        HideArtInPicker = Feature.Define("Hide touchscreen art from the LCD image picker", f =>
            f.Postfix("Keen.Game2.Simulation.StreamedUI.Terminal.ControlPanel.BlockDetails.Lcd.LcdPanelBlockDetailModelServer", ".ctor", typeof(Hooks), nameof(PickerPostfix), allOverloads: true));
    }

    private static string ImageName(ResourceHandle<TextureAsset> h) =>
        h.TryGetFileHandle(out var fh) ? Path.GetFileNameWithoutExtension(fh.Path) : "";

    /// <summary>Touchscreen art by name ("TS_Eros_Vending"), or null when no loaded mod provides it.</summary>
    private static ResourceHandle? SkinArt(string name)
    {
        if (_skinArt == null)
        {
            _skinArt = new(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var h in Singleton<DefinitionManager>.Instance.GetConfiguration<LcdCoreConfiguration>().Images)
                {
                    string n = ImageName(h);
                    if (n.StartsWith(ArtPrefix, StringComparison.OrdinalIgnoreCase)) _skinArt[n] = h;
                }
                Log.Write($"Proof 7: touchscreen art in the LCD image list: {(_skinArt.Count == 0 ? "none" : string.Join(", ", _skinArt.Keys))}");
            }
            catch (Exception ex) { Log.Write($"Proof 7: reading the LCD image list failed: {ex.GetType().Name}: {ex.Message}"); }
        }
        return _skinArt.TryGetValue(name, out var r) ? r : null;
    }

    /// <summary>Terminal model built: drop TS_ art from the images players can pick for "Text and Images".</summary>
    private static void PickerPostfix(object __instance)
    {
        if (__instance is not LcdPanelBlockDetailModel model) return;
        var list = model.AvailableImages;
        int removed = 0;
        for (int i = list.Count - 1; i >= 0; i--)
            if (list[i].Name.StartsWith(ArtPrefix, StringComparison.OrdinalIgnoreCase)) { list.RemoveAt(i); removed++; }
        if (removed > 0 && LoggedImages.Add("picker")) Log.Write($"Proof 7: hid {removed} touchscreen art image(s) from the LCD image picker.");
    }
}
