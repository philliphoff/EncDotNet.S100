using Avalonia.Controls;
using Microsoft.Extensions.DependencyInjection;

namespace EncDotNet.S100.Viewer.ViewModels.Activities;

/// <summary>
/// DI helper that turns adding a viewer activity tab into a single line in
/// <see cref="App"/>.
/// </summary>
internal static class ActivityTabServiceCollectionExtensions
{
    /// <summary>
    /// Registers an <see cref="IActivityTab"/> singleton that wraps a
    /// view-model already registered in the service collection.
    /// </summary>
    /// <typeparam name="TViewModel">The tab's view-model type. Must be registered separately as a singleton.</typeparam>
    /// <typeparam name="TView">The tab's view (<see cref="UserControl"/>) type. Must have a parameterless constructor.</typeparam>
    /// <param name="services">The viewer service collection.</param>
    /// <param name="id">Stable string id (matches the legacy <c>ActivityKind</c> enum name for backwards compatibility with persisted settings).</param>
    /// <param name="order">Render order (ascending top-to-bottom). Tabs with <paramref name="order"/> &gt;= 1000 are pinned to the bottom of the activity bar.</param>
    /// <param name="title">Pane header text (already-resolved <see cref="Resources.Strings"/> value).</param>
    /// <param name="name">
    /// The activity-bar button's accessible name: a short, sentence-case
    /// label (already-resolved <see cref="Resources.Strings"/> value), or
    /// <c>null</c> to use <paramref name="title"/>.
    /// </param>
    /// <param name="tooltip">Tooltip text (already-resolved <see cref="Resources.Strings"/> value).</param>
    /// <param name="iconFactory">Factory that returns a fresh icon control for each consumer.</param>
    /// <param name="persistAsLastSelected">When <c>true</c>, selecting the tab updates <see cref="ViewerSettings.LastSelectedActivity"/>.</param>
    /// <param name="dock">Which dock the tab lives in.</param>
    /// <param name="autoOpenOnContentSignal">When <c>true</c>, the dock auto-opens on the tab view-model's content signal.</param>
    /// <param name="visibilitySourceFactory">
    /// Optional factory that resolves an <see cref="ITabVisibilitySource"/>
    /// from the service provider. When supplied, the tab is shown only
    /// while the source reports it visible; when omitted, the tab is
    /// always visible.
    /// </param>
    /// <param name="fillsContent">When <c>true</c>, the tab is shown across the whole content area (see <see cref="IActivityTab.FillsContent"/>).</param>
    /// <param name="showsInActivityBar">When <c>false</c>, the tab has no activity-bar button and only code opens it (see <see cref="IActivityTab.ShowsInActivityBar"/>).</param>
    /// <param name="badgeFactory">Optional factory for the button's badge; when omitted, the view-model's if it implements <see cref="IActivityTabBadge"/>.</param>
    public static IServiceCollection AddActivityTab<TViewModel, TView>(
        this IServiceCollection services,
        string id,
        int order,
        Func<string> title,
        string? name,
        string tooltip,
        Func<Control> iconFactory,
        bool persistAsLastSelected = true,
        TabDock dock = TabDock.Left,
        bool autoOpenOnContentSignal = false,
        Func<IServiceProvider, ITabVisibilitySource?>? visibilitySourceFactory = null,
        bool fillsContent = false,
        bool showsInActivityBar = true,
        Func<IServiceProvider, IActivityTabBadge?>? badgeFactory = null)
        where TViewModel : class
        where TView : Control, new()
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrEmpty(id);
        ArgumentNullException.ThrowIfNull(title);
        ArgumentException.ThrowIfNullOrEmpty(tooltip);
        ArgumentNullException.ThrowIfNull(iconFactory);

        services.AddSingleton<IActivityTab>(sp => new ActivityTab<TViewModel, TView>(
            id,
            order,
            title,
            tooltip,
            iconFactory,
            sp.GetRequiredService<TViewModel>(),
            persistAsLastSelected,
            visibilitySourceFactory?.Invoke(sp),
            dock,
            autoOpenOnContentSignal,
            name,
            fillsContent,
            showsInActivityBar,
            badgeFactory?.Invoke(sp)));

        return services;
    }
}
