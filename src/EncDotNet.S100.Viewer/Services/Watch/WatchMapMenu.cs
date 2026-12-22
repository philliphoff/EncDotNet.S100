using Avalonia.Automation;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Viewer.Resources;

namespace EncDotNet.S100.Viewer.Services.Watch;

/// <summary>
/// <b>Draw watch area here</b> in the map's context menu, only while the
/// Watch panel is open (shore watch design note P1): drawing is part of the
/// watch, not a map tool, so the right rail has no button for it.
/// </summary>
internal sealed class WatchMapMenu : IMapMenuContributor
{
    /// <summary>The item's automation id.</summary>
    public const string DrawHereId = "Map.ContextMenu.Watch.DrawHere";

    private readonly WatchAreaEditor _editor;
    private readonly Func<bool> _isWatchOpen;

    /// <summary>Creates the contributor.</summary>
    /// <param name="editor">Starts the drawing.</param>
    /// <param name="isWatchOpen">Whether the Watch panel is open.</param>
    public WatchMapMenu(WatchAreaEditor editor, Func<bool> isWatchOpen)
    {
        ArgumentNullException.ThrowIfNull(editor);
        ArgumentNullException.ThrowIfNull(isWatchOpen);
        _editor = editor;
        _isWatchOpen = isWatchOpen;
    }

    /// <inheritdoc />
    public IReadOnlyList<MenuItem> ItemsAt(GeoPosition at)
    {
        if (!_isWatchOpen() || _editor.IsActive)
            return [];
        var item = new MenuItem { Header = Strings.Watch_DrawHere, Command = new RelayCommand(() => _editor.BeginNewArea(at)) };
        AutomationProperties.SetAutomationId(item, DrawHereId);
        AutomationProperties.SetName(item, Strings.Watch_DrawHere);
        return [item];
    }
}
