namespace EncDotNet.S100.Validation;

/// <summary>
/// The scales a data coverage is meant for, as denominators: from the optimum
/// display scale (the maximum, when there's no optimum) to the minimum
/// (S-101 Ed 2.0.0 §4.5.3). A missing end is open.
/// </summary>
internal readonly record struct ScaleRange(double Finest, double Coarsest)
{
    public static ScaleRange Of(int? minimum, int? optimum, int? maximum) =>
        new(optimum ?? maximum ?? 0, minimum ?? double.PositiveInfinity);

    /// <summary>Whether two ranges share more than an end.</summary>
    public bool Overlaps(ScaleRange other) =>
        this == other || Math.Max(Finest, other.Finest) < Math.Min(Coarsest, other.Coarsest);
}
