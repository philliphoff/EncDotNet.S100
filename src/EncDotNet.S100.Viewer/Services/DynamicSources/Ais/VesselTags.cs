using System.Globalization;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Portrayals.Application;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Viewer.Resources;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

/// <summary>A tag a vessel can carry: built in or the user's own.</summary>
/// <param name="Id">The id kept in the settings.</param>
/// <param name="Name">The full name: "Dangerous cargo".</param>
/// <param name="ChipText">The text of its chip in a row: "DG".</param>
/// <param name="MapText">The text after the vessel's name on the map: "DG".</param>
/// <param name="Colour">The chip's, halo's and label's colour.</param>
internal sealed record VesselTagDefinition(string Id, string Name, string ChipText, string MapText, VesselMarkColour Colour);

/// <summary>A tag a vessel carries now.</summary>
/// <param name="Definition">The tag.</param>
/// <param name="AutomaticSource">Why AIS gave it, "automatic · type 81"; <see langword="null"/> when the user gave it.</param>
internal sealed record VesselTag(VesselTagDefinition Definition, string? AutomaticSource = null)
{
    /// <summary>Whether AIS gave it.</summary>
    public bool IsAutomatic => AutomaticSource is not null;
}

/// <summary>What AIS says about a vessel that automatic tags read.</summary>
/// <param name="ShipType">The raw ship type code.</param>
/// <param name="Status">The navigation status.</param>
/// <param name="DraughtMetres">The draught.</param>
internal readonly record struct VesselTagFacts(int? ShipType, AisNavigationStatus? Status, double? DraughtMetres)
{
    /// <summary>Reads the facts from an AIS target's attributes.</summary>
    /// <param name="feature">The target.</param>
    public static VesselTagFacts From(DynamicFeature feature)
    {
        ArgumentNullException.ThrowIfNull(feature);
        var attributes = feature.Attributes;
        return new VesselTagFacts(
            attributes.TryGetValue(AisTargetAttributes.ShipType, out var type) && type is int code ? code : null,
            attributes.TryGetValue(AisTargetAttributes.NavigationStatus, out var status) && status is AisNavigationStatus s ? s : null,
            attributes.TryGetValue(AisTargetAttributes.DraughtMetres, out var draught) && draught is double d ? d : null);
    }
}

/// <summary>
/// The tags and notes at one moment. It never changes, so the map can read it
/// on any thread; <see cref="VesselTagState"/> makes a new one for each change.
/// </summary>
internal sealed class VesselTagSnapshot
{
    /// <summary>The id of Dangerous cargo.</summary>
    public const string DangerousCargo = "dg";

    /// <summary>The id of Deep draught.</summary>
    public const string DeepDraught = "deep";

    /// <summary>The id of Pilot required.</summary>
    public const string PilotRequired = "pilot";

    /// <summary>The id of Tow.</summary>
    public const string Tow = "tow";

    /// <summary>The id of Watch.</summary>
    public const string Watch = "watch";

    private readonly Dictionary<uint, VesselTagEntry> _entries;
    private readonly Dictionary<string, VesselTagDefinition> _byId;

    /// <summary>Takes the settings as they are now.</summary>
    /// <param name="settings">The settings.</param>
    public VesselTagSnapshot(VesselTagSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Settings = settings;

        // In order of importance: the first tag of a vessel colours its halo.
        Definitions =
        [
            new(DangerousCargo, Strings.VesselTag_DangerousCargo, Strings.VesselTag_DangerousCargo_Short, Strings.VesselTag_DangerousCargo_Short, VesselMarkColour.Teal),
            new(Watch, Strings.VesselTag_Watch, Strings.VesselTag_Watch, Strings.VesselTag_Watch, VesselMarkColour.Violet),
            new(DeepDraught, Strings.VesselTag_DeepDraught, Strings.VesselTag_DeepDraught, Strings.VesselTag_DeepDraught_Map, VesselMarkColour.Blue),
            new(PilotRequired, Strings.VesselTag_PilotRequired, Strings.VesselTag_PilotRequired, Strings.VesselTag_PilotRequired_Map, VesselMarkColour.Slate),
            new(Tow, Strings.VesselTag_Tow, Strings.VesselTag_Tow, Strings.VesselTag_Tow, VesselMarkColour.Olive),
            .. settings.CustomTags
                .Where(t => !string.IsNullOrWhiteSpace(t.Id) && !string.IsNullOrWhiteSpace(t.Name))
                .Select(t => new VesselTagDefinition(t.Id, t.Name.Trim(), t.Name.Trim(), t.Name.Trim(), t.Colour)),
        ];
        _byId = Definitions.DistinctBy(d => d.Id).ToDictionary(d => d.Id, StringComparer.Ordinal);
        _entries = settings.Vessels.DistinctBy(v => v.Mmsi).ToDictionary(v => v.Mmsi);
    }

