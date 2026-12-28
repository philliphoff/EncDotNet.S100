using EncDotNet.S100.Navigation;

namespace EncDotNet.S100.Viewer.Services.Depth;

/// <summary>
/// Why S-104 water level covering a picked location was not applied: the
/// charted depth and the water level are on different vertical datums, or
/// one of them doesn't declare a datum (S-98 Appendix D, S-164
/// IncompatibleDatums). The card shows the charted depth and says why.
/// </summary>
/// <param name="Agreement">
/// <see cref="DatumAgreement.Different"/> or <see cref="DatumAgreement.Unknown"/>
/// (an undeclared datum, or a code outside the S-100 list).
/// </param>
/// <param name="DepthProduct">The product the charted depth is from, such as <c>S-102</c> or <c>S-57</c>.</param>
/// <param name="DepthDatumCode">The charted depth's datum, or <c>null</c>.</param>
/// <param name="WaterLevelDatasetId">The most preferred S-104 dataset covering the point.</param>
/// <param name="WaterLevelDatumCode">That dataset's datum, or <c>null</c>.</param>
internal sealed record WaterLevelRefusal(
    DatumAgreement Agreement,
    string DepthProduct,
    int? DepthDatumCode,
    string WaterLevelDatasetId,
    int? WaterLevelDatumCode)
{
    /// <summary>Whether the refused water level is a harmonic tide prediction rather than S-104.</summary>
    public bool Predicted { get; init; }
}
