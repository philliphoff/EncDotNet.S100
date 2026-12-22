using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Viewer.Resources;

namespace EncDotNet.S100.Viewer.Services.Depth;

/// <summary>How the depth basis pill is emphasised.</summary>
internal enum DepthBasisTone
{
    /// <summary>Neutral, like the scale readout: plain charted depths.</summary>
    Neutral,

    /// <summary>Informational accent: S-104 in view but not applied.</summary>
    Info,

    /// <summary>The chart is adjusted for water level (#1132): a distinct accent, always on.</summary>
    Adjusted,

    /// <summary>Adjustment is on but doesn't apply in view (#1132): a caution accent with its icon.</summary>
    Caution,
}

/// <summary>
/// The pill's three whole forms (<c>docs/design/depth-basis-indicator.md</c>
/// §2.2.1): the view draws the longest that fits and never truncates.
/// </summary>
/// <param name="Full">The full value; also the tooltip, accessible name and flyout's first line.</param>
/// <param name="Short">The value with its qualifier shortened.</param>
/// <param name="Compact">The shortest value; shown with the state's icon.</param>
/// <param name="Tone">The emphasis.</param>
/// <param name="ShowsIcon">True when the state has an icon (always drawn with <paramref name="Compact"/>).</param>
internal sealed record DepthBasisForms(string Full, string Short, string Compact, DepthBasisTone Tone, bool ShowsIcon);

/// <summary>One line of the flyout's datum section.</summary>
/// <param name="Label">The datum's name, or "Not declared".</param>
/// <param name="Datasets">The datasets on it, when several datums are in view; otherwise empty.</param>
internal sealed record DepthBasisDatumLine(string Label, string Datasets);

/// <summary>
/// Turns a <see cref="DepthBasis"/> into the words the status-bar pill, its
/// flyout, the depth card and <c>get_depth_basis</c> show. The only place
/// those strings are chosen.
/// </summary>
/// <remarks>
/// The adjusted states (<see cref="DepthBasisKind.Adjusted"/> and
/// <see cref="DepthBasisReason.WaterLevel"/>) get their strings with chart
/// adjustment (#1132). Until then <see cref="NoWaterLevelAdjustment"/> never
/// reports them, and asking for their text throws.
/// </remarks>
internal static class DepthBasisText
{
    /// <summary>The most sources the flyout lists before "and N more".</summary>
    internal const int MaxListedSources = 5;

    /// <summary>The pill's forms for a basis.</summary>
    /// <param name="basis">The basis; not <see cref="DepthBasisKind.None"/>.</param>
    /// <param name="format">The user's Local/UTC setting, for the time.</param>
    /// <returns>The forms.</returns>
    public static DepthBasisForms Pill(DepthBasis basis, TimeFormat format)
    {
        ArgumentNullException.ThrowIfNull(basis);
        return (basis.Kind, basis.Reason) switch
        {
            (DepthBasisKind.None, _) => new(string.Empty, string.Empty, string.Empty, DepthBasisTone.Neutral, false),
            (DepthBasisKind.Charted, DepthBasisReason.None) => new(
                Strings.Status_DepthBasis_Charted,
                Strings.Status_DepthBasis_Charted,
                Strings.Status_DepthBasis_Charted,
                DepthBasisTone.Neutral,
                false),
            (DepthBasisKind.Charted, DepthBasisReason.NotApplied) => new(
                Strings.Status_DepthBasis_ChartedNotApplied,
                Strings.Status_DepthBasis_ChartedNotApplied_Short,
                Strings.Status_DepthBasis_ChartedNotApplied_Compact,
                DepthBasisTone.Info,
                true),
            (DepthBasisKind.Charted, DepthBasisReason.WaterLevel) => Unavailable(basis, format),
            (DepthBasisKind.Charted, DepthBasisReason.ProductNotAdjusted) => ProductNotAdjusted(basis),
            (DepthBasisKind.Adjusted, _) => Adjusted(basis, format),
            _ => throw new NotSupportedException($"The depth basis {basis.Kind}/{basis.Reason} has no text."),
        };
    }

