using EncDotNet.S100.Pipelines.Vector.Portrayal;

namespace EncDotNet.S100.Core.Tests.Portrayal;

/// <summary>
/// A hand-built <see cref="IPortrayalDataView"/>: features, then information
/// types, with flat attributes, associations and spatial records.
/// </summary>
internal sealed class InMemoryPortrayalDataView : IPortrayalDataView
{
    private readonly List<Item> _items = [];
    private readonly Dictionary<SpatialId, SpatialRecord> _records = [];
    private int _featureCount;

    public int AddFeature(string code, string id, params SpatialAssociation[] spatial)
    {
        if (_items.Count != _featureCount)
            throw new InvalidOperationException("Add every feature before the information types.");
        _items.Add(new Item(code, id, spatial));
        return _featureCount++;
    }

    public int AddInformation(string code, string id)
    {
        _items.Add(new Item(code, id, []));
        return _items.Count - 1;
    }

    public void SetAttribute(int handle, string code, params string[] values) => _items[handle].Attributes[code] = values;

    public void AddAssociation(int handle, PortrayalAssociation association) => _items[handle].Associations.Add(association);

    public void AddRecord(SpatialRecord record) => _records[record.Id] = record;

    public ReadOnlySpan<int> FeatureHandles => Enumerable.Range(0, _featureCount).ToArray();

    public ReadOnlySpan<int> InformationHandles => Enumerable.Range(_featureCount, _items.Count - _featureCount).ToArray();

    public bool IsFeature(int handle) => handle < _featureCount;

    public string GetCode(int handle) => _items[handle].Code;

    public string GetExternalId(int handle) => _items[handle].Id;

    public bool TryGetHandle(string externalId, out int handle)
    {
        handle = _items.FindIndex(i => i.Id == externalId);
        return handle >= 0;
    }

    public IReadOnlyList<string> GetSimpleAttribute(int handle, string? attributePath, string attributeCode) =>
        string.IsNullOrEmpty(attributePath) && _items[handle].Attributes.TryGetValue(attributeCode, out var values) ? values : [];

    public int GetComplexAttributeCount(int handle, string? attributePath, string attributeCode) => 0;

    public void VisitAttributes(int handle, IPortrayalAttributeVisitor visitor)
    {
        foreach (var (code, values) in _items[handle].Attributes)
        {
            foreach (var value in values)
            {
                if (!string.IsNullOrEmpty(value))
                    visitor.SimpleAttribute(code, value);
            }
        }
    }

    public IReadOnlyList<PortrayalAssociation> GetAssociations(int handle) => _items[handle].Associations;

    public IReadOnlyList<SpatialAssociation> GetSpatialAssociations(int featureHandle) => _items[featureHandle].Spatial;

    public IReadOnlyList<SpatialMask> GetMasks(int featureHandle) => [];

    public SpatialRecord? GetSpatial(SpatialId id) => _records.GetValueOrDefault(id);

    public ReadOnlySpan<int> GetFeaturesUsingSpatial(SpatialId id) =>
        Enumerable.Range(0, _featureCount).Where(h => _items[h].Spatial.Any(s => s.Spatial == id)).ToArray();

    private sealed record Item(string Code, string Id, SpatialAssociation[] Spatial)
    {
        public Dictionary<string, string[]> Attributes { get; } = [];

        public List<PortrayalAssociation> Associations { get; } = [];
    }
}
