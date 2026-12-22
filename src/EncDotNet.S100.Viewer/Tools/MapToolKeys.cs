using System.Windows.Input;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace EncDotNet.S100.Viewer.Tools;

/// <summary>
/// Enter and Backspace for the active map tool: finish, and take back the last
/// input. A handler rather than window key bindings, because a binding runs
/// whatever has focus, so the keys would act on the map instead of the text in
/// a tool's own fields (the Cross section tab's, or a card's).
/// </summary>
internal static class MapToolKeys
{
    /// <summary>Handles the keys under <paramref name="root"/> ahead of the focused control, except a text box.</summary>
    /// <param name="root">The window to listen on.</param>
    /// <param name="commit">Finishes the active tool's input; can't execute without a tool.</param>
    /// <param name="backstep">Takes back its last input; can't execute without a tool.</param>
    public static void Attach(InputElement root, ICommand commit, ICommand backstep)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(commit);
        ArgumentNullException.ThrowIfNull(backstep);
        root.AddHandler(
            InputElement.KeyDownEvent,
            (_, e) =>
            {
                var command = e.Key switch
                {
                    Key.Enter => commit,
                    Key.Back => backstep,
                    _ => null,
                };
                if (command is null || e.Handled || e.KeyModifiers != KeyModifiers.None
                    || TopLevel.GetTopLevel(root)?.FocusManager?.GetFocusedElement() is TextBox
                    || !command.CanExecute(null))
                    return;
                command.Execute(null);
                e.Handled = true;
            },
            RoutingStrategies.Tunnel);
    }
}
