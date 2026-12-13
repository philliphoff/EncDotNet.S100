using System.Globalization;

namespace EncDotNet.S100.Datasets.S101;

/// <summary>
/// Water level applied to the depth and vertical clearance values the S-101
/// portrayal rules read (S-98 Appendix D-3.1, chart-wide water level
/// adjustment; <c>docs/design/clearance-water-level-adjustment.md</c> §2.5).
/// The rules then shade, contour, label and alert on the adjusted values
/// against the mariner's unchanged thresholds.
/// </summary>
/// <remarks>
/// <para>
/// A feature's depth attributes (<c>depthRangeMinimumValue</c>,
/// <c>depthRangeMaximumValue</c>, <c>valueOfDepthContour</c>,
/// <c>valueOfSounding</c>, <c>surroundingDepth</c>,
/// <c>defaultClearanceDepth</c>) get that feature's water level. Each
/// sounding of a multipoint gets the water level at its own position. Depths
/// are positive down and water level positive up, so both are added.
/// </para>
/// <para>
/// A <c>verticalClearanceValue</c> inside one of the vertical clearance
/// complexes (<see cref="S101VerticalClearances.ComplexAttributes"/>) has the
/// water level above its clearance datum taken off: more water, less
/// clearance. So <c>SpanFixed</c> and <c>SpanOpening</c> compare the adjusted
/// clearance with <c>SafetyHeight</c> (S-101 PC 2.1.0) and label it.
/// </para>
/// </remarks>
public sealed class S101VerticalShift
{
    /// <summary>The attributes that hold a depth.</summary>
    public static IReadOnlySet<string> DepthAttributes { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "depthRangeMinimumValue",
        "depthRangeMaximumValue",
        "valueOfDepthContour",
        "valueOfSounding",
        "surroundingDepth",
        "defaultClearanceDepth",
    };

    /// <summary>The sub-attribute of a vertical clearance complex that holds the clearance (S-101 FC 2.1.0).</summary>
    public const string ClearanceValueAttribute = "verticalClearanceValue";

    private readonly IReadOnlyDictionary<uint, double> _features;
    private readonly Func<double, double, double?> _soundings;
    private readonly IReadOnlyDictionary<(uint FeatureId, string Complex), double> _clearances;

    /// <summary>Creates the shift.</summary>
    /// <param name="features">The water level for each feature record id whose depth attributes are shifted.</param>
    /// <param name="soundings">The water level at a sounding's position (latitude, longitude), or <see langword="null"/> to leave it charted.</param>
    /// <param name="clearances">
    /// The water level above the clearance datum for each feature record id
    /// and vertical clearance complex (such as <c>verticalClearanceFixed</c>)
    /// whose clearance is adjusted; <see langword="null"/> for none.
    /// </param>
    public S101VerticalShift(
        IReadOnlyDictionary<uint, double> features,
        Func<double, double, double?> soundings,
        IReadOnlyDictionary<(uint FeatureId, string Complex), double>? clearances = null)
    {
        ArgumentNullException.ThrowIfNull(features);
        ArgumentNullException.ThrowIfNull(soundings);
        _features = features;
        _soundings = soundings;
        _clearances = clearances ?? new Dictionary<(uint, string), double>();
    }

    /// <summary>The water level for a feature's depth attributes, if it has one.</summary>
    /// <param name="featureId">The feature record id.</param>
    /// <returns>The water level in metres, or <see langword="null"/>.</returns>
    public double? ForFeature(uint featureId) => _features.TryGetValue(featureId, out var h) ? h : null;

    /// <summary>The water level for a sounding at a position, if it has one.</summary>
    /// <param name="latitude">Latitude in decimal degrees.</param>
    /// <param name="longitude">Longitude in decimal degrees.</param>
    /// <returns>The water level in metres, or <see langword="null"/>.</returns>
    public double? ForSounding(double latitude, double longitude) => _soundings(latitude, longitude);

    /// <summary>
    /// The water level above the clearance datum for one of a feature's
    /// vertical clearance complexes, if it is adjusted.
    /// </summary>
    /// <param name="featureId">The feature record id.</param>
    /// <param name="complexAttribute">The complex attribute code, such as <c>verticalClearanceFixed</c>.</param>
    /// <returns>The height in metres to take off the clearance, or <see langword="null"/>.</returns>
    public double? ForClearance(uint featureId, string complexAttribute) =>
        _clearances.TryGetValue((featureId, complexAttribute), out var h) ? h : null;

    internal static string Shift(string value, double height) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var depth)
            ? Math.Round(depth + height, 2).ToString("R", CultureInfo.InvariantCulture)
            : value;

    // The innermost complex attribute of a Part 9a attribute path such as
    // "verticalClearanceFixed:1", or null for the feature itself.
    internal static string? InnermostComplex(string attributePath)
    {
        if (string.IsNullOrEmpty(attributePath))
            return null;

        var last = attributePath[(attributePath.LastIndexOf(';') + 1)..];
        var colon = last.IndexOf(':');
        return colon > 0 ? last[..colon] : null;
    }
}
