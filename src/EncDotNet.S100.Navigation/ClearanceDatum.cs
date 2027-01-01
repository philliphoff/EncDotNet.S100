using System.Resources;
using EncDotNet.S100.Core;
using EncDotNet.S100.DataModel;

namespace EncDotNet.S100.Navigation;

/// <summary>Where an overhead clearance's vertical datum was read from.</summary>
public enum ClearanceDatumOrigin
{
    /// <summary>The chart declares no datum for the clearance.</summary>
    NotDeclared,

    /// <summary>
    /// The clearance's own <c>datumDifferenceInformation</c> complex attribute
    /// (S-101 FC 2.1.0, inside <c>verticalClearanceFixed</c>,
    /// <c>verticalClearanceClosed</c>, <c>verticalClearanceOpen</c> and
    /// <c>verticalClearanceSafe</c>).
    /// </summary>
    DatumDifferenceInformation,

    /// <summary>
    /// The feature's own <c>verticalDatum</c> attribute (S-101 FC 2.0.0 and
    /// earlier; removed from structures in 2.1.0).
    /// </summary>
    FeatureVerticalDatum,

    /// <summary>
    /// The <c>VerticalDatumOfData</c> meta feature covering the feature
    /// (S-101 §5.1 note; DCEG clause 3.10).
    /// </summary>
    VerticalDatumOfData,
}

/// <summary>
/// The vertical datum an overhead clearance is measured from, and its height
/// above the sounding datum when the chart gives it.
/// </summary>
/// <param name="VerticalDatum">The S-100 vertical datum code, or <c>null</c> when none is declared.</param>
/// <param name="SeparationMeters">
/// <c>datumSeparationValue</c> (S-101 FC 2.1.0): the height of
/// <paramref name="VerticalDatum"/> above the sounding datum in metres,
/// positive when it's above. Only the clearance's own
/// <c>datumDifferenceInformation</c> gives it, so it is <c>null</c> for the
/// other origins.
/// </param>
/// <param name="Origin">Where the datum was read from.</param>
/// <param name="StationName">The <c>stationName</c> the separation refers to, when given.</param>
/// <remarks>
/// The FC defines <c>datumDifferenceInformation</c> as "the numeric difference
/// between this datum and the sounding datum" without a sign. This type takes
/// the clearance datum above the sounding datum as positive, which gives
/// positive values for the high-water datums clearances are charted on, and
/// <see cref="ClearanceDatumCheck"/> refuses a separation that contradicts
/// that (<c>docs/design/clearance-water-level-adjustment.md</c> §2.2, §6 Q1).
/// </remarks>
public sealed record ClearanceDatum(
    int? VerticalDatum,
    double? SeparationMeters,
    ClearanceDatumOrigin Origin,
    string? StationName = null)
{
    /// <summary>A clearance whose datum the chart doesn't declare.</summary>
    public static ClearanceDatum NotDeclared { get; } = new(null, null, ClearanceDatumOrigin.NotDeclared);
}

/// <summary>Whether a water level was applied to an overhead clearance, and if not, why.</summary>
public enum ClearanceAdjustmentStatus
{
    /// <summary>The clearance was adjusted.</summary>
    Adjusted,

    /// <summary>No water level applies at the feature at the time: outside S-104 coverage or its time range, or NoData.</summary>
    NoWaterLevel,

    /// <summary>Part of the feature is outside the area where a water level applies.</summary>
    PartlyOutsideWaterLevel,

    /// <summary>The chart declares no vertical datum for the clearance.</summary>
    ClearanceDatumNotDeclared,

    /// <summary>The S-104 dataset declares no vertical datum.</summary>
    WaterLevelDatumNotDeclared,

    /// <summary>
    /// The water level is on the sounding datum and the clearance on another
    /// datum, and the chart doesn't give the separation between them.
    /// </summary>
    SeparationNotGiven,

    /// <summary>The water level is on neither the clearance datum nor the cell's declared sounding datum.</summary>
    WaterLevelDatumNotRelated,

    /// <summary>
    /// The chart gives a separation whose sign contradicts the clearance datum:
    /// a datum at or above mean sea level below the sounding datum.
    /// </summary>
    SeparationInconsistent,

