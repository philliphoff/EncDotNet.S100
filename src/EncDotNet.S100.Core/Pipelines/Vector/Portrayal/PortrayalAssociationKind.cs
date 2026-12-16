namespace EncDotNet.S100.Pipelines.Vector.Portrayal;

/// <summary>
/// Whether an association leads to a feature or to an information type
/// (S-100 Part 3 §3-5.4 feature and information associations).
/// </summary>
public enum PortrayalAssociationKind : byte
{
    /// <summary>A feature association: the target is a feature.</summary>
    Feature,

    /// <summary>An information association: the target is an information type.</summary>
    Information,
}
