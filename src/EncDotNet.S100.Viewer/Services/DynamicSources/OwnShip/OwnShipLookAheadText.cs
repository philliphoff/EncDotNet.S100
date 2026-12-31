using System.Globalization;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Viewer.Resources;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;

/// <summary>
/// Localized wording for own ship's live under-keel clearance and chart
/// look-ahead (#2317), shared by the Own ship panel, status bar tooltip,
/// map labels, and grounding alert notifications.
/// </summary>
internal static class OwnShipLookAheadText
{
    private static CultureInfo Culture => CultureInfo.CurrentCulture;

    /// <summary>Formats own ship's under-hull clearance ("UKC 3.2 m" or "UKC —").</summary>
    public static string UnderHullUkc(LiveUkcSample? sample, DepthUnit unit) =>
        sample?.Clearance is { } clearance
            ? string.Format(Culture, Strings.OwnShipLookAhead_UkcFormat, DepthFormatting.Format(clearance.TotalMetres, unit))
            : Strings.OwnShipLookAhead_UkcUnknown;

    /// <summary>Concise depth basis badge ("Adjusted", "Charted only", "Datum unverified", "No chart data").</summary>
    public static string BasisLabel(LiveUkcBasis basis) => basis switch
    {
        LiveUkcBasis.Adjusted => Strings.OwnShipLookAhead_Basis_Adjusted,
        LiveUkcBasis.DatumUnverified => Strings.OwnShipLookAhead_Basis_DatumUnverified,
        LiveUkcBasis.NoChartData => Strings.OwnShipLookAhead_Basis_NoChartData,
        _ => Strings.OwnShipLookAhead_Basis_ChartedOnly,
    };

