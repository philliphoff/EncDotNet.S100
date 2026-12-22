using EncDotNet.S100.Pipelines.Coverage;

namespace EncDotNet.S100.Hdf5;

/// <summary>
/// Reads the <c>domainExtent.polygon</c> dataset of a feature instance group
/// (S-100 Part 10c Table 10c-11).
/// </summary>
public static class Hdf5DomainExtent
{
    /// <summary>The dataset's name in the instance group.</summary>
    public const string DatasetName = "domainExtent.polygon";

    /// <summary>
    /// Reads an instance's domain extent. The compound's members are
    /// <c>longitude</c> and <c>latitude</c>, or <c>X</c> and <c>Y</c>, in any case.
    /// </summary>
    /// <param name="instance">The feature instance group, e.g. <c>/WaterLevel/WaterLevel.01</c>.</param>
    /// <returns>
    /// The extent, or <see langword="null"/> when the instance has none or it
    /// has fewer than three usable vertices.
    /// </returns>
    public static CoverageDomainExtent? Read(IHdf5Group instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        var x = instance.TryReadCompoundMember(DatasetName, "longitude") ?? instance.TryReadCompoundMember(DatasetName, "X");
        var y = instance.TryReadCompoundMember(DatasetName, "latitude") ?? instance.TryReadCompoundMember(DatasetName, "Y");
        if (x is null || y is null || x.Count != y.Count || x.Count < 3 || !x.All(double.IsFinite) || !y.All(double.IsFinite))
        {
            return null;
        }

        return new CoverageDomainExtent([.. x.Zip(y, (px, py) => new CoverageCoordinate(px, py))]);
    }
}