    /// <summary>
    /// The route check has no ETA at the feature, because its leg or an
    /// earlier one has no speed, so it can't tell which water level to use
    /// (<c>docs/design/clearance-water-level-adjustment.md</c> §2.6).
    /// </summary>
    NoEta,
}

/// <summary>
/// How a water level relates to an overhead clearance's datum, from
/// <see cref="ClearanceDatumCheck.Relate"/>.
/// </summary>
/// <param name="Status">Whether the water level can be applied to the clearance, and if not, why.</param>
/// <param name="OffsetMeters">
/// The height of the clearance datum above the water level's datum, in
/// metres: subtracted from the water level to give the water level above the
/// clearance datum. Zero unless <paramref name="Status"/> is
/// <see cref="ClearanceAdjustmentStatus.Adjusted"/>.
/// </param>
public readonly record struct ClearanceDatumRelation(ClearanceAdjustmentStatus Status, double OffsetMeters = 0)
{
    /// <summary>Whether the water level can be applied.</summary>
    public bool CanAdjust => Status == ClearanceAdjustmentStatus.Adjusted;

    /// <summary>The water level above the clearance datum, or <c>null</c> when it can't be related.</summary>
    /// <param name="waterLevelMeters">The water level above its own datum, positive up.</param>
    /// <returns>The height in metres, positive up.</returns>
    public double? WaterLevelAboveClearanceDatum(double waterLevelMeters) =>
        CanAdjust ? waterLevelMeters - OffsetMeters : null;

    /// <summary>
    /// The clearance under the feature at that water level: the charted
    /// clearance less the water level above the clearance datum.
    /// </summary>
    /// <param name="chartedClearanceMeters">The charted clearance above the clearance datum.</param>
    /// <param name="waterLevelMeters">The water level above its own datum, positive up.</param>
    /// <returns>The clearance in metres, or <c>null</c> when the water level can't be related.</returns>
    public double? AdjustedClearance(double chartedClearanceMeters, double waterLevelMeters) =>
        WaterLevelAboveClearanceDatum(waterLevelMeters) is { } above ? chartedClearanceMeters - above : null;
}

/// <summary>
/// Relates an S-104 water level to the vertical datum of an overhead
/// clearance (<c>docs/design/clearance-water-level-adjustment.md</c> §2.2).
/// </summary>
/// <remarks>
/// <para>
/// A clearance is measured from its own vertical datum, which the S-101 DCEG
/// limits to mean sea level or higher, or a local datum. S-104 heights are on
/// the dataset's <c>verticalDatum</c> (S-104 Ed 2.0.0 §5.2), consistent with
/// the chart's sounding datum. The water level above the clearance datum is
/// therefore the water level itself when both are on the same datum, or the
/// water level less the separation when the water level is on the sounding
/// datum and the chart gives the separation.
/// </para>
/// <para>
/// Unlike depths there's no "apply anyway" when a datum isn't declared: the
/// two datums are normally meant to differ, and assuming them equal could
/// overstate the clearance as easily as understate it.
/// </para>
/// </remarks>
public static class ClearanceDatumCheck
{
    /// <summary>
    /// The S-100 vertical datum codes at or above mean sea level: Mean Sea Level
    /// (3), Mean High Water (16), Mean High Water Springs (17), High Water (18),
    /// Approximate Mean Sea Level (19), High Water Springs (20), Mean Higher
    /// High Water (21), Mean Water Level (26), Higher High Water Large Tide
    /// (28), Nearly Highest High Water (29) and Highest Astronomical Tide (30).
    /// </summary>
    public static IReadOnlySet<int> AtOrAboveMeanSeaLevel { get; } = new HashSet<int> { 3, 16, 17, 18, 19, 20, 21, 26, 28, 29, 30 };