    private static DepthBasisForms Adjusted(DepthBasis basis, TimeFormat format)
    {
        var time = Clock(basis, format);
        var c = CultureInfo.CurrentCulture;
        var unconfirmed = (basis.Datum == DatumAgreement.Unknown ? Strings.Status_DepthBasis_DatumUnconfirmedSuffix : string.Empty)
            + (basis.Updating ? Strings.Status_DepthBasis_UpdatingSuffix : string.Empty);
        string F(string pattern) => string.Format(c, pattern, time);

        // Predicted water level keeps the adjusted state; the words say so (D9).
        return (basis.Predicted, basis.CoversWholeView) switch
        {
            (PredictedShare.All, true) => new(
                F(Strings.Status_DepthBasis_PredictedFormat) + unconfirmed,
                F(Strings.Status_DepthBasis_PredictedFormat_Short),
                F(Strings.Status_DepthBasis_PredictedFormat_Compact),
                DepthBasisTone.Adjusted,
                false),
            (PredictedShare.All, false) => new(
                F(Strings.Status_DepthBasis_PredictedPartialFormat) + unconfirmed,
                F(Strings.Status_DepthBasis_PredictedPartialFormat_Short),
                F(Strings.Status_DepthBasis_PredictedFormat_Compact),
                DepthBasisTone.Adjusted,
                false),
            (PredictedShare.Part, true) => new(
                F(Strings.Status_DepthBasis_PartlyPredictedFormat) + unconfirmed,
                F(Strings.Status_DepthBasis_PartlyPredictedFormat_Short),
                F(Strings.Status_DepthBasis_PartlyPredictedFormat_Short),
                DepthBasisTone.Adjusted,
                false),
            (PredictedShare.Part, false) => new(
                F(Strings.Status_DepthBasis_PartlyPredictedPartialFormat) + unconfirmed,
                F(Strings.Status_DepthBasis_PartlyPredictedFormat_Short),
                F(Strings.Status_DepthBasis_PartlyPredictedFormat_Short),
                DepthBasisTone.Adjusted,
                false),
            (_, true) => new(
                F(Strings.Status_DepthBasis_AdjustedFormat) + unconfirmed,
                F(Strings.Status_DepthBasis_AdjustedFormat),
                F(Strings.Status_DepthBasis_AdjustedFormat_Compact),
                DepthBasisTone.Adjusted,
                false),
            (_, false) => new(
                F(Strings.Status_DepthBasis_AdjustedPartialFormat) + unconfirmed,
                F(Strings.Status_DepthBasis_AdjustedPartialFormat_Short),
                F(Strings.Status_DepthBasis_AdjustedPartialFormat_Short),
                DepthBasisTone.Adjusted,
                false),
        };
    }

