using System.Diagnostics;
using Godot;

internal static class WebArenaOpening
{
    private static bool _waiting;

    [Conditional("GODOT_WEB")]
    internal static void OnSceneChange(bool entering)
    {
        if (entering && _waiting) return;
        _waiting = entering;
        Signal(entering ? "show" : "cancel");
    }

    [Conditional("GODOT_WEB")]
    internal static void OnFirstSnapshot()
    {
        if (!_waiting) return;
        _waiting = false;
        Signal("ready");
    }

    private static void Signal(string action)
    {
        try { JavaScriptBridge.Eval("window.uwArenaOpening?." + action + "()", true); }
        catch (System.Exception) { /* A missing overlay must never prevent play. */ }
    }
}
