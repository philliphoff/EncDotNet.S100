using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Navigation;

// The bridge-span step (docs/design/clearance-water-level-adjustment.md §2.6):
// the spans (SpanFixed, SpanOpening) the sweep found, judged against the
// plan's air draft plus air gap at the water level at the ETA at each span.
//
// 1. The water level is read where the span is nearest the track, at the
//    ETA there, by the rule the clearance check uses
//    (WaterLevelSnapshot.Resolve with the cell's sounding datum). Without an
//    ETA (a leg without a speed, or after one) it isn't applied.
// 2. ClearanceDatumCheck.Relate says whether it can be related to the
//    span's clearance datum. If so, the clearance compared is the charted
//    one less the water level above the clearance datum, rounded up to
//    0.1 m; otherwise the charted one.
// 3. Groups, on or inside the limits (anything near is information):
//    - compared clearance at or below the Safety Height: Must review;
//    - charted at or below it, but clear at this water level: Check, so a
//      span that only clears because of the tide stays in view;
//    - both above it: no finding, unless the portrayal raised NavHazard
//      anyway (a 2.0.0 catalogue has no Safety Height), then Check;
//    - no charted clearance, or no air draft: Check, as the portrayal says.
// 4. The sweep is cached on the legs and depth settings; this step is cached
//    on the sweep, the water-level source and the ETAs at the spans, so a new
//    departure re-judges spans without sweeping the charts again.
public sealed partial class ChartCheck
{
    // Water level above a clearance datum is rounded up to this, as on the chart.
    private const double ClearanceBucketMeters = 0.1;

    private (Swept Swept, IWaterLevelSource? WaterLevel, double? SafetyHeight, DateTimeOffset?[] Times, IReadOnlyList<RouteFinding> Findings)? _judged;

    private IReadOnlyList<RouteFinding> JudgeSpans(Swept swept, RouteCheckContext context, CancellationToken cancellationToken)
    {
        var waterLevel = context.Sources.WaterLevel;
        var safetyHeight = context.Plan.SafetyHeightMeters;
        var times = new DateTimeOffset?[swept.Spans.Count];
        for (var i = 0; i < times.Length; i++)
        {
            var span = swept.Spans[i];
            times[i] = waterLevel is null || span.Span is not { } s ? null : context.Schedule.EtaAt(span.LegIndex, s.AlongLegMeters);
        }

        lock (_gate)
        {
            if (_judged is { } judged
                && ReferenceEquals(judged.Swept, swept)
                && ReferenceEquals(judged.WaterLevel, waterLevel)
                && judged.SafetyHeight == safetyHeight
                && judged.Times.AsSpan().SequenceEqual(times))
            {
                return judged.Findings;
            }
        }

        IReadOnlyList<RouteFinding> findings;
        if (swept.Spans.Count == 0)
        {
            findings = swept.Findings.Sorted();
        }
        else
        {
            var list = swept.Findings.Copy();
            for (var i = 0; i < swept.Spans.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var candidate = swept.Spans[i];
                if (JudgeSpan(candidate, waterLevel, times[i], safetyHeight) is { } judged)
                {
                    list.Add(candidate.Code, candidate.LegIndex, candidate.Distance, RouteFindingLocation.Point(candidate.Position, candidate.Distance), candidate.Feature, judged.Details, judged.Group);
                }
            }

            findings = list.Sorted();
        }

        lock (_gate)
        {
            _judged = (swept, waterLevel, safetyHeight, times, findings);
        }

        return findings;
    }

    // Rules 1 to 3: the span's group and details, or null for no finding.
    private static (RouteFindingGroup Group, HazardDetails Details)? JudgeSpan(HazardCandidate candidate, IWaterLevelSource? source, DateTimeOffset? eta, double? safetyHeight)
    {
        var span = candidate.Span ?? throw new ArgumentException("Not a span.", nameof(candidate));
        var feature = candidate.Feature;
        var near = candidate.Details.Position == RouteFindingPosition.Near;
        var details = candidate.Details;
        if (feature.VerticalClearanceMeters is not { } charted)
        {
            return span.Alerted ? (candidate.Group, details) : null;
        }

        var adjusted = Adjust(feature, candidate.Position, charted, source, eta);
        details = new HazardDetails
        {
            FeatureType = details.FeatureType,
            HazardClass = details.HazardClass,
            Position = details.Position,
            Side = details.Side,
            Offset = details.Offset,
            SafetyHeight = details.SafetyHeight,
            ChartedVerticalClearance = Length.FromMetres(charted),
            VerticalClearance = Length.FromMetres(adjusted.Clearance ?? charted),
            WaterLevel = adjusted.WaterLevel,
            WaterLevelTime = adjusted.WaterLevel is null ? null : eta,
            WaterLevelAboveClearanceDatum = adjusted.AboveDatum is { } above ? Length.FromMetres(above) : null,
            ClearanceAdjustment = adjusted.Status,
        };

        if (safetyHeight is not { } height)
        {
            return span.Alerted ? (candidate.Group, details) : null;
        }

        var compared = adjusted.Clearance ?? charted;
        RouteFindingGroup group;
        if (compared <= height)
        {
            group = RouteFindingGroup.MustReview;
        }
        else if (charted <= height || span.Alerted)
        {
            group = RouteFindingGroup.Check;
        }
        else
        {
            return null;
        }

        return (near ? RouteFindingGroup.Info : group, details);
    }

    // Rules 1 and 2: the water level at the span and the clearance under it.
    private static (ClearanceAdjustmentStatus? Status, AppliedWaterLevel? WaterLevel, double? AboveDatum, double? Clearance) Adjust(
        RouteChartFeature feature, GeoPosition position, double charted, IWaterLevelSource? source, DateTimeOffset? eta)
    {
        // No water level at the span: nothing to say about it.
        if (source is null || source.Locate(position) is not { Count: > 0 } series)
        {
            return (null, null, null, null);
        }

        if (eta is not { } at)
        {
            return (ClearanceAdjustmentStatus.NoEta, null, null, null);
        }

        var read = WaterLevelSnapshot.Resolve(series, at.UtcDateTime, feature.SoundingDatum);
        if (read.Status is not (WaterLevelStatus.Applied or WaterLevelStatus.DatumMismatch) || read.Sample is not { } sample)
        {
            return (ClearanceAdjustmentStatus.NoWaterLevel, null, null, null);
        }

        var relation = ClearanceDatumCheck.Relate(feature.ClearanceDatum ?? ClearanceDatum.NotDeclared, feature.SoundingDatum, sample.Source.VerticalDatum);
        if (relation.WaterLevelAboveClearanceDatum(sample.HeightMeters) is not { } above)
        {
            return (relation.Status, sample, null, null);
        }

        var rounded = RoundUp(above);
        return (ClearanceAdjustmentStatus.Adjusted, sample, rounded, charted - rounded);
    }

    // Rounds a height up to the next 0.1 m, so the clearance errs low.
    private static double RoundUp(double meters) =>
        Math.Round(Math.Ceiling(Math.Round(meters / ClearanceBucketMeters, 6)) * ClearanceBucketMeters, 1);
}
