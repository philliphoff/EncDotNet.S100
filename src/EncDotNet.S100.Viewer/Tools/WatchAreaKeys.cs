using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using EncDotNet.S100.Viewer.Services.Watch;

namespace EncDotNet.S100.Viewer.Tools;

/// <summary>
/// The watch-area drawing's Delete key (mock A5): removes the selected
/// corner while a drawing is open and the map has focus, never while typing.
/// Enter (Done), Backspace and Esc (Cancel) are the map tools' own keys.
/// </summary>
internal static class WatchAreaKeys
{
    /// <summary>Handles the key under <paramref name="root"/>, ahead of the focused control.</summary>
    /// <param name="root">The window to listen on.</param>
    /// <param name="editor">The drawing.</param>
    /// <param name="isMap">Whether a focused visual belongs to the map.</param>
    public static void Attach(InputElement root, WatchAreaEditor editor, Func<Visual, bool>? isMap = null)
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

    /// <summary>Applies the key, if it's the drawing's in <paramref name="scope"/>.</summary>
    /// <returns><c>true</c> when the key was handled.</returns>
    internal static bool Handle(WatchAreaEditor editor, Key key, KeyModifiers modifiers, RouteEditorKeys.KeyScope scope)
    {
        if (!editor.IsActive || scope != RouteEditorKeys.KeyScope.Map || modifiers != KeyModifiers.None)
            return false;
        return key == Key.Delete && editor.SelectedVertex is { } selected && editor.RemoveVertex(selected);
    }
}
