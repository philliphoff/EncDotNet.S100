using EncDotNet.S100.Features;

namespace EncDotNet.S100.Datasets.S125;

/// <summary>
/// An S-125 feature projected onto the S-101 model for portrayal.
/// </summary>
/// <param name="Source">The original S-125 feature (geometry and identity).</param>
/// <param name="S101FeatureType">The S-101 feature type the feature is portrayed as.</param>
/// <param name="Attributes">The feature's attributes in S-101 terms.</param>
public sealed record S125ProjectedAton(
    S125Feature Source,
    string S101FeatureType,
    IReadOnlyList<S100Attribute> Attributes);
