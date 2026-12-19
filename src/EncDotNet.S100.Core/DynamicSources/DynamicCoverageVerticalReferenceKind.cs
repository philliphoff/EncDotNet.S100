namespace EncDotNet.S100.DynamicSources;

/// <summary>
/// Describes the vertical reference surface that depths published by an
/// <see cref="IDynamicCoverageSource"/> are measured from.
/// </summary>
/// <remarks>
/// Live sensors such as forward-looking sonars measure instantaneous depth
/// below the waterline, whereas official S-101 and S-102 products store
/// depths relative to a chart vertical datum. Carrying this basis explicitly
/// prevents silent mixing of incompatible vertical references.
/// </remarks>
public enum DynamicCoverageVerticalReferenceKind
{
    /// <summary>
    /// Depths are instantaneous depths below the water surface (e.g.
    /// transducer depth plus observed below-transducer range).
    /// </summary>
    InstantaneousWaterline,

    /// <summary>
    /// Depths have been reduced to a declared S-100 vertical datum
    /// (<see cref="DynamicCoverageMetadata.VerticalDatumCode"/>).
    /// </summary>
    VerticalDatum,

    /// <summary>
    /// Datum reduction was requested, but no compatible water-level source
    /// covered the observation, so values remain unreduced below the waterline.
    /// </summary>
    Unreduced,
}
