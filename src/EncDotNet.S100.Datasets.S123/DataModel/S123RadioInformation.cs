namespace EncDotNet.S100.Datasets.S123.DataModel;

/// <summary>
/// The radio information about one S-123 feature that a mariner looks up:
/// its frequencies and channels, schedules, broadcasts and contacts,
/// gathered through the feature's information associations.
/// </summary>
/// <remarks>
/// <para>
/// The information types are found by following information associations
/// from the feature, then from what they reach, up to
/// <see cref="MaxDepth"/> steps, each object once. That covers the S-123
/// Feature Catalogue Edition 2.0.0 bindings that carry radio information:
/// <c>theTransmissionDetails</c>, <c>theBroadcastDetails</c> (and its
/// <c>theTransmissionDetails</c>), <c>theServiceHours</c>,
/// <c>theContactDetails</c>, <c>coordinatingAuthority</c> /
/// <c>connectivityServiceProvider</c> (an <c>Authority</c> and its contact
/// and hours), <c>theControlCentre</c> (a <c>RadioControlCentre</c>, its
/// contact, hours and <c>theTMAS</c>) and <c>theTMAS</c>.
/// </para>
/// <para>
/// Feature associations (<c>serviceProvider</c>, <c>serviceArea</c>) aren't
/// followed: a station's frequencies aren't its service area's.
/// </para>
/// </remarks>
public sealed class S123RadioInformation
{
    /// <summary>The number of association steps followed from the feature.</summary>
    public const int MaxDepth = 3;

    /// <summary>The feature the information is about.</summary>
    public required S123FeatureRecord Feature { get; init; }

    /// <summary>The transmission details: frequencies, channels, band and emission.</summary>
    public IReadOnlyList<S123TransmissionDetails> Transmissions { get; init; } = [];

    /// <summary>The broadcast details: content and transmission times.</summary>
    public IReadOnlyList<S123BroadcastDetails> Broadcasts { get; init; } = [];

    /// <summary>The service hours.</summary>
    public IReadOnlyList<S123ServiceHours> ServiceHours { get; init; } = [];

    /// <summary>The contact details, each with the authority or centre it was reached through.</summary>
    public IReadOnlyList<S123ContactEntry> Contacts { get; init; } = [];

    /// <summary>The radio control and rescue co-ordination centres.</summary>
    public IReadOnlyList<S123RadioControlCentre> ControlCentres { get; init; } = [];

    /// <summary>The authorities.</summary>
    public IReadOnlyList<S123Authority> Authorities { get; init; } = [];

    /// <summary>The telemedical assistance services.</summary>
    public IReadOnlyList<S123TelemedicalAssistanceService> TelemedicalServices { get; init; } = [];

    /// <summary>Whether the feature reaches no radio information at all.</summary>
    public bool IsEmpty =>
        Transmissions.Count == 0 && Broadcasts.Count == 0 && ServiceHours.Count == 0
        && Contacts.Count == 0 && ControlCentres.Count == 0 && Authorities.Count == 0
        && TelemedicalServices.Count == 0;

    /// <summary>Gathers the radio information of <paramref name="feature"/>.</summary>
    /// <param name="feature">A feature of a projected <see cref="S123RadioServicesDataset"/>.</param>
    public static S123RadioInformation For(S123FeatureRecord feature)
    {
        ArgumentNullException.ThrowIfNull(feature);

        var transmissions = new List<S123TransmissionDetails>();
        var broadcasts = new List<S123BroadcastDetails>();
        var hours = new List<S123ServiceHours>();
        var contacts = new List<S123ContactEntry>();
        var centres = new List<S123RadioControlCentre>();
        var authorities = new List<S123Authority>();
        var tmas = new List<S123TelemedicalAssistanceService>();

        var visited = new HashSet<S123Object>(ReferenceEqualityComparer.Instance) { feature };
        var frontier = new List<(S123Object Item, S123InformationRecord? Via)> { (feature, null) };
        for (var depth = 0; depth < MaxDepth && frontier.Count > 0; depth++)
        {
            var next = new List<(S123Object, S123InformationRecord?)>();
            foreach (var (item, via) in frontier)
            {
                foreach (var association in item.Associations)
                {
                    if (association.Target is not S123InformationRecord target || !visited.Add(target))
                        continue;
                    switch (target)
                    {
                        case S123TransmissionDetails t: transmissions.Add(t); break;
                        case S123BroadcastDetails b: broadcasts.Add(b); break;
                        case S123ServiceHours h: hours.Add(h); break;
                        case S123ContactDetails c: contacts.Add(new S123ContactEntry(c, via)); break;
                        case S123RadioControlCentre r: centres.Add(r); break;
                        case S123Authority a: authorities.Add(a); break;
                        case S123TelemedicalAssistanceService m: tmas.Add(m); break;
                    }

                    // A contact reached through an authority or centre is that
                    // authority's or centre's.
                    next.Add((target, target is S123Authority or S123RadioControlCentre ? target : via));
                }
            }

            frontier = next;
        }

        return new S123RadioInformation
        {
            Feature = feature,
            Transmissions = transmissions,
            Broadcasts = broadcasts,
            ServiceHours = hours,
            Contacts = contacts,
            ControlCentres = centres,
            Authorities = authorities,
            TelemedicalServices = tmas,
        };
    }
}

/// <summary>Contact details, with the authority or centre they belong to.</summary>
/// <param name="Details">The contact details.</param>
/// <param name="Owner">
/// The <c>Authority</c> or <c>RadioControlCentre</c> the contact was reached
/// through, or <c>null</c> when the feature references it directly.
/// </param>
public sealed record S123ContactEntry(S123ContactDetails Details, S123InformationRecord? Owner)
{
    /// <summary>The contact's own name, else its owner's, else <c>null</c>.</summary>
    public string? DisplayName => Details.Name ?? Owner?.Name;
}
