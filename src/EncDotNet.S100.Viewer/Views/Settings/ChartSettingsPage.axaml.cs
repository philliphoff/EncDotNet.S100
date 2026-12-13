using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Views.Settings;

/// <summary>Settings → Chart display: basemap, scale indicators and mariner settings (#845).</summary>
public partial class ChartSettingsPage : UserControl
{
    private PreferredLanguagesViewModel? _languages;

    /// <summary>Creates the page; its data context is the <c>ChartSettingsPageViewModel</c>.</summary>
    public ChartSettingsPage()
    {
        InitializeComponent();
    }

    /// <inheritdoc />
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_languages is not null)
            _languages.FocusRequested -= FocusLanguageRow;
        _languages = (DataContext as ChartSettingsPageViewModel)?.Languages;
        if (_languages is not null)
            _languages.FocusRequested += FocusLanguageRow;
    }

    // A move or remove rebuilds the Preferred Languages rows, which drops
    // keyboard focus; put it back on the moved row, or the next one (§4).
    private void FocusLanguageRow(PreferredLanguageRowViewModel row) =>
        Dispatcher.UIThread.Post(() =>
        {
            LanguageList.ScrollIntoView(row);
            LanguageList.ContainerFromItem(row)?.Focus(NavigationMethod.Directional);
        });
}
