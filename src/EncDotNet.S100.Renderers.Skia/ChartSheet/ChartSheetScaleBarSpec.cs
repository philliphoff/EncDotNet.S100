namespace EncDotNet.S100.Renderers.Skia.ChartSheet;

/// <summary>
/// Computed nice-number interval geometry for one linear bar (nautical miles or
/// metres/kilometres) of the INT 1 chart scale bar.
/// </summary>
/// <param name="PrimaryStep">Value of one primary division to the right of zero, in <paramref name="Unit"/>.</param>
/// <param name="PrimaryCount">Number of primary divisions to the right of zero.</param>
/// <param name="PrimaryStepPixels">Width of one primary division in pixels.</param>
/// <param name="SubdivisionCount">
/// Number of equal subdivisions drawn to the left of zero (spanning one
/// <paramref name="PrimaryStep"/>, typically 10 or 5 for INT 1 tenths).
/// </param>
/// <param name="Unit">Short unit label (e.g. <c>"NM"</c>, <c>"m"</c>, or <c>"km"</c>).</param>
/// <param name="TotalPixels">
/// Total pixel width of the bar including the subdivided extension to the left
/// of zero (<c>(PrimaryCount + 1) * PrimaryStepPixels</c>).
/// </param>
public readonly record struct ChartSheetScaleBarSpec(
    double PrimaryStep,
    int PrimaryCount,
    float PrimaryStepPixels,
    int SubdivisionCount,
    string Unit,
    float TotalPixels);
