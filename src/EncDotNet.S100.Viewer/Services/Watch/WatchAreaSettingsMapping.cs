using EncDotNet.S100.DataModel;
using EncDotNet.S100.Features;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Watch;

namespace EncDotNet.S100.Viewer.Services.Watch;

/// <summary>Turns saved watch areas into the <c>Tracking.Watch</c> model and back.</summary>
internal static class WatchAreaSettingsMapping
{
    /// <summary>A saved area as a watch area, or <see langword="null"/> when the settings file holds one that can't be (a hand edit).</summary>
    /// <param name="saved">The saved area.</param>
    public static WatchArea? ToArea(SavedWatchArea saved)
    {
        ArgumentNullException.ThrowIfNull(saved);
        try
        {
            var sectors = new List<WatchSector>();
            foreach (var sector in saved.Sectors ?? [])
            {
                // A sector that can't be read is dropped; its area stays.
                if (TryParts(sector.Surfaces) is { } parts && !string.IsNullOrWhiteSpace(sector.Id)
                    && sectors.All(s => s.Id != sector.Id))
                {
                    sectors.Add(new WatchSector(sector.Id, sector.Name ?? string.Empty, parts));
                }
            }

            if (TryParts(saved.Surfaces) is not { } surfaces)
                return null;
            return new WatchArea(saved.Id, saved.Name ?? string.Empty, surfaces)
            {
                Sectors = sectors,
                Limits = Limits(saved.Limits, saved.CustomDistanceNauticalMiles, saved.CustomTimeMinutes),
                ReportingLines = ToLines(saved.ReportingLines),
                Source = ToLink(saved.Source),
            };
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>A watch area as saved, in its colour.</summary>
    /// <param name="area">The area.</param>
    /// <param name="colour">Its colour.</param>
    public static SavedWatchArea ToSaved(WatchArea area, WatchAreaColour colour)
    {
        ArgumentNullException.ThrowIfNull(area);
        var (distance, minutes) = CustomLimits(area.Limits);
        return new SavedWatchArea
        {
            Id = area.Id,
            Name = area.Name,
            Colour = colour,
            Surfaces = [.. area.Surfaces.Select(ToSaved)],
            Sectors = [.. area.Sectors.Select(s => new SavedWatchSector { Id = s.Id, Name = s.Name, Surfaces = [.. s.Surfaces.Select(ToSaved)] })],
            Limits = area.Limits.Preset,
            CustomDistanceNauticalMiles = distance,
            CustomTimeMinutes = minutes,
            ReportingLines = [.. area.ReportingLines.Select(ToSaved)],
            Source = ToSaved(area.Source),
        };
    }

    /// <summary>The limits of a preset, or custom limits within the settings' bounds.</summary>
    /// <param name="preset">The preset.</param>
    /// <param name="distanceNauticalMiles">With <see cref="WatchLimitsPreset.Custom"/>, the distance.</param>
    /// <param name="timeMinutes">With <see cref="WatchLimitsPreset.Custom"/>, the time.</param>
    public static WatchLimits Limits(WatchLimitsPreset preset, double distanceNauticalMiles, double timeMinutes) => preset switch
    {
        WatchLimitsPreset.Harbour or WatchLimitsPreset.Standard or WatchLimitsPreset.Coastal => WatchLimits.FromPreset(preset),
        WatchLimitsPreset.Custom => WatchLimits.Custom(EncounterThresholds.ForLimits(
            Length.FromNauticalMiles(ClampOr(distanceNauticalMiles, WatchAreaSettings.MinDistanceNauticalMiles, WatchAreaSettings.MaxDistanceNauticalMiles, 0.5)),
            TimeSpan.FromMinutes(ClampOr(timeMinutes, WatchAreaSettings.MinTimeMinutes, WatchAreaSettings.MaxTimeMinutes, 15)))),
        _ => WatchLimits.Standard,
    };

    /// <summary>The distance and time of a set of limits, in nautical miles and minutes.</summary>
    /// <param name="limits">The limits.</param>
    public static (double DistanceNauticalMiles, double TimeMinutes) CustomLimits(WatchLimits limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        return (limits.Thresholds.MaxCpa.TotalNauticalMiles, limits.Thresholds.MaxTcpa.TotalMinutes);
    }

    // A line that can't be read is dropped; its area stays.
    private static List<ReportingLine> ToLines(IReadOnlyList<SavedWatchReportingLine>? saved)
    {
        var lines = new List<ReportingLine>();
        foreach (var line in saved ?? [])
        {
            if (line?.Positions is not { Count: >= 2 } positions
                || positions.Any(p => p is null || !IsPosition(p))
                || string.IsNullOrWhiteSpace(line.Id)
                || lines.Any(l => l.Id == line.Id))
            {
                continue;
            }

            lines.Add(new ReportingLine(line.Id, line.Name ?? string.Empty, [.. positions.Select(ToPosition)])
            {
                IsFromPoint = line.IsFromPoint,
                Directions = [.. (line.DirectionsDegrees ?? []).Where(double.IsFinite).Select(Angle.FromDegrees)],
                TrafficFlow = line.TrafficFlow is { } flow && Enum.IsDefined(flow) ? flow : null,
                Rule = new ReportingRule(
                    line.MinimumLengthMetres is { } length && double.IsFinite(length)
                        ? Length.FromMetres(Math.Clamp(length, 0, WatchAreaSettings.MaxReportLengthMetres))
                        : null,
                    (line.ShipTypes ?? []).Where(t => t is >= 0 and <= 99)),
                OverdueAfter = TimeSpan.FromMinutes(ClampOr(
                    line.OverdueAfterMinutes, WatchAreaSettings.MinOverdueMinutes, WatchAreaSettings.MaxOverdueMinutes,
                    ReportingLine.DefaultOverdueAfter.TotalMinutes)),
                CommunicationChannels = [.. (line.CommunicationChannels ?? []).Where(c => !string.IsNullOrWhiteSpace(c))],
                CallSign = line.CallSign,
                Source = ToLink(line.Source),
            });
        }

        return lines;
    }

    private static SavedWatchReportingLine ToSaved(ReportingLine line) => new()
    {
        Id = line.Id,
        Name = line.Name,
        Positions = [.. line.Positions.Select(ToSaved)],
        IsFromPoint = line.IsFromPoint,
        DirectionsDegrees = [.. line.Directions.Select(d => d.TotalDegrees)],
        TrafficFlow = line.TrafficFlow,
        MinimumLengthMetres = line.Rule.MinimumLength?.TotalMetres,
        ShipTypes = line.Rule.ShipTypes,
        OverdueAfterMinutes = line.OverdueAfter.TotalMinutes,
        CommunicationChannels = line.CommunicationChannels,
        CallSign = line.CallSign,
        Source = ToSaved(line.Source),
    };

    private static WatchFeatureLink? ToLink(SavedWatchFeatureLink? saved) => saved is { } link && !string.IsNullOrEmpty(link.FeatureId)
        ? new WatchFeatureLink(link.DatasetId ?? string.Empty, link.FeatureId, link.FeatureType ?? string.Empty)
        : null;

    private static SavedWatchFeatureLink? ToSaved(WatchFeatureLink? link) => link is null
        ? null
        : new SavedWatchFeatureLink { DatasetId = link.DatasetId, FeatureId = link.FeatureId, FeatureType = link.FeatureType };

    private static SavedWatchSurface ToSaved(SurfacePart part) => new()
    {
        Exterior = [.. part.ExteriorRing.Select(ToSaved)],
        Holes = [.. part.InteriorRings.Select(h => (IReadOnlyList<SavedWatchPoint>)[.. h.Select(ToSaved)])],
    };

    private static SavedWatchPoint ToSaved(GeoPosition p) => new() { Latitude = p.Latitude, Longitude = p.Longitude };

    private static List<SurfacePart>? TryParts(IReadOnlyList<SavedWatchSurface>? surfaces)
    {
        if (surfaces is null || surfaces.Count == 0)
            return null;
        var parts = new List<SurfacePart>(surfaces.Count);
        foreach (var surface in surfaces)
        {
            if (surface?.Exterior is not { Count: >= 3 } exterior || exterior.Any(p => p is null || !IsPosition(p)))
                return null;
            var holes = (surface.Holes ?? [])
                .Where(h => h is { Count: >= 3 } && h.All(p => p is not null && IsPosition(p)))
                .Select(h => (IReadOnlyList<GeoPosition>)[.. h.Select(ToPosition)])
                .ToList();
            parts.Add(new SurfacePart([.. exterior.Select(ToPosition)], holes));
        }

        return parts;
    }

    private static bool IsPosition(SavedWatchPoint p) =>
        double.IsFinite(p.Latitude) && double.IsFinite(p.Longitude) && Math.Abs(p.Latitude) <= 90;

    private static GeoPosition ToPosition(SavedWatchPoint p) => new(p.Latitude, p.Longitude);

    // A hand-edited settings file can hold anything.
    private static double ClampOr(double value, double min, double max, double fallback) =>
        double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;
}
