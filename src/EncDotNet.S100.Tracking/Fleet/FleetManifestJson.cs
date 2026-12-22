using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking.Fleet;

/// <summary>
/// Trim-safe JSON serialization and deserialization for collections of
/// <see cref="FleetDefinition"/> manifests using a camelCase schema with
/// metric/SI units.
/// </summary>
public static partial class FleetManifestJson
{
    /// <summary>The manifest schema version written by this library.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>Serializes <paramref name="fleets"/> to a formatted JSON manifest string.</summary>
    /// <param name="fleets">The fleet definitions to serialize.</param>
    /// <returns>The JSON manifest representation.</returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="fleets"/> or any element is <see langword="null"/>.
    /// </exception>
    public static string Serialize(IReadOnlyList<FleetDefinition> fleets)
    {
        ArgumentNullException.ThrowIfNull(fleets);

        var fleetDtos = new FleetDto[fleets.Count];
        for (var i = 0; i < fleets.Count; i++)
        {
            var fleet = fleets[i];
            ArgumentNullException.ThrowIfNull(fleet, nameof(fleets));
            fleetDtos[i] = ToDto(fleet);
        }

        var manifest = new ManifestDto
        {
            SchemaVersion = CurrentSchemaVersion,
            Fleets = fleetDtos,
        };

        return JsonSerializer.Serialize(manifest, FleetManifestJsonContext.Default.ManifestDto);
    }

    /// <summary>Deserializes a JSON fleet manifest string into <see cref="FleetDefinition"/> instances.</summary>
    /// <param name="json">The JSON manifest content.</param>
    /// <returns>The deserialized fleet definitions in document order.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="json"/> is <see langword="null"/>.</exception>
    /// <exception cref="JsonException">Thrown when <paramref name="json"/> is malformed JSON.</exception>
    /// <exception cref="NotSupportedException">Thrown when the manifest specifies a newer, unsupported schema version.</exception>
    /// <exception cref="FormatException">Thrown when a fleet or vessel entry violates required schema constraints.</exception>
    public static IReadOnlyList<FleetDefinition> Deserialize(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        var manifest = JsonSerializer.Deserialize(json, FleetManifestJsonContext.Default.ManifestDto)
            ?? throw new JsonException("Fleet manifest JSON is empty or null.");

        if (manifest.SchemaVersion > CurrentSchemaVersion)
        {
            throw new NotSupportedException(
                $"Fleet manifest schema version {manifest.SchemaVersion} is newer than supported version {CurrentSchemaVersion}.");
        }

        if (manifest.SchemaVersion < 1)
        {
            throw new FormatException(
                $"Fleet manifest schemaVersion must be between 1 and {CurrentSchemaVersion}, got {manifest.SchemaVersion}.");
        }

        if (manifest.Fleets is null || manifest.Fleets.Count == 0)
        {
            return ReadOnlyCollection<FleetDefinition>.Empty;
        }

        var fleets = new FleetDefinition[manifest.Fleets.Count];
        for (var i = 0; i < manifest.Fleets.Count; i++)
        {
            var dto = manifest.Fleets[i]
                ?? throw new FormatException($"Fleet entry at index {i} must not be null.");
            fleets[i] = FromDto(dto, i);
        }

        return Array.AsReadOnly(fleets);
    }

