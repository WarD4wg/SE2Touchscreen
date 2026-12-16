using Keen.VRage.Core;
using Keen.VRage.Core.Input;
using Keen.VRage.Input;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Library.Utils;
using SE2Core;

namespace SE2Touchscreen.Game;

/// <summary>
/// typing into a screen with the real keyboard (grid list search). While a screen is being typed into, an
/// extra input context with "capture all input" sits on top of the game's input stack, so movement, tools and the
/// toolbar stop receiving keys (the arrow keys too); the plugin reads the keys straight from the keyboard device; left /
/// right move the text cursor. Enter / looking away /
/// clicking elsewhere ends typing, Esc clears the text and ends it. See docs/PROOF9_FINDINGS.md section 3.
/// </summary>
internal static partial class Hooks
{
    private static InputContext? _typeContext;
    private static bool _typeContextFailed;
    private static readonly bool[] _keyWasDown = new bool[64];
    private static (DigitalInput In, char Ch)[]? _typeKeys;
    private static DigitalInput _kBack, _kEnter, _kEsc, _kLeft, _kRight;

    private static DigitalInput Key(string name) => KeyboardInputs.TryGetInputFromName("Keyboard::" + name) is InputId id ? new DigitalInput(id) : default;

    private static void BuildTypeKeys()
    {
        var list = new List<(DigitalInput, char)>();
        for (char c = 'A'; c <= 'Z'; c++) list.Add((Key(c.ToString()), c));
        for (char c = '0'; c <= '9'; c++) list.Add((Key("D" + c), c));
        for (char c = '0'; c <= '9'; c++) list.Add((Key("Numpad" + c), c));   // the number pad types too
        list.Add((Key("NumpadDecimal"), '.'));
        list.Add((Key("NumpadSubtract"), '-'));
        list.Add((Key("Space"), ' '));
        list.Add((Key("OemMinus"), '-'));
        list.Add((Key("OemPeriod"), '.'));
        _typeKeys = list.ToArray();
        _kBack = Key("Back"); _kEnter = Key("Enter"); _kEsc = Key("Escape"); _kLeft = Key("Left"); _kRight = Key("Right");
    }

    /// <summary>A capture-all context on top of the input stack (an unnamed-layer context definition, so nothing is replaced).</summary>
    private static InputContext? TypeContext()
    {
        if (_typeContext != null || _typeContextFailed) return _typeContext;
        try
        {
            InputContextDefinition? pick = null;
            foreach (var d in Singleton<DefinitionManager>.Instance.GetDefinitionsOfType<InputContextDefinition>())
            {
                if (d.Layer != null) continue;
                if (pick == null || d.CaptureAllInput && !pick.CaptureAllInput) pick = d;
            }
            if (pick == null) { _typeContextFailed = true; Log.Write("No unlayered input context definition - typing will not block movement."); return null; }
            _typeContext = new InputContext(pick);
            _typeContext.SetCaptureAllInput(true);
            Log.Write($"Typing context from '{pick.DebugName}' (definition captures all: {pick.CaptureAllInput}).");
        }
        catch (Exception ex) { _typeContextFailed = true; Log.Write($"Typing context failed: {ex.GetType().Name}: {ex.Message}"); }
        return _typeContext;
    }

    /// <summary>Out of a world: give back anything we hold (the typing input block, the toolbar lock). The aim updates
    /// that normally release them stop when the world goes, so they would otherwise stay held into the next one.</summary>
    internal static void ReleaseInput()
    {
        if (AnyScreen.TypingKey != null) AnyScreen.StopTyping();
        try { if (_typeContext is { IsActive: true } ctx) ctx.Deactivate(); } catch { }   // best effort: the context may be gone with the world
        _blockedToolbar = null;   // its component left with the world
        _repossessUntil = 0;
    }

    /// <summary>Every aim update: while typing, block game input and turn key presses into characters.</summary>
    private static void PollTyping((string? Key, bool On) any)
    {
        string? typing = AnyScreen.TypingKey;
        if (typing != null && (any.Key != typing || !any.On)) { AnyScreen.StopTyping(); typing = null; }   // looked away
        try
        {
            var ctx = typing != null ? TypeContext() : _typeContext;
            if (ctx != null)
            {
                if (typing != null && !ctx.IsActive) { ctx.Activate(); Log.Write("Typing - game input blocked."); }
                else if (typing == null && ctx.IsActive) { ctx.Deactivate(); Log.Write("Typing done - game input restored."); }
            }
        }
        catch (Exception ex) { if (LoggedTerm.Add("typectx")) Log.Write($"Typing context switch failed: {ex.GetType().Name}: {ex.Message}"); }

        if (_typeKeys == null) BuildTypeKeys();
        var kb = Singleton<InputDeviceManager>.Instance.Keyboard;
        if (kb == null) return;
        int n = 0;
        bool Edge(DigitalInput k)
        {
            bool down;
            try { down = kb.GetDigitalState(k); } catch { down = false; }
            bool hit = down && !_keyWasDown[n];
            _keyWasDown[n++] = down;
            return hit && typing != null;
        }
        foreach (var (k, c) in _typeKeys!) if (Edge(k)) AnyScreen.TypeChar(c);
        if (Edge(_kBack)) AnyScreen.TypeChar('\b');
        if (Edge(_kLeft)) AnyScreen.MoveCaret(-1);
        if (Edge(_kRight)) AnyScreen.MoveCaret(1);
        if (Edge(_kEnter)) AnyScreen.StopTyping();
        if (Edge(_kEsc)) { AnyScreen.TypeChar('\x1b'); AnyScreen.StopTyping(); }
    }
}
