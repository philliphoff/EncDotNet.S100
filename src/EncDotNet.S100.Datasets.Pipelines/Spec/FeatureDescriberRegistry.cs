using System.Collections.Concurrent;

namespace EncDotNet.S100.Datasets.Pipelines.Spec;

/// <summary>
/// Lookup table from spec name (canonical <c>"S-NNN"</c>) to the
/// describer that handles it. <see cref="Default"/> is populated with
/// every describer this assembly ships with.
/// </summary>
public sealed class FeatureDescriberRegistry
{
    private readonly ConcurrentDictionary<string, ISpecFeatureDescriber> _byName;

    internal FeatureDescriberRegistry(IEnumerable<ISpecFeatureDescriber> describers)
    {
        ArgumentNullException.ThrowIfNull(describers);
        _byName = new ConcurrentDictionary<string, ISpecFeatureDescriber>(StringComparer.Ordinal);
        foreach (var d in describers)
        {
            _byName[d.SpecName] = d;
        }
    }

    /// <summary>Default registry, containing the describers shipped with this assembly.</summary>
    public static FeatureDescriberRegistry Default { get; } = new FeatureDescriberRegistry(
    [
        new S101FeatureDescriber(),
        // S-401 inland ENC shares the S-101 ISO 8211 record model.
        new S101FeatureDescriber("S-401"),
        // S-57 cells load translated to the in-memory S-101 model (S101DatasetData),
        // so the S-101 describer reads them as they are portrayed and queried.
        new S101FeatureDescriber("S-57"),
        new S102FeatureDescriber(),
        new S104FeatureDescriber(),
        new S111FeatureDescriber(),
        new S124FeatureDescriber(),
        new GmlFeatureDescriber("S-122"),
        new GmlFeatureDescriber("S-125"),
        new GmlFeatureDescriber("S-127"),
        new GmlFeatureDescriber("S-128"),
        new S129FeatureDescriber(),
        new GmlFeatureDescriber("S-123"),
        new GmlFeatureDescriber("S-131"),
        new GmlFeatureDescriber("S-201"),
        new GmlFeatureDescriber("S-411"),
        new S412FeatureDescriber(),
        new GmlFeatureDescriber("S-421"),
        // CAP weather warnings (not S-100): each area's attributes are its
        // pick report's values.
        new GmlFeatureDescriber(Core.SpecName.Cap),
    ]);

    internal ISpecFeatureDescriber? Get(string specName) =>
        _byName.TryGetValue(specName, out var d) ? d : null;
}
