using System.Globalization;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.Depth;

namespace EncDotNet.S100.Viewer.Services.Sonar;

/// <summary>The sonar's wording, shared by its panel, alerts, map labels, Object information and depth basis.</summary>
internal static class SonarText
{
    private static CultureInfo Culture => CultureInfo.CurrentCulture;

    /// <summary>What a depth is measured from: "below the waterline", "below MLLW".</summary>
    public static string Reference(DynamicCoverageVerticalReferenceKind kind, int? datum) => kind switch
    {
        DynamicCoverageVerticalReferenceKind.VerticalDatum when datum is null => Strings.Sonar_Reference_DatumUndeclared,
        DynamicCoverageVerticalReferenceKind.VerticalDatum => string.Format(Culture, Strings.Sonar_Reference_Datum, DepthBasisText.DatumLabel(datum)),
        DynamicCoverageVerticalReferenceKind.Unreduced => Strings.Sonar_Reference_Unreduced,
        _ => Strings.Sonar_Reference_Waterline,
    };

    /// <summary>Whether the sonar works, and if not, why.</summary>
    public static string Status(SonarSnapshot sonar) => sonar.Status switch
    {
        SonarStatus.OwnShipOff => Strings.Sonar_Status_OwnShipOff,
        SonarStatus.NoPosition => Strings.Sonar_Status_NoPosition,
        SonarStatus.WaitingForPings => string.Format(Culture, Strings.Sonar_Status_WaitingForPings, sonar.Configuration.UdpPort),
        SonarStatus.InputFailed => string.Format(Culture, Strings.Sonar_Status_InputFailed, sonar.Configuration.UdpPort, sonar.InputError),
        SonarStatus.NoCharts => Strings.Sonar_Status_NoCharts,
        SonarStatus.Failed => Strings.Sonar_Status_Failed,
        SonarStatus.Running => Strings.Sonar_Status_Running,
        _ => Strings.Sonar_Status_Off,
    };

    /// <summary>A finding in a few words: "Too little water: 0.3 m under the keel".</summary>
    public static string Title(LookAheadFinding finding, DepthUnit unit) => finding.Kind == LookAheadFindingKind.UkcBreach
        ? string.Format(Culture, Strings.Sonar_Finding_Breach, Depth(finding.Clearance?.TotalMetres ?? 0, unit))
        : string.Format(Culture, Strings.Sonar_Finding_Discrepancy, Depth(Math.Abs(finding.Difference?.TotalMetres ?? 0), unit));

    /// <summary>Where a finding is, what the sonar saw and what the chart says.</summary>
    /// <param name="finding">The finding.</param>
    /// <param name="requiredUkc">The required under-keel clearance in metres.</param>
    /// <param name="unit">The mariner's depth unit.</param>
    public static string Detail(LookAheadFinding finding, double requiredUkc, DepthUnit unit)
    {
        var parts = new List<string>
        {
            string.Format(
                Culture,
                Strings.Sonar_Finding_Detail,
                Bearing(finding.Bearing.TotalDegrees),
                Distance(finding.Range.TotalMetres),
                Depth(finding.ObservedDepth.TotalMetres, unit) + " " + Reference(finding.VerticalReference, finding.VerticalDatum)),
        };

        // A toast shows the first lines, so what's wrong comes before the charted depth.
        if (finding.Difference is { TotalMetres: < 0 and var difference })
            parts.Add(string.Format(Culture, Strings.Sonar_Finding_Shallower, Depth(-difference, unit)));
        if (finding.Kind == LookAheadFindingKind.UkcBreach)
        {
            parts.Add(string.Format(
                Culture, Strings.Sonar_Finding_Clearance, Depth(finding.Clearance?.TotalMetres ?? 0, unit), Depth(requiredUkc, unit)));
        }

        parts.Add(finding.Charted switch
        {
            null => Strings.Sonar_Finding_Uncharted,
            { VerticalDatum: { } datum } charted => string.Format(
                Culture, Strings.Sonar_Finding_Charted, Depth(charted.DepthMeters, unit), DepthBasisText.DatumLabel(datum)),
            { } charted => string.Format(Culture, Strings.Sonar_Finding_ChartedNoDatum, Depth(charted.DepthMeters, unit)),
        });
        if (finding.Datum == DatumAgreement.Unknown)
            parts.Add(Strings.Sonar_Finding_DatumUnconfirmed);
        return string.Join(" ", parts);
    }