    /// <summary>Relates a water level's datum to a clearance's.</summary>
    /// <param name="clearance">The clearance's datum and separation.</param>
    /// <param name="soundingDatum">The cell's sounding datum at the feature, or <c>null</c> when it isn't declared.</param>
    /// <param name="waterLevelDatum">The S-104 dataset's vertical datum, or <c>null</c> when it isn't declared.</param>
    /// <returns>The relation.</returns>
    public static ClearanceDatumRelation Relate(ClearanceDatum clearance, int? soundingDatum, int? waterLevelDatum)
    {
        ArgumentNullException.ThrowIfNull(clearance);
        if (Known(clearance.VerticalDatum) is not { } dc)
        {
            return new ClearanceDatumRelation(ClearanceAdjustmentStatus.ClearanceDatumNotDeclared);
        }

        if (Known(waterLevelDatum) is not { } dw)
        {
            return new ClearanceDatumRelation(ClearanceAdjustmentStatus.WaterLevelDatumNotDeclared);
        }

        if (dc == dw)
        {
            return new ClearanceDatumRelation(ClearanceAdjustmentStatus.Adjusted);
        }

        if (Known(soundingDatum) != dw)
        {
            return new ClearanceDatumRelation(ClearanceAdjustmentStatus.WaterLevelDatumNotRelated);
        }

        if (clearance.SeparationMeters is not { } separation || !double.IsFinite(separation))
        {
            return new ClearanceDatumRelation(ClearanceAdjustmentStatus.SeparationNotGiven);
        }

        if (separation < 0 && AtOrAboveMeanSeaLevel.Contains(dc) && !AtOrAboveMeanSeaLevel.Contains(dw))
        {
            return new ClearanceDatumRelation(ClearanceAdjustmentStatus.SeparationInconsistent);
        }

        return new ClearanceDatumRelation(ClearanceAdjustmentStatus.Adjusted, separation);
    }

    // A code in the S-100 vertical datum list, or null; a code outside it
    // (such as an EPSG code) counts as undeclared, as in VerticalDatumCheck.
    private static int? Known(int? code) =>
        code is { } c && VerticalDatums.TryGetLabel(c, out _) ? c : null;
}

/// <summary>
/// The words for each <see cref="ClearanceAdjustmentStatus"/>, shared by the
/// pick report and the route check so both give the same reason
/// (<c>docs/design/clearance-water-level-adjustment.md</c> §2.7).
/// </summary>
public static class ClearanceAdjustmentText
{
    private static readonly ResourceManager Text = new("EncDotNet.S100.Navigation.NavigationText", typeof(ClearanceAdjustmentText).Assembly);

    /// <summary>Why a clearance wasn't adjusted, in English, as a lower-case phrase without a full stop.</summary>
    /// <param name="status">The status.</param>
    /// <returns>The phrase; empty for <see cref="ClearanceAdjustmentStatus.Adjusted"/>.</returns>
    public static string Reason(ClearanceAdjustmentStatus status) =>
        status == ClearanceAdjustmentStatus.Adjusted ? "" : GetText(status).ToString();

    /// <summary>Why a clearance wasn't adjusted, in any language the library is translated to.</summary>
    /// <param name="status">The status, other than <see cref="ClearanceAdjustmentStatus.Adjusted"/>.</param>
    /// <returns>The phrase, in lower case and without a full stop.</returns>
    public static LocalizableText GetText(ClearanceAdjustmentStatus status) => new(Text, status switch
    {
        ClearanceAdjustmentStatus.NoWaterLevel => "ClearanceAdjustment_NoWaterLevel",
        ClearanceAdjustmentStatus.PartlyOutsideWaterLevel => "ClearanceAdjustment_PartlyOutsideWaterLevel",
        ClearanceAdjustmentStatus.ClearanceDatumNotDeclared => "ClearanceAdjustment_ClearanceDatumNotDeclared",
        ClearanceAdjustmentStatus.WaterLevelDatumNotDeclared => "ClearanceAdjustment_WaterLevelDatumNotDeclared",
        ClearanceAdjustmentStatus.SeparationNotGiven => "ClearanceAdjustment_SeparationNotGiven",
        ClearanceAdjustmentStatus.WaterLevelDatumNotRelated => "ClearanceAdjustment_WaterLevelDatumNotRelated",
        ClearanceAdjustmentStatus.SeparationInconsistent => "ClearanceAdjustment_SeparationInconsistent",
        ClearanceAdjustmentStatus.NoEta => "ClearanceAdjustment_NoEta",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    });
}
