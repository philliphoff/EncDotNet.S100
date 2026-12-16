using EncDotNet.S100.DataModel;
using EncDotNet.S100.Features;
using static EncDotNet.S100.Datasets.S123.DataModel.S123AttributeReading;

namespace EncDotNet.S100.Datasets.S123.DataModel;

/// <summary>
/// The typed projection of an <see cref="S123Dataset"/>: radio stations,
/// service areas and the information types that carry frequencies,
/// schedules and contact details, with every association resolved (S-123
/// Feature Catalogue Edition 2.0.0).
/// </summary>
/// <remarks>
/// <para>
/// Built by <see cref="From"/>. A reference whose target isn't in the dataset
/// leaves <see cref="S123Association.Target"/> <c>null</c>, is listed in
/// <see cref="UnresolvedAssociations"/> and reported as an
/// <c>xlink.unresolved</c> diagnostic. Projection never throws for bad data,
/// only for a dataset with no objects at all.
/// </para>
/// <para>
/// Portrayal doesn't use this model: the Lua rules read the parsed
/// <see cref="S123Feature"/>s through the portrayal data view.
/// </para>
/// </remarks>
public sealed class S123RadioServicesDataset
{
    private readonly Dictionary<string, S123Object> _byId;

    private S123RadioServicesDataset(Dictionary<string, S123Object> byId) => _byId = byId;

    /// <summary>The dataset identifier (<c>gml:id</c> of the root).</summary>
    public string? DatasetIdentifier { get; init; }

    /// <summary>The declared product identifier.</summary>
    public string? ProductIdentifier { get; init; }

    /// <summary>The declared edition, or <c>null</c>.</summary>
    public string? DeclaredEdition { get; init; }

    /// <summary>The dataset title, or <c>null</c>.</summary>
    public string? DatasetTitle { get; init; }

    /// <summary>Every feature, in encoded order.</summary>
    public required IReadOnlyList<S123FeatureRecord> Features { get; init; }

    /// <summary>Every information type, in encoded order.</summary>
    public required IReadOnlyList<S123InformationRecord> InformationTypes { get; init; }

    /// <summary>The radio stations, in encoded order.</summary>
    public IReadOnlyList<S123RadioStation> RadioStations => [.. Features.OfType<S123RadioStation>()];

    /// <summary>The service and responsibility areas, in encoded order.</summary>
    public IReadOnlyList<S123ServiceArea> ServiceAreas => [.. Features.OfType<S123ServiceArea>()];

    /// <summary>Associations whose target isn't in the dataset.</summary>
    public required IReadOnlyList<S123UnresolvedAssociation> UnresolvedAssociations { get; init; }

    /// <summary>The parsed dataset this model projects.</summary>
    public required S123Dataset Source { get; init; }

    /// <summary>The feature or information type with <c>gml:id</c> <paramref name="id"/>, or <c>null</c>.</summary>
    /// <param name="id">The <c>gml:id</c>.</param>
    public S123Object? Find(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        return _byId.GetValueOrDefault(id);
    }

    /// <summary>
    /// The radio information a mariner needs about the feature with
    /// <c>gml:id</c> <paramref name="featureId"/>: its frequencies, schedules
    /// and contacts, gathered through its information associations; or
    /// <c>null</c> when the dataset has no such feature.
    /// </summary>
    /// <param name="featureId">The feature's <c>gml:id</c>.</param>
    public S123RadioInformation? RadioInformationFor(string featureId) =>
        Find(featureId) is S123FeatureRecord feature ? S123RadioInformation.For(feature) : null;