    private static FleetDto ToDto(FleetDefinition fleet)
    {
        var vesselDtos = new VesselDto[fleet.Vessels.Count];
        for (var i = 0; i < fleet.Vessels.Count; i++)
        {
            var vessel = fleet.Vessels[i];
            vesselDtos[i] = new VesselDto
            {
                Key = vessel.Key.Value,
                Imo = vessel.Imo?.Value,
                BoundMmsi = vessel.BoundMmsi,
                Name = vessel.Name,
                CallSign = vessel.CallSign,
                LengthM = vessel.Length?.TotalMetres,
                BeamM = vessel.Beam?.TotalMetres,
                DraftM = vessel.Draft?.TotalMetres,
                SquatM = vessel.Squat?.TotalMetres,
                RequiredUkcM = vessel.RequiredUkc?.TotalMetres,
                AirDraftM = vessel.AirDraft?.TotalMetres,
                RequiredAirGapM = vessel.RequiredAirGap?.TotalMetres,
                MaxWindSpeedMps = vessel.MaxWindSpeed?.TotalMetresPerSecond,
                MaxWaveHeightM = vessel.MaxWaveHeight?.TotalMetres,
                Notes = vessel.Notes,
                Metadata = vessel.Metadata.Count > 0
                    ? new Dictionary<string, string>(vessel.Metadata, StringComparer.Ordinal)
                    : null,
            };
        }

        return new FleetDto
        {
            Id = fleet.Id,
            Name = fleet.Name,
            ShortLabel = fleet.ShortLabel,
            ColourKey = fleet.ColourKey,
            IsReadOnly = fleet.IsReadOnly,
            Vessels = vesselDtos,
        };
    }

    private static FleetDefinition FromDto(FleetDto dto, int fleetIndex)
    {
        if (string.IsNullOrWhiteSpace(dto.Id))
        {
            throw new FormatException($"Fleet entry at index {fleetIndex} is missing a non-empty 'id'.");
        }

        if (string.IsNullOrWhiteSpace(dto.Name))
        {
            throw new FormatException($"Fleet '{dto.Id}' is missing a non-empty 'name'.");
        }

        var vessels = new List<VesselProfile>(dto.Vessels?.Count ?? 0);
        if (dto.Vessels is not null)
        {
            for (var i = 0; i < dto.Vessels.Count; i++)
            {
                var vesselDto = dto.Vessels[i]
                    ?? throw new FormatException($"Vessel entry at index {i} in fleet '{dto.Id}' must not be null.");
                vessels.Add(FromVesselDto(vesselDto, dto.Id, i));
            }
        }

        return new FleetDefinition
        {
            Id = dto.Id,
            Name = dto.Name,
            ShortLabel = dto.ShortLabel,
            ColourKey = dto.ColourKey,
            IsReadOnly = dto.IsReadOnly ?? false,
            Vessels = vessels,
        };
    }

    private static VesselProfile FromVesselDto(VesselDto dto, string fleetId, int vesselIndex)
    {
        ImoNumber? imo = null;
        if (dto.Imo is { } rawImo)
        {
            if (!ImoNumber.TryCreate(rawImo, out var parsedImo))
            {
                throw new FormatException(
                    $"Vessel at index {vesselIndex} in fleet '{fleetId}' has invalid IMO number '{rawImo}'.");
            }

            imo = parsedImo;
        }

        if (dto.BoundMmsi == 0)
        {
            throw new FormatException(
                $"Vessel at index {vesselIndex} in fleet '{fleetId}' has invalid MMSI '0'.");
        }

        VesselKey key;
        if (!string.IsNullOrWhiteSpace(dto.Key))
        {
            key = VesselKey.Parse(dto.Key);
            if (key.Imo is { } keyImo)
            {
                if (imo is { } explicitImo && explicitImo != keyImo)
                {
                    throw new FormatException(
                        $"Vessel at index {vesselIndex} in fleet '{fleetId}' has mismatched key '{key}' and IMO '{explicitImo}'.");
                }

                imo ??= keyImo;
            }
        }
        else if (imo is not null || dto.BoundMmsi is not null)
        {
            key = VesselKey.FromIdentity(imo, dto.BoundMmsi);
        }
        else
        {
            throw new FormatException(
                $"Vessel at index {vesselIndex} in fleet '{fleetId}' must specify at least one of 'key', 'imo', or 'boundMmsi'.");
        }

        return new VesselProfile
        {
            Key = key,
            Imo = imo,
            BoundMmsi = dto.BoundMmsi,
            Name = dto.Name,
            CallSign = dto.CallSign,
            Length = ToLength(dto.LengthM, "lengthM", fleetId, vesselIndex),
            Beam = ToLength(dto.BeamM, "beamM", fleetId, vesselIndex),
            Draft = ToDepth(dto.DraftM, "draftM", fleetId, vesselIndex),
            Squat = ToDepth(dto.SquatM, "squatM", fleetId, vesselIndex),
            RequiredUkc = ToDepth(dto.RequiredUkcM, "requiredUkcM", fleetId, vesselIndex),
            AirDraft = ToLength(dto.AirDraftM, "airDraftM", fleetId, vesselIndex),
            RequiredAirGap = ToLength(dto.RequiredAirGapM, "requiredAirGapM", fleetId, vesselIndex),
            MaxWindSpeed = ToSpeed(dto.MaxWindSpeedMps, "maxWindSpeedMps", fleetId, vesselIndex),
            MaxWaveHeight = ToLength(dto.MaxWaveHeightM, "maxWaveHeightM", fleetId, vesselIndex),
            Notes = dto.Notes,
            Metadata = dto.Metadata is not null
                ? dto.Metadata
                : ReadOnlyDictionary<string, string>.Empty,
        };
    }