    // Translated S-57 cells are drawn as charted (#1132), whatever the datum.
    private static DepthBasisForms ProductNotAdjusted(DepthBasis basis)
    {
        var specs = string.Join(", ", basis.NotAdjustedSources
            .Select(s => s.Spec)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase));
        return new(
            string.Format(CultureInfo.CurrentCulture, Strings.Status_DepthBasis_ProductNotAdjustedFormat, specs),
            string.Format(CultureInfo.CurrentCulture, Strings.Status_DepthBasis_ProductNotAdjustedFormat, specs),
            Strings.Status_DepthBasis_Charted,
            DepthBasisTone.Info,
            true);
    }

    private static DepthBasisForms Unavailable(DepthBasis basis, TimeFormat format) =>
        basis.WaterLevelStatus == WaterLevelStatus.DatumMismatch
            ? new(
                Strings.Status_DepthBasis_DatumMismatch,
                Strings.Status_DepthBasis_DatumMismatch,
                Strings.Status_DepthBasis_Charted,
                DepthBasisTone.Caution,
                true)
            : new(
                string.Format(CultureInfo.CurrentCulture, Strings.Status_DepthBasis_NoWaterLevelAtFormat, Clock(basis, format)),
                Strings.Status_DepthBasis_NoWaterLevelAt_Short,
                Strings.Status_DepthBasis_Charted,
                DepthBasisTone.Caution,
                true);

    // The time the drawn layers are for; the view time before any have landed.
    private static string Clock(DepthBasis basis, TimeFormat format) =>
        basis.WaterLevelStepTime is { } step
            ? TimeFormatting.FormatClock(step, format)
            : basis.ViewTime is { } view
                ? TimeFormatting.FormatClock(view.UtcDateTime, format)
                : string.Empty;

    /// <summary>The pill text exactly as drawn at its widest (<c>get_depth_basis</c>'s <c>display</c>).</summary>
    /// <param name="basis">The basis.</param>
    /// <param name="format">The user's Local/UTC setting, for the time.</param>
    /// <returns>The full form; empty when hidden.</returns>
    public static string Display(DepthBasis basis, TimeFormat format) => Pill(basis, format).Full;

    /// <summary>
    /// The pill's accessible name, with the state, e.g. "Depth basis: Charted,
    /// water level not applied", so a screen reader announces it without
    /// opening the flyout.
    /// </summary>
    /// <param name="basis">The basis.</param>
    /// <param name="format">The user's Local/UTC setting, for the time.</param>
    /// <returns>The name.</returns>
    public static string AccessibleName(DepthBasis basis, TimeFormat format)
    {
        var full = Display(basis, format);
        return full.Length == 0
            ? Strings.Label_DepthBasis
            : string.Format(CultureInfo.CurrentCulture, Strings.Label_DepthBasisStateFormat, full.Replace(" · ", ", ", StringComparison.Ordinal));
    }

    /// <summary>The flyout's line on what the chart's depths are.</summary>
    /// <param name="basis">The basis.</param>
    /// <param name="format">The user's Local/UTC setting, for the time.</param>
    /// <returns>The line.</returns>
    public static string BasisLine(DepthBasis basis, TimeFormat format)
    {
        ArgumentNullException.ThrowIfNull(basis);
        return basis.Kind == DepthBasisKind.Adjusted
            ? string.Format(CultureInfo.CurrentCulture, Strings.Status_DepthBasisPopup_AdjustedBasisFormat, Clock(basis, format))
            : Strings.Status_DepthBasisPopup_ChartedBasis;
    }

    /// <summary>The depth card's line on how the chart relates to the picked depth.</summary>
    /// <param name="basis">The basis.</param>
    /// <param name="format">The user's Local/UTC setting, for the time.</param>
    /// <returns>The line; empty when hidden.</returns>
    public static string CardLine(DepthBasis basis, TimeFormat format)
    {
        ArgumentNullException.ThrowIfNull(basis);
        return basis.Kind switch
        {
            DepthBasisKind.None => string.Empty,
            DepthBasisKind.Charted => Strings.Pick_Depth_ChartBasisCharted,
            _ => string.Format(CultureInfo.CurrentCulture, Strings.Pick_Depth_ChartBasisAdjustedFormat, Clock(basis, format)),
        };
    }

    /// <summary>
    /// The datum section: one line with the datum's name when every depth
    /// source in view shares it; otherwise one line per datum with the
    /// datasets on it, after <see cref="DatumHeading"/>.
    /// </summary>
    /// <param name="basis">The basis.</param>
    /// <returns>The lines; empty when no depth source is in view.</returns>
    public static IReadOnlyList<DepthBasisDatumLine> DatumLines(DepthBasis basis)
    {
        ArgumentNullException.ThrowIfNull(basis);
        var groups = basis.DepthSources
            .GroupBy(s => s.VerticalDatumCode)
            .OrderBy(g => g.Key is null ? 1 : 0)
            .ThenBy(g => g.Key)
            .ToList();
        if (groups.Count == 1)
            return [new DepthBasisDatumLine(DatumLabel(groups[0].Key), string.Empty)];

        return [.. groups.Select(g => new DepthBasisDatumLine(
            DatumLabel(g.Key),
            string.Join(", ", g.Select(s => s.DatasetId))))];
    }

    /// <summary>"Several datums in view" when the depth sources disagree, otherwise <see langword="null"/>.</summary>
    /// <param name="basis">The basis.</param>
    /// <returns>The heading, or <see langword="null"/>.</returns>
    public static string? DatumHeading(DepthBasis basis)
    {
        ArgumentNullException.ThrowIfNull(basis);
        return basis.DepthSources.Select(s => s.VerticalDatumCode).Distinct().Count() > 1
            ? Strings.Status_DepthBasisPopup_SeveralDatums
            : null;
    }

    /// <summary>A datum's name: the S-100 label, the code when unlisted, or "Not declared".</summary>
    /// <param name="code">The S-100 vertical datum code.</param>
    /// <returns>The name.</returns>
    public static string DatumLabel(int? code) => code switch
    {
        null => Strings.Status_DepthBasisPopup_DatumNotDeclared,
        { } c when VerticalDatums.TryGetLabel(c, out var label) => label,
        { } c => c.ToString(CultureInfo.CurrentCulture),
    };

    /// <summary>The depth sources in view, capped at <see cref="MaxListedSources"/> with "and N more".</summary>
    /// <param name="basis">The basis.</param>
    /// <returns>The lines; "None in view" when none.</returns>
    public static IReadOnlyList<string> SourceLines(DepthBasis basis)
    {
        ArgumentNullException.ThrowIfNull(basis);
        if (basis.DepthSources.Count == 0)
            return [Strings.Status_DepthBasisPopup_NoSourcesInView];

        var lines = basis.DepthSources.Take(MaxListedSources).Select(s => s.DatasetId).ToList();
        if (basis.DepthSources.Count > MaxListedSources)
        {
            lines.Add(string.Format(
                CultureInfo.CurrentCulture, Strings.Status_DepthBasisPopup_MoreFormat, basis.DepthSources.Count - MaxListedSources));
        }

        return lines;
    }

    /// <summary>
    /// The water level section: "No S-104 water level loaded.", or each S-104
    /// dataset meeting the view (its kind, run and time range) and "Not
    /// applied to the chart."
    /// </summary>
    /// <param name="basis">The basis.</param>
    /// <param name="waterLevelLoaded">True when an active S-104 dataset is loaded, in view or not.</param>
    /// <param name="format">The user's Local/UTC setting.</param>
    /// <returns>The lines.</returns>
    public static IReadOnlyList<string> WaterLevelLines(DepthBasis basis, bool waterLevelLoaded, TimeFormat format)
    {
        ArgumentNullException.ThrowIfNull(basis);
        if (basis.WaterLevelSources.Count == 0)
        {
            return [waterLevelLoaded
                ? Strings.Status_DepthBasisPopup_NoWaterLevelInView
                : Strings.Status_DepthBasisPopup_NoWaterLevel];
        }

        var lines = new List<string>();
        foreach (var source in basis.WaterLevelSources)
        {
            if (source.Kind == WaterLevelSourceKind.Prediction)
            {
                lines.Add(PredictedRow(basis.PredictedStations));
                continue;
            }

            var parts = new List<string>();
            if (source.Kind is { } kind)
            {
                parts.Add(kind == WaterLevelSourceKind.Station
                    ? Strings.Status_DepthBasisPopup_WaterLevelStation
                    : Strings.Status_DepthBasisPopup_WaterLevelGrid);
            }
            if (source.Run is { } run)
            {
                parts.Add(string.Format(
                    CultureInfo.CurrentCulture, Strings.Status_DepthBasisPopup_RunFormat, TimeFormatting.Format(run, format)));
            }
            if (source.Start is { } start && source.End is { } end)
                parts.Add(TimeFormatting.FormatTimeRange(start, end, format));

            lines.Add(parts.Count == 0
                ? source.DatasetId
                : string.Format(
                    CultureInfo.CurrentCulture,
                    Strings.Status_DepthBasisPopup_WaterLevelSourceFormat,
                    source.DatasetId,
                    string.Join(" · ", parts)));
        }

        if (basis.Kind == DepthBasisKind.Charted && basis.Reason == DepthBasisReason.NotApplied)
            lines.Add(Strings.Status_DepthBasisPopup_NotApplied);

        if (basis.WaterLevelSources.Any(w => w.Kind == WaterLevelSourceKind.Prediction))
        {
            // D4e: the order of sources, and what predictions leave out.
            lines.Add(Strings.Status_DepthBasisPopup_PredictionsOrder);
            lines.Add(Strings.Status_DepthBasisPopup_PredictionsLeaveOut);
        }

        lines.AddRange(AdjustmentLines(basis, format));
        return lines;
    }

    // What chart adjustment did with the water level (#1132): the datum
    // agreement where it applied, and why it didn't elsewhere.
    private static IEnumerable<string> AdjustmentLines(DepthBasis basis, TimeFormat format)
    {
        var c = CultureInfo.CurrentCulture;
        if (basis.Kind == DepthBasisKind.Adjusted)
        {
            yield return basis.Datum == DatumAgreement.Unknown
                ? Strings.Status_DepthBasisPopup_AdjustedDatumUnconfirmed
                : Strings.Status_DepthBasisPopup_AdjustedDatumSame;
        }
        else if (basis.Reason == DepthBasisReason.WaterLevel)
        {
            switch (basis.WaterLevelStatus)
            {
                case WaterLevelStatus.NoCoverage:
                    yield return Strings.Status_DepthBasisPopup_NoWaterLevelInViewNow;
                    break;
                case WaterLevelStatus.BeforeStart or WaterLevelStatus.AfterEnd or WaterLevelStatus.NoData:
                    yield return string.Format(c, Strings.Status_DepthBasisPopup_OutsideTimeRangeFormat, Clock(basis, format));
                    break;
            }
        }

        var waterDatums = string.Join(", ", basis.WaterLevelSources.Select(w => w.VerticalDatumCode).Distinct().Select(DatumLabel));
        foreach (var refused in basis.NotAdjustedSources)
        {
            yield return DepthBasisEvaluator.AdjustableSpecs.Contains(refused.Spec)
                ? string.Format(c, Strings.Status_DepthBasisPopup_NotAdjustedFormat, refused.DatasetId, DatumLabel(refused.VerticalDatumCode), waterDatums)
                : string.Format(c, Strings.Status_DepthBasisPopup_NotAdjustedProductFormat, refused.DatasetId, refused.Spec);
        }
    }

    /// <summary>
    /// The flyout's predicted row (D4e): "Predicted · 5 NOAA stations ·
    /// Seattle 9447130, Edmonds 9447427, +3".
    /// </summary>
    /// <param name="stations">The stations in reach of the view, nearest first.</param>
    /// <returns>The row.</returns>
    public static string PredictedRow(IReadOnlyList<string> stations)
    {
        ArgumentNullException.ThrowIfNull(stations);
        var c = CultureInfo.CurrentCulture;
        var named = string.Join(", ", stations.Take(2));
        var names = stations.Count > 2
            ? string.Format(c, Strings.Status_DepthBasisPopup_PredictedMoreFormat, named, stations.Count - 2)
            : named;
        return string.Format(c, Strings.Status_DepthBasisPopup_PredictedRowFormat, stations.Count, names);
    }

    /// <summary>
    /// The flyout's clearances lines (<c>clearance-water-level-adjustment.md</c>
    /// §2.7): how many vertical clearances in view are drawn at the water
    /// level, and why the rest aren't.
    /// </summary>
    /// <param name="basis">The basis.</param>
    /// <param name="format">The user's Local/UTC setting, for the time.</param>
    /// <returns>The lines; empty when no clearance is in view on an adjusted chart.</returns>
    public static IReadOnlyList<string> ClearanceLines(DepthBasis basis, TimeFormat format)
    {
        ArgumentNullException.ThrowIfNull(basis);
        var counts = basis.Clearances;
        if (basis.Kind != DepthBasisKind.Adjusted || counts.Total == 0)
            return [];

        var c = CultureInfo.CurrentCulture;
        var lines = new List<string>
        {
            string.Format(c, Strings.Status_DepthBasisPopup_ClearancesAdjustedFormat, Clock(basis, format), counts.Adjusted, counts.Total),
        };
        var notAdjusted = counts.NotAdjusted.Where(kv => kv.Value > 0).OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key).ToList();
        if (notAdjusted.Count > 0)
        {
            lines.Add(string.Format(
                c,
                Strings.Status_DepthBasisPopup_ClearancesNotAdjustedFormat,
                notAdjusted.Sum(kv => kv.Value),
                string.Join("; ", notAdjusted.Select(kv => ClearanceReason(kv.Key)))));
        }

        return lines;
    }

    /// <summary>
    /// Why a water level wasn't applied to a vertical clearance, shared by the
    /// depth basis flyout and the route findings (§2.7).
    /// </summary>
    /// <param name="status">The status, other than <see cref="ClearanceAdjustmentStatus.Adjusted"/>.</param>
    /// <returns>The reason, in lower case.</returns>
    public static string ClearanceReason(ClearanceAdjustmentStatus status) => status switch
    {
        ClearanceAdjustmentStatus.NoWaterLevel => Strings.ClearanceAdjustment_NoWaterLevel,
        ClearanceAdjustmentStatus.PartlyOutsideWaterLevel => Strings.ClearanceAdjustment_PartlyOutsideWaterLevel,
        ClearanceAdjustmentStatus.ClearanceDatumNotDeclared => Strings.ClearanceAdjustment_ClearanceDatumNotDeclared,
        ClearanceAdjustmentStatus.WaterLevelDatumNotDeclared => Strings.ClearanceAdjustment_WaterLevelDatumNotDeclared,
        ClearanceAdjustmentStatus.SeparationNotGiven => Strings.ClearanceAdjustment_SeparationNotGiven,
        ClearanceAdjustmentStatus.WaterLevelDatumNotRelated => Strings.ClearanceAdjustment_WaterLevelDatumNotRelated,
        ClearanceAdjustmentStatus.SeparationInconsistent => Strings.ClearanceAdjustment_SeparationInconsistent,
        ClearanceAdjustmentStatus.NoEta => Strings.ClearanceAdjustment_NoEta,
        _ => ClearanceAdjustmentText.Reason(status),
    };

    /// <summary>Where the viewer applies water level.</summary>
    /// <param name="chartAdjustmentOn">Whether chart-wide adjustment (#1132) is on.</param>
    /// <returns>The lines.</returns>
    public static IReadOnlyList<string> WhereAppliedLines(bool chartAdjustmentOn) => chartAdjustmentOn
        ?
        [
            Strings.Status_DepthBasisPopup_WhereChart,
            Strings.Status_DepthBasisPopup_WherePick,
            Strings.Status_DepthBasisPopup_WhereRoute,
        ]
        :
        [
            Strings.Status_DepthBasisPopup_WherePick,
            Strings.Status_DepthBasisPopup_WhereRoute,
        ];
}