    /// <summary>Projects <paramref name="dataset"/> into the typed model.</summary>
    /// <param name="dataset">The parsed dataset.</param>
    /// <param name="diagnostics">Duplicate identifiers and unresolved references found while projecting.</param>
    /// <exception cref="ArgumentNullException"><paramref name="dataset"/> is <c>null</c>.</exception>
    /// <exception cref="InvalidOperationException">The dataset has neither features nor information types.</exception>
    public static S123RadioServicesDataset From(S123Dataset dataset, out IReadOnlyList<ProjectionDiagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        if (dataset.Features.Count == 0 && dataset.InformationTypes.Count == 0)
            throw new InvalidOperationException("Dataset contains no features and no information types.");

        var report = new List<ProjectionDiagnostic>();
        var byId = new Dictionary<string, S123Object>(StringComparer.Ordinal);

        var informationTypes = dataset.InformationTypes.Select(ProjectInformation).ToList();
        var features = dataset.Features.Select(ProjectFeature).ToList();
        var all = informationTypes.Cast<S123Object>().Concat(features).ToList();

        foreach (var item in all)
        {
            if (string.IsNullOrEmpty(item.Id) || byId.TryAdd(item.Id, item))
                continue;
            report.Add(new ProjectionDiagnostic
            {
                Severity = DiagnosticSeverity.Warning,
                Message = $"Duplicate gml:id '{item.Id}'.",
                Code = "s123.id.duplicate",
                RelatedId = item.Id,
            });
        }

        var unresolved = new List<S123UnresolvedAssociation>();
        foreach (var item in all)
        {
            foreach (var association in item.Associations)
            {
                association.Target = byId.GetValueOrDefault(association.TargetId);
                if (association.Target is not null)
                    continue;
                unresolved.Add(new S123UnresolvedAssociation(item, association));
                report.Add(new ProjectionDiagnostic
                {
                    Severity = DiagnosticSeverity.Warning,
                    Message = $"'{item.Id}' {association.Role} references '{association.TargetId}', which isn't in the dataset.",
                    Code = "xlink.unresolved",
                    RelatedId = item.Id,
                    RelatedAttribute = association.Role,
                });
            }
        }

        diagnostics = report;
        return new S123RadioServicesDataset(byId)
        {
            DatasetIdentifier = dataset.DatasetIdentifier,
            ProductIdentifier = dataset.ProductIdentifier,
            DeclaredEdition = dataset.DeclaredEdition,
            DatasetTitle = dataset.DatasetTitle,
            Features = features,
            InformationTypes = informationTypes,
            UnresolvedAssociations = unresolved,
            Source = dataset,
        };
    }

    private static IReadOnlyList<S123Association> Associations(IReadOnlyList<GmlReference> references) =>
        [.. references
            .Where(r => !string.IsNullOrEmpty(r.TargetId))
            .Select(r => new S123Association { Role = r.Role, TargetId = r.TargetId })];

    private static S123FeatureRecord ProjectFeature(S123Feature f)
    {
        var a = f.Attributes;
        var names = Names(a);
        var associations = Associations(f.References);
        switch (f.FeatureType)
        {
            case S123FeatureTypes.RadioStation:
                var identifiers = a.GetComplex("radiocommunicationIdentifier").Select(c => c.SubAttributes).ToList();
                return new S123RadioStation
                {
                    Id = f.Id,
                    Code = f.FeatureType,
                    Names = names,
                    Attributes = a,
                    Associations = associations,
                    Source = f,
                    Categories = ListedValues(a, "categoryOfRadioStation"),
                    EstimatedRangeNauticalMiles = Double(a.GetValueOrDefault("estimatedRangeOfTransmission")),
                    TransmissionContent = a.GetValueOrDefault("transmissionContent"),
                    HoursOfWatch = a.GetValueOrDefault("hoursOfWatch"),
                    CallSigns = [.. identifiers.SelectMany(s => s.GetValues("callSign"))],
                    MmsiCodes = [.. identifiers.SelectMany(s => s.GetValues("mMSICode"))],
                    SelectiveCallNumbers = [.. identifiers.SelectMany(s => s.GetValues("selectiveCallNumber"))],
                    CoastStationIdentificationCodes = [.. identifiers.SelectMany(s => s.GetValues("coastStationIdentificationCode"))],
                };
            case S123FeatureTypes.NavArea:
            case S123FeatureTypes.MetArea:
            case S123FeatureTypes.GmdssArea:
            case S123FeatureTypes.NavtexServiceArea:
            case S123FeatureTypes.RadioServiceArea:
            case S123FeatureTypes.SearchAndRescueRegion:
            case S123FeatureTypes.WeatherForecastAndWarningArea:
            case S123FeatureTypes.ConnectivitySubscriptionArea:
            case S123FeatureTypes.IndeterminateZone:
                return new S123ServiceArea
                {
                    Id = f.Id,
                    Code = f.FeatureType,
                    Names = names,
                    Attributes = a,
                    Associations = associations,
                    Source = f,
                    AreaIdentifier = a.GetValueOrDefault("idNAVAREA") ?? a.GetValueOrDefault("idMETAREA"),
                    Category = Listed(a, "categoryOfGMDSSArea")
                        ?? Listed(a, "typeOfNAVTEXService")
                        ?? Listed(a, "categoryOfForecastOrWarningArea")
                        ?? Listed(a, "categoryOfConnectivitySubscription"),
                    TransmitterIdentificationCharacter = a.GetValueOrDefault("transmitterIdentificationCharacter"),
                    Nationality = a.GetValueOrDefault("nationality"),
                };
            default:
                return new S123OtherFeature
                {
                    Id = f.Id,
                    Code = f.FeatureType,
                    Names = names,
                    Attributes = a,
                    Associations = associations,
                    Source = f,
                };
        }
    }

