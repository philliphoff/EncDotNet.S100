using System.Globalization;
using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.DynamicSources;
using EncDotNet.S100.Renderers.Mapsui.DynamicSources;
using EncDotNet.S100.Viewer.ViewModels;
using Mapsui;

namespace EncDotNet.S100.Viewer.Services.DynamicSources;

/// <summary>
/// Default <see cref="IDynamicSourcePickService"/> implementation: hit-tests
/// the overlay sources (<see cref="IS100DynamicSourceRegistry.HitTest"/>),
/// which since slice 7d are only SoundCharts' own-ship, and makes each hit an
/// ordinary <see cref="PickHit"/> described as a source's processor would
/// describe it (data source design note P5): title, rows, a vessel section and
/// any pick actions. The hit has no dataset.
/// </summary>
internal sealed class DynamicSourcePickService : IDynamicSourcePickService
{
    private readonly IS100DynamicSourceRegistry _registry;

    /// <summary>Creates the service.</summary>
    /// <param name="registry">The overlay sources to hit-test.</param>
    public DynamicSourcePickService(IS100DynamicSourceRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        _registry = registry;
    }

    /// <inheritdoc />
    public IReadOnlyList<PickHit> Pick(MPoint mapPoint, double resolution)
    {
        ArgumentNullException.ThrowIfNull(mapPoint);

        var raw = _registry.HitTest(mapPoint, resolution);
        if (raw.Count == 0)
            return [];
        return [.. raw.Select(ToPickHit)];
    }

    /// <summary>The pick hit of an overlay source's feature.</summary>
    /// <param name="hit">The hit.</param>
    internal static PickHit ToPickHit(DynamicSourceHit hit)
    {
        ArgumentNullException.ThrowIfNull(hit);
        var info = DynamicSourceProcessor.Describe(hit.Source, hit.Feature, CultureInfo.CurrentCulture);
        var isOwnShip = hit.Source is OwnShip.OwnShipSource;
        IReadOnlyList<PickSection> sections = isOwnShip
            ? BuildOwnShipSections(info.Sections, hit.Feature)
            : info.Sections;
        var context = new PickContext
        {
            // An overlay source has no product of its own: own ship is
            // SoundCharts' own, not an instrument's NMEA data.
            Spec = new SpecRef(isOwnShip ? SpecName.OwnShip : SpecName.Nmea, default),
            FeatureRef = info.FeatureRef,
            FeatureType = info.FeatureType,
            Attributes = info.Attributes,
            Sections = sections,
        };
        return new PickHit
        {
            FeatureType = info.FeatureType,
            FeatureTypeName = info.FeatureTypeName,
            FeatureTypeNameText = info.FeatureTypeNameText,
            FeatureRef = info.FeatureRef,
            Attributes = info.Attributes,
            Geometry = info.Geometry,
            Sections = sections,
            Actions = PickActionRegistry.Default.ActionsFor(context),
        };
    }

    private static IReadOnlyList<PickSection> BuildOwnShipSections(
        IReadOnlyList<PickSection> existing,
        EncDotNet.S100.DynamicSources.DynamicFeature feature)
    {
        var hasVessel = false;
        var result = new List<PickSection>(existing.Count + 1);
        foreach (var section in existing)
        {
            if (section is VesselSection vessel)
            {
                hasVessel = true;
                result.Add(BuildOwnShipSection(vessel, feature));
            }
            else
            {
                result.Add(section);
            }
        }

        if (!hasVessel)
        {
            var synthetic = new VesselSection(
                Name: null,
                Mmsi: null,
                CourseOverGroundDegrees: feature.Motion?.CourseOverGround?.TotalDegrees,
                HeadingDegrees: feature.Motion?.Heading?.TotalDegrees,
                SpeedOverGroundKnots: feature.Motion?.SpeedOverGround?.TotalKnots,
                LengthMetres: feature.VesselGeometry is { LengthMetres: > 0 } g ? g.LengthMetres : null,
                BeamMetres: feature.VesselGeometry is { BeamMetres: > 0 } b ? b.BeamMetres : null);
            result.Insert(0, BuildOwnShipSection(synthetic, feature));
        }

        return result;
    }

    private static OwnShip.OwnShipSection BuildOwnShipSection(
        VesselSection vessel,
        EncDotNet.S100.DynamicSources.DynamicFeature feature)
    {
        var attrs = feature.Attributes;
        var isSimulated = !attrs.TryGetValue("isSimulated", out var simObj) || simObj is not false;
        var sourceName = attrs.TryGetValue("providerName", out var nameObj) && nameObj is string name && !string.IsNullOrWhiteSpace(name)
            ? name
            : attrs.TryGetValue("providerId", out var idObj) && idObj is string id && !string.IsNullOrWhiteSpace(id)
                ? id
                : null;
        var quality = attrs.TryGetValue("quality", out var qObj) && qObj is string q && !string.IsNullOrWhiteSpace(q) ? q : null;
        double? accuracy = attrs.TryGetValue("horizontalAccuracyMetres", out var accObj) && accObj is double acc && double.IsFinite(acc)
            ? acc
            : null;
        var isStale = attrs.TryGetValue("isStale", out var staleObj) && staleObj is true;
        DateTimeOffset? receivedAt = attrs.TryGetValue("receivedAtUtc", out var rxObj) && rxObj is DateTimeOffset rx
            ? rx
            : isSimulated ? null : feature.LastUpdated;
        int? satellites = attrs.TryGetValue("satellitesInUse", out var satObj) && satObj is int sats ? sats : null;
        double? hdop = attrs.TryGetValue("hdop", out var hdopObj) && hdopObj is double h && double.IsFinite(h) ? h : null;

        return OwnShip.OwnShipSection.From(
            vessel,
            isSimulated,
            sourceName,
            quality,
            accuracy,
            isStale,
            receivedAt,
            satellites,
            hdop);
    }
}
