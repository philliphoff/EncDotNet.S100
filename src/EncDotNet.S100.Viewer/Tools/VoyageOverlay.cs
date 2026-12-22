using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Tracking.Voyage;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Tools;

/// <summary>A fleet vessel's voyage, as the map needs it.</summary>
/// <param name="Name">The vessel's name.</param>
/// <param name="Assessment">The voyage's latest assessment.</param>
/// <param name="Position">Where the vessel was then, or <see langword="null"/> when it isn't tracked.</param>
internal sealed record VoyageMapInput(string Name, VoyageAssessment Assessment, GeoPosition? Position);

/// <summary>
/// The fleet vessels that are off their routes, as the route overlay draws
/// them (#2151): a dashed tether from each vessel to the nearest point on its
/// route, amber when off track and red when diverted, with a label.
/// </summary>
/// <param name="Tethers">The vessels off their routes.</param>
/// <param name="Colors">The colours for the chart palette.</param>
internal sealed record VoyageOverlay(IReadOnlyList<VoyageOverlay.Tether> Tethers, RouteCheckColors Colors)
{
    /// <summary>One vessel off its route.</summary>
    /// <param name="Vessel">The vessel's position.</param>
    /// <param name="OnRoute">The nearest point on its route.</param>
    /// <param name="Label">The vessel and how far off it is.</param>
    /// <param name="IsDiverted">Whether it's diverted rather than off track.</param>
    internal sealed record Tether(GeoPosition Vessel, GeoPosition OnRoute, string Label, bool IsDiverted);

    /// <summary>What to draw for <paramref name="voyages"/>, or <see langword="null"/> when no tracked vessel is off its route.</summary>
    /// <param name="voyages">The voyages.</param>
    /// <param name="appearance">The chart palette.</param>
    public static VoyageOverlay? Build(IEnumerable<VoyageMapInput> voyages, MeasureOverlayAppearance appearance)
    {
        ArgumentNullException.ThrowIfNull(voyages);
        var tethers = voyages
            .Where(v => v.Assessment.Status is VoyageStatus.OffTrack or VoyageStatus.Diverted)
            .OrderBy(v => v.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(v => v.Position is { } position
                ? new Tether(
                    position,
                    v.Assessment.NearestPointOnRoute,
                    string.Format(CultureInfo.CurrentCulture, Strings.Map_VoyageTetherFormat, v.Name, VoyageText.Off(v.Assessment)),
                    v.Assessment.Status == VoyageStatus.Diverted)
                : null)
            .OfType<Tether>()
            .ToArray();
        return tethers.Length == 0 ? null : new VoyageOverlay(tethers, RouteCheckColors.For(appearance.Palette));
    }
}