    private static Length? ToLength(double? value, string field, string fleetId, int vesselIndex)
    {
        if (value is null)
        {
            return null;
        }

        ValidateNonNegativeFinite(value.Value, field, fleetId, vesselIndex);
        return Length.FromMetres(value.Value);
    }

    private static Depth? ToDepth(double? value, string field, string fleetId, int vesselIndex)
    {
        if (value is null)
        {
            return null;
        }

        ValidateNonNegativeFinite(value.Value, field, fleetId, vesselIndex);
        return Depth.FromMetres(value.Value);
    }

    private static Speed? ToSpeed(double? value, string field, string fleetId, int vesselIndex)
    {
        if (value is null)
        {
            return null;
        }

        ValidateNonNegativeFinite(value.Value, field, fleetId, vesselIndex);
        return Speed.FromMetresPerSecond(value.Value);
    }

    private static void ValidateNonNegativeFinite(double value, string field, string fleetId, int vesselIndex)
    {
        if (!double.IsFinite(value) || value < 0.0)
        {
            throw new FormatException(
                $"Vessel at index {vesselIndex} in fleet '{fleetId}' has invalid '{field}' value '{value}'.");
        }
    }

    private sealed class ManifestDto
    {
        public int SchemaVersion { get; set; }

        public IReadOnlyList<FleetDto?>? Fleets { get; set; }
    }

    private sealed class FleetDto
    {
        public string? Id { get; set; }

        public string? Name { get; set; }

        public string? ShortLabel { get; set; }

        public string? ColourKey { get; set; }

        public bool? IsReadOnly { get; set; }

        public IReadOnlyList<VesselDto?>? Vessels { get; set; }
    }

    private sealed class VesselDto
    {
        public string? Key { get; set; }

        public int? Imo { get; set; }

        public uint? BoundMmsi { get; set; }

        public string? Name { get; set; }

        public string? CallSign { get; set; }

        public double? LengthM { get; set; }

        public double? BeamM { get; set; }

        public double? DraftM { get; set; }

        public double? SquatM { get; set; }

        public double? RequiredUkcM { get; set; }

        public double? AirDraftM { get; set; }

        public double? RequiredAirGapM { get; set; }

        public double? MaxWindSpeedMps { get; set; }

        public double? MaxWaveHeightM { get; set; }

        public string? Notes { get; set; }

        public Dictionary<string, string>? Metadata { get; set; }
    }

    [JsonSourceGenerationOptions(
        PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true)]
    [JsonSerializable(typeof(ManifestDto))]
    private sealed partial class FleetManifestJsonContext : JsonSerializerContext;
}
