using System.Globalization;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.Depth;
using EncDotNet.S100.Viewer.Services.Sonar;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>One line of Object information's sonar block.</summary>
/// <param name="Id">The value's automation id.</param>
/// <param name="Label">What it is.</param>
/// <param name="Value">The value.</param>
/// <param name="IsWarning">Whether the sonar reads shallower than the chart by enough to matter.</param>
internal sealed record SonarDepthRow(string Id, string Label, string Value, bool IsWarning = false);

/// <summary>
/// What the sonar saw at the picked place, under the Depth card: the observed
/// depth, what it's measured from, and how it compares with the charted depth,
/// which the card above still shows as the depth.
/// </summary>
internal sealed class SonarDepthViewModel
{
    /// <summary>Creates the block.</summary>
    /// <param name="reading">The reading at the place.</param>
    /// <param name="isSimulated">Whether it's made up by the simulator.</param>
    /// <param name="unit">The mariner's depth unit.</param>
    public SonarDepthViewModel(LiveDepthReading reading, bool isSimulated, DepthUnit unit)
    {
        ArgumentNullException.ThrowIfNull(reading);
        IsSimulated = isSimulated;
        var c = CultureInfo.CurrentCulture;
        var sample = reading.Sample;
        var depth = SonarText.Depth(reading.TrustedDepth?.TotalMetres ?? sample.Depth, unit);
        var rows = new List<SonarDepthRow>
        {
            new(
                "Pick.Sonar.Observed",
                Strings.Pick_Sonar_Row_Observed,
                float.IsFinite(sample.Uncertainty)
                    ? string.Format(c, Strings.Pick_Sonar_WithUncertainty, depth, SonarText.Depth(sample.Uncertainty, unit))
                    : depth),
            new("Pick.Sonar.Basis", Strings.Pick_Sonar_Row_Basis, SonarText.Reference(sample.VerticalReference, sample.VerticalDatumCode)),
        };
        if (reading.Charted is { } charted)
        {
            rows.Add(new(
                "Pick.Sonar.Charted",
                Strings.Pick_Sonar_Row_Charted,
                charted.VerticalDatum is { } datum
                    ? string.Format(c, Strings.Pick_Sonar_OnDatum, SonarText.Depth(charted.DepthMeters, unit), DepthBasisText.DatumLabel(datum))
                    : SonarText.Depth(charted.DepthMeters, unit)));
        }

        if (reading.AdjustedChartedDepth is { } adjusted)
            rows.Add(new("Pick.Sonar.Adjusted", Strings.Pick_Sonar_Row_Adjusted, SonarText.Depth(adjusted.TotalMetres, unit)));
        if (reading.Difference is { } difference)
        {
            rows.Add(new(
                "Pick.Sonar.Difference",
                Strings.Pick_Sonar_Row_Difference,
                string.Format(
                    c,
                    difference.TotalMetres < 0 ? Strings.Pick_Sonar_Shallower : Strings.Pick_Sonar_Deeper,
                    SonarText.Depth(Math.Abs(difference.TotalMetres), unit)),
                IsWarning: difference < -LookAheadOptions.Default.DiscrepancyTolerance));
        }

        rows.Add(new(
            "Pick.Sonar.Confidence",
            Strings.Pick_Sonar_Row_Confidence,
            string.Format(
                c,
                reading.TrustedDepth is null ? Strings.Pick_Sonar_NotConfirmed : Strings.Pick_Sonar_Confirmed,
                SonarText.Percent(sample.Confidence))));
        rows.Add(new("Pick.Sonar.Age", Strings.Pick_Sonar_Row_Age, Age(reading.Age)));
        Rows = rows;
        Note = NoteFor(reading);
    }

    /// <summary>Whether the depth is made up by the simulator.</summary>
    public bool IsSimulated { get; }

    /// <summary>The lines.</summary>
    public IReadOnlyList<SonarDepthRow> Rows { get; }

    /// <summary>Why the depths aren't compared, or that the charted depth stands.</summary>
    public string Note { get; }

    private static string NoteFor(LiveDepthReading reading)
    {
        if (reading.TrustedDepth is null)
            return Strings.Pick_Sonar_Unconfirmed;
        if (reading.Charted is not { } charted)
            return Strings.Pick_Sonar_NoCharted;
        if (reading.Difference is not null)
        {
            return reading.Datum == DatumAgreement.Unknown
                ? Strings.Sonar_Finding_DatumUnconfirmed + " " + Strings.Pick_Sonar_Note
                : Strings.Pick_Sonar_Note;
        }

        if (charted.Kind == ChartedDepthKind.Sounding)
            return Strings.Pick_Sonar_SoundingOnly;
        return reading.Datum == DatumAgreement.Different ? Strings.Pick_Sonar_DatumMismatch : Strings.Pick_Sonar_NoWaterLevel;
    }

    private static string Age(TimeSpan age) => age < TimeSpan.FromMinutes(2)
        ? string.Format(CultureInfo.CurrentCulture, Strings.Pick_Sonar_SecondsAgo, (int)age.TotalSeconds)
        : string.Format(CultureInfo.CurrentCulture, Strings.Pick_Sonar_MinutesAgo, (int)age.TotalMinutes);
}