    private static S123InformationRecord ProjectInformation(S123InformationType i)
    {
        var a = i.Attributes;
        var names = Names(a);
        var associations = Associations(i.References);
        return i.TypeCode switch
        {
            S123InformationTypes.TransmissionDetails => new S123TransmissionDetails
            {
                Id = i.Id,
                Code = i.TypeCode,
                Names = names,
                Attributes = a,
                Associations = associations,
                Source = i,
                RadioServices = ListedValues(a, "typeOfRadioService"),
                FrequencyBand = Listed(a, "frequencyBand"),
                ClassOfEmission = a.GetValueOrDefault("classOfEmission"),
                CommunicationStandard = a.GetValueOrDefault("communicationStandard"),
                Channels = [.. a.GetComplex("radioChannelDetails").Select(c => Channel(c.SubAttributes))],
            },
            S123InformationTypes.BroadcastDetails => new S123BroadcastDetails
            {
                Id = i.Id,
                Code = i.TypeCode,
                Names = names,
                Attributes = a,
                Associations = associations,
                Source = i,
                ContentTypes = [.. a.GetComplex("broadcastContent").SelectMany(c => ListedValues(c.SubAttributes, "typeOfBroadcastContent"))],
                Category = Listed(a, "categoryOfBroadcastCommunication"),
                Languages = a.GetValues("language"),
                TransmissionTimes = [.. a.GetComplex("timesOfTransmission").Select(t => TransmissionTimes(t.SubAttributes))],
                Intervals = [.. a.GetComplex("timeIntervalsByDayOfWeek").Select(t => Intervals(t.SubAttributes))],
            },
            S123InformationTypes.ContactDetails => new S123ContactDetails
            {
                Id = i.Id,
                Code = i.TypeCode,
                Names = names,
                Attributes = a,
                Associations = associations,
                Source = i,
                CallName = a.GetValueOrDefault("callName"),
                CallSign = a.GetValueOrDefault("callSign"),
                Mmsi = a.GetValueOrDefault("mMSICode"),
                Channels = a.GetValues("communicationChannel"),
                Instructions = a.GetValueOrDefault("contactInstructions"),
                Telecommunications = Telecommunications(a),
                OnlineResources = OnlineResources(a),
            },
            S123InformationTypes.ServiceHours => new S123ServiceHours
            {
                Id = i.Id,
                Code = i.TypeCode,
                Names = names,
                Attributes = a,
                Associations = associations,
                Source = i,
                Schedules = [.. a.GetComplex("scheduleByDayOfWeek").Select(s => Schedule(s.SubAttributes))],
            },
            S123InformationTypes.RadioControlCentre => new S123RadioControlCentre
            {
                Id = i.Id,
                Code = i.TypeCode,
                Names = names,
                Attributes = a,
                Associations = associations,
                Source = i,
                IsMrcc = Bool(a.GetValueOrDefault("isMRCC")),
                AcceptsAmver = Bool(a.GetValueOrDefault("acceptAMVER")),
                HoursOfWatch = a.GetValueOrDefault("hoursOfWatch"),
            },
            S123InformationTypes.Authority => new S123Authority
            {
                Id = i.Id,
                Code = i.TypeCode,
                Names = names,
                Attributes = a,
                Associations = associations,
                Source = i,
                Category = Listed(a, "categoryOfAuthority"),
            },
            S123InformationTypes.TelemedicalAssistanceService => new S123TelemedicalAssistanceService
            {
                Id = i.Id,
                Code = i.TypeCode,
                Names = names,
                Attributes = a,
                Associations = associations,
                Source = i,
                Instructions = a.GetValueOrDefault("contactInstructions"),
                LanguageInformation = a.GetValueOrDefault("languageInformation"),
                Telecommunications = Telecommunications(a),
                OnlineResources = OnlineResources(a),
            },
            _ => new S123OtherInformation
            {
                Id = i.Id,
                Code = i.TypeCode,
                Names = names,
                Attributes = a,
                Associations = associations,
                Source = i,
            },
        };
    }
}

/// <summary>An association whose target isn't in the dataset.</summary>
/// <param name="Source">The object that holds the association.</param>
/// <param name="Association">The association.</param>
public sealed record S123UnresolvedAssociation(S123Object Source, S123Association Association);
