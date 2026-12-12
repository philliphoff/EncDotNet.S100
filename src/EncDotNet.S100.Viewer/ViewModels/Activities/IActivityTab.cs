using Avalonia.Controls;

namespace EncDotNet.S100.Viewer.ViewModels.Activities;

/// <summary>
/// Describes a single tab in the viewer's activity bar. One implementation
/// per tab, registered via
/// <see cref="ActivityTabServiceCollectionExtensions.AddActivityTab{TViewModel, TView}"/>
/// and consumed by <see cref="MainViewModel"/> as
/// <c>IEnumerable&lt;IActivityTab&gt;</c>.
/// </summary>
/// <remarks>
/// <para>
/// Tabs are identified by stable string <see cref="Id"/> values (e.g.
/// <c>"Datasets"</c>) so they round-trip cleanly through
/// <see cref="ViewerSettings.LastSelectedActivity"/>. Render order in the
/// activity bar is controlled by <see cref="Order"/> ascending.
/// </para>
/// <para>
/// This type is kept <c>internal</c>: external / plugin-supplied tabs are
/// explicitly out of scope for PR-M1.
/// </para>
/// </remarks>
internal interface IActivityTab : System.ComponentModel.INotifyPropertyChanged
{
    /// <summary>
    /// Whether this tab is currently visible in the activity bar. Tabs
    /// registered with an <see cref="ITabVisibilitySource"/> toggle this
    /// dynamically (e.g. the Helm tab is shown only while own-vessel
    /// tracking is enabled); tabs without a source are always visible.
    /// Implementations raise <see cref="System.ComponentModel.INotifyPropertyChanged.PropertyChanged"/>
    /// when this changes so the activity-bar binding and
    /// <see cref="MainViewModel"/> selection fix-up can react.
    /// </summary>
    bool IsVisible { get; }

    /// <summary>
    /// Stable identifier (e.g. <c>"Datasets"</c>). Used to bind the
    /// activity-bar buttons to <see cref="MainViewModel.SelectedTabId"/>
    /// and to persist the last-selected tab in
    /// <see cref="ViewerSettings.LastSelectedActivity"/>.
    /// </summary>
    string Id { get; }

    /// <summary>
    /// Render order in the activity bar — ascending top-to-bottom. Tabs
    /// with <see cref="Order"/> &gt;= 1000 are pinned to the bottom of
    /// the bar (currently only <c>Settings</c>).
    /// </summary>
    int Order { get; }

    /// <summary>Resolved pane header text (already localised).</summary>
    string Title { get; }

    /// <summary>
    /// The accessible name of the tab's activity-bar button (already
    /// localised): a short label in sentence case, since some
    /// <see cref="Title"/>s are capitalised for display and a screen reader
    /// may spell those out. Defaults to <see cref="Title"/>.
    /// </summary>
    string Name => Title;

    /// <summary>
    /// Creates a fresh icon control for this tab. Called by the
    /// <c>ItemsControl</c> item template — Avalonia controls have a single
    /// parent so each consumer gets its own instance.
    /// </summary>
    Control CreateIcon();

    /// <summary>Resolved tool-tip text (already localised).</summary>
    string Tooltip { get; }

    /// <summary>
    /// The view-model instance for this tab. Bound as the
    /// <c>DataContext</c> of the view by
    /// <see cref="ActivityTabViewTemplate"/>.
    /// </summary>
    object ViewModel { get; }

    /// <summary>
    /// Creates the view shown when this tab is active. Called by
    /// <see cref="ActivityTabViewTemplate"/>, which sets its
    /// <c>DataContext</c> to <see cref="ViewModel"/>.
    /// </summary>
    Control CreateView();

    /// <summary>
    /// When <c>true</c>, selecting this tab updates
    /// <see cref="ViewerSettings.LastSelectedActivity"/>. <c>false</c> for
    /// the Settings tab so it doesn't become "sticky" across restarts.
    /// </summary>
    bool PersistAsLastSelected { get; }

    /// <summary>
    /// Which dock this tab lives in. Drives the
    /// <c>LeftTabs</c>/<c>RightTabs</c>/<c>BottomTabs</c> partitioning
    /// on <see cref="MainViewModel"/>. Added in PR-M4 so the Pick
    /// Report and Timeline can be modelled as ordinary tabs rather
    /// than bespoke panels.
    /// </summary>
    TabDock Dock { get; }

    /// <summary>
    /// When <c>true</c>, <see cref="MainViewModel"/> subscribes to the
    /// tab view-model's <see cref="IActivityTabContentSignal.ContentBecameAvailable"/>
    /// event (if the view-model implements it) and auto-opens the
    /// owning dock and selects the tab when that event fires. The user
    /// can still close the dock; the auto-open re-runs on the next
    /// false→true content transition.
    /// </summary>
    bool AutoOpenOnContentSignal { get; }

    /// <summary>
    /// When <c>true</c>, a <see cref="TabDock.Left"/> tab is shown across the
    /// whole content area (map and docks) rather than in the left dock's
    /// column, and closing it returns to the side panel it covered. Used by
    /// Settings, whose categorised pages need the width (#845).
    /// </summary>
    bool FillsContent => false;

    /// <summary>
    /// When <c>false</c>, the tab has no activity-bar button: only code opens
    /// it, as the Chart reference activity's Open as page does (#1639).
    /// </summary>
    bool ShowsInActivityBar => true;

    /// <summary>
    /// The count on the tab button's badge (<see cref="IActivityTabBadge"/>);
    /// 0, the default, shows none.
    /// </summary>
    int BadgeCount => 0;

    /// <summary>Whether the tab button shows a badge.</summary>
    bool HasBadge => BadgeCount > 0;

    /// <summary>The badge's accessible name, e.g. "3 new".</summary>
    string BadgeName => string.Empty;

    /// <summary>Whether the badge is red rather than the accent colour.</summary>
    bool IsBadgeUrgent => false;

    /// <summary>The button's accessible name with the badge's, e.g. "Vessels, 3 new close approaches".</summary>
    string NameWithBadge => HasBadge
        ? string.Format(System.Globalization.CultureInfo.CurrentCulture, Resources.Strings.ActivityBar_NameWithBadgeFormat, Name, BadgeName)
        : Name;
}
