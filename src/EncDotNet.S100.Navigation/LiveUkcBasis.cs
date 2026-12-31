namespace EncDotNet.S100.Navigation;

/// <summary>
/// The data basis used to calculate water depth and under-keel clearance in a
/// <see cref="LiveUkcSample"/> or <see cref="LiveUkcFinding"/>.
/// </summary>
public enum LiveUkcBasis
{
    /// <summary>
    /// Charted depth adjusted by a water level whose vertical datum matches
    /// the depth's datum (or an undeclared datum explicitly opted in via
    /// <see cref="LiveUkcOptions.ApplyUndeclaredWaterLevelDatum"/>).
    /// </summary>
    Adjusted,

    /// <summary>
    /// Evaluated against static charted depth alone because no water level
    /// covers the position and time.
    /// </summary>
    ChartedOnly,

    /// <summary>
    /// Evaluated conservatively against static charted depth alone because the
    /// available water level's vertical datum disagrees with the charted
    /// depth's datum or one of the datums is undeclared.
    /// </summary>
    DatumUnverified,

    /// <summary>
    /// No charted depth source covers the position, so clearance cannot be
    /// calculated.
    /// </summary>
    NoChartData,
}