    /// <summary>A finding's label on the map.</summary>
    public static string MapLabel(LookAheadFinding finding, DepthUnit unit) => finding.Kind == LookAheadFindingKind.UkcBreach
        ? string.Format(Culture, Strings.Sonar_Map_Clearance, Depth(finding.Clearance?.TotalMetres ?? 0, unit))
        : string.Format(Culture, Strings.Sonar_Map_Difference, Depth(Math.Abs(finding.Difference?.TotalMetres ?? 0), unit));

    /// <summary>How much of the water ahead the sonar has confirmed.</summary>
    public static string Coverage(LookAheadReport report) => report.HasLiveData
        ? string.Format(
            Culture,
            Strings.Sonar_Ahead_Coverage,
            Percent(report.TrustedFraction),
            Distance(report.Corridor.Length.TotalMetres))
        : Strings.Sonar_Ahead_NoData;

    /// <summary>The sonar's part of the depth basis: "Simulated sonar from waterline".</summary>
    public static string Basis(SonarSnapshot sonar) => string.Format(
        Culture,
        Strings.Status_DepthBasis_SonarFull,
        sonar.IsSimulated ? Strings.Status_DepthBasis_SonarSimulated : Strings.Status_DepthBasis_Sonar,
        sonar.Status != SonarStatus.Running
            ? Strings.Status_DepthBasis_SonarWaiting
            : sonar.VerticalReference switch
            {
                DynamicCoverageVerticalReferenceKind.VerticalDatum when sonar.VerticalDatum is null => Strings.Status_DepthBasis_SonarDatumUndeclared,
                DynamicCoverageVerticalReferenceKind.VerticalDatum => string.Format(Culture, Strings.Status_DepthBasis_SonarDatum, DepthBasisText.DatumLabel(sonar.VerticalDatum)),
                DynamicCoverageVerticalReferenceKind.Unreduced => Strings.Status_DepthBasis_SonarWaterlineUnreduced,
                _ => Strings.Status_DepthBasis_SonarWaterline,
            });

    /// <summary><see cref="Basis"/> for a short status bar: "Sim WL".</summary>
    public static string CompactBasis(SonarSnapshot sonar) => string.Format(
        Culture,
        sonar.IsSimulated ? Strings.Status_DepthBasis_SonarCompactSimulated : Strings.Status_DepthBasis_SonarCompact,
        sonar.Status != SonarStatus.Running
            ? Strings.Status_DepthBasis_SonarCompactWaiting
            : sonar.VerticalReference switch
            {
                DynamicCoverageVerticalReferenceKind.VerticalDatum => Strings.Status_DepthBasis_SonarCompactDatum,
                DynamicCoverageVerticalReferenceKind.Unreduced => Strings.Status_DepthBasis_SonarCompactUnreduced,
                _ => Strings.Status_DepthBasis_SonarCompactWaterline,
            });

    /// <summary>A depth or clearance in the mariner's unit.</summary>
    public static string Depth(double metres, DepthUnit unit) => DepthFormatting.Format(metres, unit);

    /// <summary>A whole percentage of a fraction.</summary>
    public static string Percent(double fraction) => fraction.ToString("P0", Culture);

    private static string Bearing(double degrees) => ((int)Math.Round(degrees) % 360).ToString("000", CultureInfo.InvariantCulture) + "°";

    private static string Distance(double metres) => (Math.Round(metres / 10) * 10).ToString("0", Culture) + " m";
}
