using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;

namespace EncDotNet.S100.Viewer.Tools;

/// <summary>
/// Own ship's keys while it's selected on the map (own-ship UX design P3):
/// ←/→ course ±1° (Shift ±10°), ↑/↓ engine order a detent (Shift trim ±0.5 kn), Space hold
/// or resume, Esc deselects, Ctrl+Z (⌘Z) undoes the last map edit.
/// </summary>
/// <remarks>
/// They act only from the map (or with nothing focused), never in a text
/// field or another panel, and only while own ship is selected; otherwise
/// the keys go on to the Timeline and the route editor.
/// </remarks>
internal static class OwnShipKeys
{
    /// <summary>Handles own ship's keys under <paramref name="root"/>, ahead of the focused control.</summary>
    /// <param name="root">The window to listen on.</param>
    /// <param name="editor">The own-ship editor the keys act through.</param>
    /// <param name="isMap">Whether a focused visual belongs to the map.</param>
    public static void Attach(InputElement root, OwnShipMapEditor editor, Func<Visual, bool>? isMap = null)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(editor);

        root.AddHandler(
            InputElement.KeyDownEvent,
            (_, e) =>
            {
                if (e.Handled)
                    return;
                var focused = TopLevel.GetTopLevel(root)?.FocusManager?.GetFocusedElement() as Visual;
                if (Handle(editor, e.Key, e.KeyModifiers, RouteEditorKeys.ScopeOf(focused, root, isMap)))
                    e.Handled = true;
            },
            RoutingStrategies.Tunnel);
    }

    /// <summary>Applies the key, if it's an own-ship key in <paramref name="scope"/>.</summary>
    /// <returns><c>true</c> when the key was handled.</returns>
    internal static bool Handle(OwnShipMapEditor editor, Key key, KeyModifiers modifiers, RouteEditorKeys.KeyScope scope)
        => scope == RouteEditorKeys.KeyScope.Map && editor.HandleKey(key, modifiers);
}
