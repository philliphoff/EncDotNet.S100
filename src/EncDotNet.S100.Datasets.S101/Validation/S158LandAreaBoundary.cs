namespace EncDotNet.S100.Datasets.S101.Validation;

/// <summary>The geometric primitives a <c>101_1116</c> linked-table row allows.</summary>
[Flags]
internal enum S158Primitives
{
    /// <summary>None.</summary>
    None = 0,

    /// <summary><c>curve</c>.</summary>
    Curve = 1,

    /// <summary><c>surface</c>.</summary>
    Surface = 2,
}

/// <summary>
/// One row of S-158:101 linked table <c>101_1116</c>: features a LandArea
/// surface's boundary may coincide with.
/// </summary>
internal sealed class S158LandAreaBoundary
{
    /// <summary>
    /// The feature type codes. The list's <c>Pylon</c> is
    /// <c>PylonBridgeSupport</c>; <c>MORFAC</c>, the S-57 mooring facility,
    /// has no single S-101 type and is kept as the list writes it.
    /// </summary>
    public required IReadOnlyList<string> FeatureTypes { get; init; }

    /// <summary>The primitives the features may have.</summary>
    public required S158Primitives Primitives { get; init; }

    /// <summary>
    /// The <c>waterLevelEffect</c> values the feature must have, or
    /// <see langword="null"/> when the row has no condition.
    /// </summary>
    public IReadOnlySet<int>? WaterLevelEffects { get; init; }
}