    /// <summary>Concise status line for the Own ship panel and status bar tooltip.</summary>
    public static string StatusSummary(OwnShipLookAheadSnapshot snapshot, bool hasPosition)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (!snapshot.IsEnabled)
            return Strings.OwnShipLookAhead_Off;
        if (!hasPosition)
            return Strings.OwnShipLookAhead_NoPosition;
        if (snapshot.Assessment is not { } assessment)
            return Strings.OwnShipLookAhead_NoDraft;
        if (assessment.Findings.Count > 0)
            return FindingStatus(assessment.Findings[0]);
        return assessment.Corridor is null
            ? Strings.OwnShipLookAhead_Stationary
            : Strings.OwnShipLookAhead_Clear;
    }

    /// <summary>Concise summary of a single worst finding ("Hazard in 1m 30s", "Tight UKC ahead").</summary>
    public static string FindingStatus(LiveUkcFinding finding)
    {
        ArgumentNullException.ThrowIfNull(finding);
        var time = finding.TimeToReach is { } t && t > TimeSpan.Zero ? FormatTime(t) : null;
        return finding.Kind switch
        {
            LiveUkcFindingKind.UnderHullUkcBreach => Strings.OwnShipLookAhead_Status_UnderHullBreach,
            LiveUkcFindingKind.UnderHullUkcTight => Strings.OwnShipLookAhead_Status_UnderHullTight,
            LiveUkcFindingKind.LookAheadLand => time is not null
                ? string.Format(Culture, Strings.OwnShipLookAhead_Status_LandAheadFormat, time)
                : Strings.OwnShipLookAhead_Status_LandAhead,
            LiveUkcFindingKind.LookAheadHazard => time is not null
                ? string.Format(Culture, Strings.OwnShipLookAhead_Status_HazardAheadFormat, time)
                : Strings.OwnShipLookAhead_Status_HazardAhead,
            LiveUkcFindingKind.LookAheadUkcBreach => time is not null
                ? string.Format(Culture, Strings.OwnShipLookAhead_Status_UkcBreachAheadFormat, time)
                : Strings.OwnShipLookAhead_Status_UkcBreachAhead,
            LiveUkcFindingKind.LookAheadSafetyContour => time is not null
                ? string.Format(Culture, Strings.OwnShipLookAhead_Status_SafetyContourAheadFormat, time)
                : Strings.OwnShipLookAhead_Status_SafetyContourAhead,
            _ => Strings.OwnShipLookAhead_Status_UkcTightAhead,
        };
    }

    /// <summary>Notification title for an active grounding or hazard alert.</summary>
    public static string AlertTitle(LiveUkcFindingKind kind) => kind switch
    {
        LiveUkcFindingKind.LookAheadLand => Strings.OwnShipLookAhead_Alert_Title_Land,
        LiveUkcFindingKind.UnderHullUkcBreach => Strings.OwnShipLookAhead_Alert_Title_UnderHullBreach,
        LiveUkcFindingKind.LookAheadHazard => Strings.OwnShipLookAhead_Alert_Title_Hazard,
        LiveUkcFindingKind.LookAheadSafetyContour => Strings.OwnShipLookAhead_Alert_Title_SafetyContour,
        _ => Strings.OwnShipLookAhead_Alert_Title_UkcBreach,
    };

    /// <summary>Localized notification body for an active alert, including basis honesty and simulated/replayed markings.</summary>
    public static string AlertDetail(LiveUkcAlert alert, DepthUnit unit, DynamicSourceKind? sourceKind)
    {
        ArgumentNullException.ThrowIfNull(alert);
        var finding = alert.Finding;
        string body;

        if (finding.Kind == LiveUkcFindingKind.UnderHullUkcBreach)
        {
            body = string.Format(
                Culture,
                Strings.OwnShipLookAhead_Alert_UnderHullDetailFormat,
                Depth(finding.Clearance?.TotalMetres ?? 0, unit),
                Depth(finding.RequiredUkc?.TotalMetres ?? 0, unit));
        }
        else if (finding.Kind == LiveUkcFindingKind.LookAheadUkcBreach)
        {
            body = string.Format(
                Culture,
                Strings.OwnShipLookAhead_Alert_LookAheadUkcDetailFormat,
                Bearing(finding.Bearing?.TotalDegrees ?? 0),
                Distance(finding.Range?.TotalMetres ?? 0),
                FormatTime(finding.TimeToReach ?? TimeSpan.Zero),
                Depth(finding.Clearance?.TotalMetres ?? 0, unit),
                Depth(finding.RequiredUkc?.TotalMetres ?? 0, unit));
        }
        else
        {
            var featureLabel = FeatureLabel(finding.Kind);
            if (finding.WaterDepth is { } waterDepth)
            {
                body = string.Format(
                    Culture,
                    Strings.OwnShipLookAhead_Alert_LookAheadFeatureDepthDetailFormat,
                    featureLabel,
                    Depth(waterDepth.TotalMetres, unit),
                    Bearing(finding.Bearing?.TotalDegrees ?? 0),
                    Distance(finding.Range?.TotalMetres ?? 0),
                    FormatTime(finding.TimeToReach ?? TimeSpan.Zero));
            }
            else
            {
                body = string.Format(
                    Culture,
                    Strings.OwnShipLookAhead_Alert_LookAheadFeatureDetailFormat,
                    featureLabel,
                    Bearing(finding.Bearing?.TotalDegrees ?? 0),
                    Distance(finding.Range?.TotalMetres ?? 0),
                    FormatTime(finding.TimeToReach ?? TimeSpan.Zero));
            }
        }

        if (finding.Basis is LiveUkcBasis.ChartedOnly or LiveUkcBasis.DatumUnverified)
        {
            body = string.Format(Culture, Strings.OwnShipLookAhead_Alert_BasisNoteFormat, body, BasisLabel(finding.Basis));
        }

        return sourceKind switch
        {
            DynamicSourceKind.Simulated => string.Format(Culture, Strings.OwnShipLookAhead_Alert_SimulatedFormat, body),
            DynamicSourceKind.Replayed => string.Format(Culture, Strings.OwnShipLookAhead_Alert_ReplayedFormat, body),
            _ => body,
        };
    }

    /// <summary>Compact map pill label for a finding.</summary>
    public static string MapLabel(LiveUkcFinding finding, DepthUnit unit)
    {
        ArgumentNullException.ThrowIfNull(finding);
        return finding.Kind switch
        {
            LiveUkcFindingKind.LookAheadLand => Strings.OwnShipLookAhead_Map_Land,
            LiveUkcFindingKind.LookAheadHazard when finding.WaterDepth is { } depth =>
                string.Format(Culture, Strings.OwnShipLookAhead_Map_HazardDepthFormat, Depth(depth.TotalMetres, unit)),
            LiveUkcFindingKind.LookAheadHazard => Strings.OwnShipLookAhead_Map_Hazard,
            LiveUkcFindingKind.LookAheadSafetyContour when finding.WaterDepth is { } scDepth =>
                string.Format(Culture, Strings.OwnShipLookAhead_Map_SafetyContourFormat, Depth(scDepth.TotalMetres, unit)),
            _ => string.Format(Culture, Strings.OwnShipLookAhead_Map_UkcFormat, Depth(finding.Clearance?.TotalMetres ?? 0, unit)),
        };
    }

    /// <summary>Formats a short duration ("45s", "1m 30s", "2m").</summary>
    public static string FormatTime(TimeSpan duration)
    {
        var totalSeconds = Math.Max(0, (int)Math.Round(duration.TotalSeconds, MidpointRounding.AwayFromZero));
        if (totalSeconds < 60)
            return string.Format(Culture, Strings.OwnShipLookAhead_TimeSecondsFormat, totalSeconds);
        var minutes = totalSeconds / 60;
        var seconds = totalSeconds % 60;
        return seconds == 0
            ? string.Format(Culture, Strings.OwnShipLookAhead_TimeMinutesFormat, minutes)
            : string.Format(Culture, Strings.OwnShipLookAhead_TimeMinutesSecondsFormat, minutes, seconds);
    }

    private static string FeatureLabel(LiveUkcFindingKind kind) => kind switch
    {
        LiveUkcFindingKind.LookAheadLand => Strings.OwnShipLookAhead_Feature_Land,
        LiveUkcFindingKind.LookAheadSafetyContour => Strings.OwnShipLookAhead_Feature_SafetyContour,
        _ => Strings.OwnShipLookAhead_Feature_Hazard,
    };

    private static string Depth(double metres, DepthUnit unit) => DepthFormatting.Format(metres, unit);

    private static string Bearing(double degrees) =>
        (((int)Math.Round(degrees) % 360) + 360) % 360 is var b
            ? b.ToString("000", CultureInfo.InvariantCulture) + "°"
            : "000°";

    private static string Distance(double metres)
    {
        var rounded = metres < 100
            ? Math.Max(0, (int)Math.Round(metres, MidpointRounding.AwayFromZero))
            : (int)(Math.Round(metres / 10.0, MidpointRounding.AwayFromZero) * 10);
        return string.Format(Culture, Strings.OwnShipLookAhead_DistanceMetresFormat, rounded);
    }
}
