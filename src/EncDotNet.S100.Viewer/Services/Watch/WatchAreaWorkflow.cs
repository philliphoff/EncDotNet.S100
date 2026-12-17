using System.Globalization;
using EncDotNet.S100.Datasets.Pipelines.Watch;
using EncDotNet.S100.Tracking.Watch;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.Notifications;

namespace EncDotNet.S100.Viewer.Services.Watch;

/// <summary>
/// Makes a watch area from a charted feature (Watch this area) and stops
/// watching it: finds the feature among the loaded charts' watch features,
/// names and shapes the area after it, and starts it at the limits that fit
/// the water it covers.
/// </summary>
internal sealed class WatchAreaWorkflow
{
    private readonly WatchAreaState _state;
    private readonly Func<ChartWatchFeatureSource> _features;
    private readonly INotificationService? _notifications;

    /// <summary>Creates the workflow.</summary>
    /// <param name="state">The watch areas.</param>
    /// <param name="features">The loaded charts' watch features now.</param>
    /// <param name="notifications">Where a feature that can't be watched is reported; none in tests.</param>
    public WatchAreaWorkflow(WatchAreaState state, Func<ChartWatchFeatureSource> features, INotificationService? notifications = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(features);
        _state = state;
        _features = features;
        _notifications = notifications;
    }

    /// <summary>Raised after an area is made from a feature, with its id.</summary>
    public event EventHandler<string>? Watched;

    /// <summary>Watches a charted area.</summary>
    /// <param name="datasetId">The dataset it was picked in, or <see langword="null"/> when unknown.</param>
    /// <param name="featureId">The feature's id.</param>
    /// <param name="featureType">Its feature type code.</param>
    /// <returns>The area's id, or <see langword="null"/> when the feature isn't one a watch can be made from.</returns>
    public string? Watch(string? datasetId, string featureId, string featureType)
    {
        ArgumentNullException.ThrowIfNull(featureId);
        ArgumentNullException.ThrowIfNull(featureType);
        if (_state.Current.FromFeature(featureId, featureType, datasetId) is { } existing)
            return existing.Area.Id;

        var source = _features();
        var feature = (datasetId is not null ? source.Find(datasetId, featureId) : null)
            ?? source.Features.FirstOrDefault(f => f.FeatureId == featureId && f.FeatureType == featureType);
        if (feature?.ToWatchArea(_state.NewAreaId()) is not { } made)
        {
            _notifications?.Create(Strings.Watch_CannotWatchTitle)
                .WithContent(Strings.Watch_CannotWatchMessage)
                .WithSeverity(NotificationSeverity.Warning)
                .AutoDismiss(TimeSpan.FromSeconds(6))
                .Show();
            return null;
        }

        var area = ChartWatchFeatures.WithNames(
            source.AddReportingLines(new WatchArea(made) { Limits = source.SuggestLimits(made) }));
        _state.Put(area, _state.NextColour());
        _notifications?.Announce(area.ReportingLines.Count == 0
            ? string.Format(CultureInfo.CurrentCulture, Strings.Watch_WatchingAnnouncement, area.Name)
            : string.Format(CultureInfo.CurrentCulture, Strings.Watch_WatchingWithLinesAnnouncement, area.Name, area.ReportingLines.Count));
        Watched?.Invoke(this, area.Id);
        return area.Id;
    }

    /// <summary>Stops watching the area made from a charted feature.</summary>
    /// <param name="featureId">The feature's id.</param>
    /// <param name="featureType">Its feature type code.</param>
    /// <returns>Whether an area was removed.</returns>
    public bool StopWatching(string featureId, string featureType)
    {
        if (_state.Current.FromFeature(featureId, featureType) is not { } entry)
            return false;
        _state.Remove(entry.Area.Id);
        return true;
    }
}
