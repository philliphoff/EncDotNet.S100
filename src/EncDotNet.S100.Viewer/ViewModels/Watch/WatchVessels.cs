using System.Collections.ObjectModel;
using System.Globalization;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

namespace EncDotNet.S100.Viewer.ViewModels.Watch;

/// <summary>Finds the vessels the Watch panel's rows are about: their values, names and tags.</summary>
internal sealed class WatchVessels
{
    private readonly AisLayerSession _session;
    private readonly VesselTagState _tags;

    /// <summary>Creates the lookup.</summary>
    /// <param name="session">The loaded AIS layer.</param>
    /// <param name="tags">The tags on vessels.</param>
    public WatchVessels(AisLayerSession session, VesselTagState tags)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(tags);
        _session = session;
        _tags = tags;
    }

    /// <summary>Raised when the tags on vessels change, as <see cref="VesselTagState.Changed"/> is.</summary>
    public event EventHandler? TagsChanged
    {
        add => _tags.Changed += value;
        remove => _tags.Changed -= value;
    }

    /// <summary>The features of some vessels; those AIS no longer has are left out.</summary>
    /// <param name="ids">The vessels.</param>
    public Dictionary<TargetId, DynamicFeature> Find(IEnumerable<TargetId> ids)
    {
        var found = new Dictionary<TargetId, DynamicFeature>();
        var wanted = ids.ToHashSet();
        if (wanted.Count == 0 || _session.Current is not { } source)
            return found;
        foreach (var feature in source.CurrentFeatures)
        {
            var id = new TargetId(feature.Id);
            if (wanted.Contains(id))
                found[id] = feature;
        }

        return found;
    }

    /// <summary>A vessel's tags.</summary>
    /// <param name="id">The vessel.</param>
    /// <param name="features">The features found.</param>
    public IReadOnlyList<VesselTagChip> ChipsOf(TargetId id, Dictionary<TargetId, DynamicFeature> features) =>
        features.GetValueOrDefault(id) is { } feature && VesselSnapshot.From(feature, own: null) is { } vessel
            ? VesselTagChip.From(_tags.TagsOf(vessel.Mmsi, vessel.TagFacts))
            : [];

    /// <summary>A vessel's MMSI, or <see langword="null"/> when its id has none.</summary>
    /// <param name="id">The vessel.</param>
    public static uint? MmsiOf(TargetId id) =>
        uint.TryParse(id.Value.AsSpan(id.Value.LastIndexOf(':') + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var mmsi)
        && TargetId.ForMmsi(mmsi) == id
            ? mmsi
            : null;

    /// <summary>Makes a list show <paramref name="wanted"/> by moving what's there, so the rows keep the focus.</summary>
    /// <typeparam name="T">The rows' type.</typeparam>
    /// <param name="list">The list.</param>
    /// <param name="wanted">The rows, in order.</param>
    public static void Arrange<T>(ObservableCollection<T> list, IReadOnlyList<T> wanted)
    {
        for (var i = list.Count - 1; i >= 0; i--)
        {
            if (!wanted.Contains(list[i]))
                list.RemoveAt(i);
        }

        for (var i = 0; i < wanted.Count; i++)
        {
            var at = list.IndexOf(wanted[i]);
            if (at < 0)
                list.Insert(i, wanted[i]);
            else if (at != i)
                list.Move(at, i);
        }
    }
}
