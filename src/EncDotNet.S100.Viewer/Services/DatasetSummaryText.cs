using System.Globalization;
using EncDotNet.S100.Datasets.Pipelines.Portrayal;
using EncDotNet.S100.Viewer.Resources;

namespace EncDotNet.S100.Viewer.Services;

/// <summary>Puts a dataset's <see cref="PortrayalSummary"/> into words.</summary>
internal static class DatasetSummaryText
{
    /// <summary>
    /// The line under a dataset's name in the Datasets panel, such as
    /// "120 × 80 grid · 24 times · Not for navigation", and under it why the
    /// chart shows nothing from the dataset, when it doesn't.
    /// </summary>
    /// <param name="summary">What the dataset holds.</param>
    /// <returns>The line; empty when nothing is known.</returns>
    public static string Line(PortrayalSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        var parts = new List<string>();
        if (summary.FeatureCount is { } features)
        {
            parts.Add(summary.DrawnFeatureCount is { } drawn && drawn != features
                ? Strings.DatasetSummary_FeaturesDrawn.Format(features, drawn)
                : Strings.DatasetSummary_Features.Format(features));
        }

        if (summary.StationCount is { } stations)
            parts.Add(Strings.DatasetSummary_Stations.Format(stations));
        if (summary.PointCount is { } points)
            parts.Add(Strings.DatasetSummary_Points.Format(points));
        if (summary is { GridColumns: { } columns, GridRows: { } rows })
            parts.Add(string.Format(CultureInfo.CurrentCulture, Strings.DatasetSummary_GridFormat, columns, rows));
        if (summary.TimeStepCount is { } times)
            parts.Add(Strings.DatasetSummary_Times.Format(times));
        if (summary.IsStale)
            parts.Add(Strings.LayerTime_Stale);
        if (summary.IsNotForNavigation)
            parts.Add(Strings.Library_NotForNavigation);
        var line = string.Join(" · ", parts);
        return NothingDrawn(summary) is { } reason ? line + Environment.NewLine + reason : line;
    }

    /// <summary>
    /// What to add to the notification that a file opened: why the chart shows
    /// nothing from it, and that it's not for navigation.
    /// </summary>
    /// <param name="summary">
    /// What the dataset holds, or <see langword="null"/> when it wasn't drawn
    /// because it has no data at the time shown.
    /// </param>
    /// <returns>The text; empty when the file's name says enough.</returns>
    public static string Opened(PortrayalSummary? summary)
    {
        var reason = summary is null
            ? Strings.NothingDrawn_NoDataAtTime
            : NothingDrawn(summary);
        return string.Join(
            Environment.NewLine,
            new[] { reason, summary?.IsNotForNavigation == true ? Strings.Library_NotForNavigation : null }
                .Where(part => !string.IsNullOrEmpty(part)));
    }

    /// <summary>Why the chart shows nothing from the dataset, or <see langword="null"/> when it does.</summary>
    /// <param name="summary">What the dataset holds.</param>
    /// <returns>The reason, as a sentence.</returns>
    public static string? NothingDrawn(PortrayalSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        return summary.NothingDrawn switch
        {
            NothingDrawnReason.NoWarningInForce => Strings.NothingDrawn_NoWarningInForce,
            NothingDrawnReason.WarningsHidden => Strings.NothingDrawn_WarningsHidden,
            NothingDrawnReason.NotYetIssued => Strings.NothingDrawn_NotYetIssued,
            NothingDrawnReason.NoDataAtTime => Strings.NothingDrawn_NoDataAtTime,
            NothingDrawnReason.NothingToPortray => Strings.NothingDrawn_NothingToPortray,
            NothingDrawnReason.HiddenByDisplaySettings => Strings.NothingDrawn_HiddenByDisplaySettings,
            NothingDrawnReason.ProductNotPortrayed => Strings.NothingDrawn_ProductNotPortrayed,
            _ => summary.FeatureCount == 0 ? Strings.NothingDrawn_NoFeatures : null,
        };
    }
}