    /// <summary>The settings it was made from.</summary>
    public VesselTagSettings Settings { get; }

    /// <summary>Every tag, in order of importance.</summary>
    public IReadOnlyList<VesselTagDefinition> Definitions { get; }

    /// <summary>The tag with an id, or <see langword="null"/>.</summary>
    /// <param name="id">The id.</param>
    public VesselTagDefinition? Definition(string id) => _byId.GetValueOrDefault(id);

    /// <summary>A vessel's entry, or <see langword="null"/> when it has none or it expired.</summary>
    /// <param name="mmsi">The vessel.</param>
    /// <param name="now">The time.</param>
    public VesselTagEntry? Entry(uint mmsi, DateTimeOffset now) =>
        _entries.TryGetValue(mmsi, out var entry) && !entry.HasExpired(now) ? entry : null;

    /// <summary>The automatic tags AIS gives a vessel, whether or not the user turned them off for it.</summary>
    /// <param name="facts">What AIS says.</param>
    public IReadOnlyList<VesselTag> Automatic(VesselTagFacts facts)
    {
        var tags = new List<VesselTag>(3);
        if (Settings.AutomaticDangerousCargo && facts.ShipType is { } type && AisShipTypeFacts.IsHazardous(type))
            tags.Add(new VesselTag(_byId[DangerousCargo], Format(Strings.VesselTag_AutomaticTypeFormat, type)));
        if (Settings.AutomaticDeepDraught
            && facts.DraughtMetres is { } draught
            && AisShipTypeFacts.IsDeepDraught(Length.FromMetres(draught), Length.FromMetres(Settings.DeepDraught)))
        {
            tags.Add(new VesselTag(_byId[DeepDraught], Format(Strings.VesselTag_AutomaticDraughtFormat, draught)));
        }

        if (Settings.AutomaticTow && AisShipTypeFacts.IsTowing(facts.ShipType, facts.Status))
        {
            tags.Add(new VesselTag(_byId[Tow], facts.ShipType is { } code && AisShipTypeFacts.ServiceCraft(code) == AisServiceCraft.Towing
                ? Format(Strings.VesselTag_AutomaticTypeFormat, code)
                : Strings.VesselTag_AutomaticStatus));
        }

        return tags;
    }

    /// <summary>The tags a vessel carries now, in order of importance: the user's and the automatic ones not turned off.</summary>
    /// <param name="mmsi">The vessel, or <see langword="null"/> when it has no MMSI.</param>
    /// <param name="facts">What AIS says.</param>
    /// <param name="now">The time.</param>
    public IReadOnlyList<VesselTag> TagsOf(uint? mmsi, VesselTagFacts facts, DateTimeOffset now)
    {
        var entry = mmsi is { } m ? Entry(m, now) : null;
        var automatic = Automatic(facts)
            .Where(t => entry is null || !entry.AutomaticOff.Contains(t.Definition.Id, StringComparer.Ordinal))
            .ToDictionary(t => t.Definition.Id, StringComparer.Ordinal);
        if (entry is null && automatic.Count == 0)
            return [];
        var given = entry?.Tags.ToHashSet(StringComparer.Ordinal) ?? [];
        var tags = new List<VesselTag>();
        foreach (var definition in Definitions)
        {
            // A tag the user gave as well is the user's.
            if (given.Contains(definition.Id))
                tags.Add(new VesselTag(definition));
            else if (automatic.TryGetValue(definition.Id, out var tag))
                tags.Add(tag);
        }

        return tags;
    }

    /// <summary>The map's mark for a set of tags: the first one's colour, every one's map text.</summary>
    /// <param name="tags">The tags, in order of importance.</param>
    public static VesselMark? MarkOf(IReadOnlyList<VesselTag> tags) => tags.Count == 0
        ? null
        : new VesselMark(tags[0].Definition.Colour, string.Join(" · ", tags.Select(t => t.Definition.MapText)));

    /// <summary>The map's marks: reads each AIS target's MMSI and facts.</summary>
    /// <param name="time">The clock, so an entry that expires leaves at the next redraw.</param>
    public VesselMarkProvider ToMarkProvider(TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        return feature =>
        {
            var mmsi = feature.Attributes.TryGetValue(AisTargetAttributes.Mmsi, out var value) && value is uint m ? m : (uint?)null;
            return MarkOf(TagsOf(mmsi, VesselTagFacts.From(feature), time.GetUtcNow()));
        };
    }

    private static string Format(string format, object value) => string.Format(CultureInfo.CurrentCulture, format, value);
}
