using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using EncDotNet.S100.Datasets.Pipelines;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;

/// <summary>
/// Own ship picked on the chart (own-ship UX design P8): the vessel
/// distances and closest approaches are measured from, whether its position
/// is simulated or from a live position input, and its course, speed, size,
/// and live fix provenance. Object information shows it as the own-ship card
/// in place of a vessel's.
/// </summary>
/// <param name="IsSimulated">Whether the position is simulated rather than from a position input.</param>
/// <param name="CourseOverGroundDegrees">Course over ground, degrees true.</param>
/// <param name="HeadingDegrees">Heading, degrees true.</param>
/// <param name="SpeedOverGroundKnots">Speed over ground, knots.</param>
/// <param name="LengthMetres">Length overall, metres.</param>
/// <param name="BeamMetres">Beam, metres.</param>
/// <param name="SourceName">Display name of the live position input, when not simulated.</param>
/// <param name="FixQuality">Reported fix quality name (e.g. Autonomous, Differential, RtkFixed, Network).</param>
/// <param name="HorizontalAccuracyMetres">Horizontal accuracy radius in metres, when reported.</param>
/// <param name="IsStale">Whether the live fix is currently stale or frozen on fix loss.</param>
/// <param name="FixReceivedAtUtc">Host UTC receipt time of the live fix, when known.</param>
/// <param name="SatellitesInUse">Number of satellites used in the fix, when reported.</param>
/// <param name="Hdop">Horizontal dilution of precision, when reported.</param>
internal sealed record OwnShipSection(
    bool IsSimulated,
    double? CourseOverGroundDegrees,
    double? HeadingDegrees,
    double? SpeedOverGroundKnots,
    double? LengthMetres,
    double? BeamMetres,
    string? SourceName = null,
    string? FixQuality = null,
    double? HorizontalAccuracyMetres = null,
    bool IsStale = false,
    DateTimeOffset? FixReceivedAtUtc = null,
    int? SatellitesInUse = null,
    double? Hdop = null) : PickSection
{
    /// <summary>The kind of an <see cref="OwnShipSection"/>.</summary>
    public const string KindName = "soundcharts.own-ship";

    /// <inheritdoc />
    [JsonIgnore]
    public override string Kind => KindName;

    /// <summary>The own-ship section of a vessel section describing own ship.</summary>
    /// <param name="vessel">Own ship's vessel section.</param>
    /// <param name="isSimulated">Whether the position is simulated.</param>
    /// <param name="sourceName">Live source display name, or <see langword="null"/>.</param>
    /// <param name="fixQuality">Reported fix quality name, or <see langword="null"/>.</param>
    /// <param name="horizontalAccuracyMetres">Horizontal accuracy in metres, or <see langword="null"/>.</param>
    /// <param name="isStale">Whether the live fix is stale.</param>
    /// <param name="fixReceivedAtUtc">Host receipt timestamp of the live fix, or <see langword="null"/>.</param>
    /// <param name="satellitesInUse">Satellites in use, or <see langword="null"/>.</param>
    /// <param name="hdop">Horizontal dilution of precision, or <see langword="null"/>.</param>
    public static OwnShipSection From(
        VesselSection vessel,
        bool isSimulated,
        string? sourceName = null,
        string? fixQuality = null,
        double? horizontalAccuracyMetres = null,
        bool isStale = false,
        DateTimeOffset? fixReceivedAtUtc = null,
        int? satellitesInUse = null,
        double? hdop = null)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        return new OwnShipSection(
            isSimulated,
            vessel.CourseOverGroundDegrees,
            vessel.HeadingDegrees,
            vessel.SpeedOverGroundKnots,
            vessel.LengthMetres,
            vessel.BeamMetres,
            sourceName,
            fixQuality,
            horizontalAccuracyMetres,
            isStale,
            fixReceivedAtUtc,
            satellitesInUse,
            hdop);
    }

    /// <summary>Registers the kind with <paramref name="registry"/>, once, so MCP serializes it.</summary>
    /// <param name="registry">The pick section kinds.</param>
    public static void Register(PickSectionKindRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        if (registry.Find(KindName) is not null)
            return;
        registry.Register(new PickSectionKind(
            KindName,
            OwnShipSectionJsonContext.Default.OwnShipSection,
            "SoundCharts' own ship: whether its position is simulated, its live source provenance and fix accuracy, course and speed over ground, heading, length and beam. Distances and closest approaches are measured from it."));
    }

    /// <inheritdoc />
    public override IReadOnlyList<PickAttribute> ToRows()
    {
        var rows = new List<PickAttribute>
        {
            new() { Code = "simulated", Name = "Simulated", RawValue = IsSimulated ? "Yes" : "No" },
        };
        if (!IsSimulated)
        {
            if (!string.IsNullOrWhiteSpace(SourceName))
                rows.Add(new() { Code = "source", Name = "Source", RawValue = SourceName });
            if (!string.IsNullOrWhiteSpace(FixQuality))
                rows.Add(new() { Code = "fixQuality", Name = "Fix quality", RawValue = FixQuality });
            Add("horizontalAccuracy", "Accuracy", HorizontalAccuracyMetres, "±{0:0.#} m");
            if (SatellitesInUse is { } sats)
                rows.Add(new() { Code = "satellitesInUse", Name = "Satellites", RawValue = sats.ToString(CultureInfo.InvariantCulture) });
            Add("hdop", "HDOP", Hdop, "{0:0.#}");
            if (IsStale)
                rows.Add(new() { Code = "stale", Name = "Fix status", RawValue = "Stale" });
        }
        Add("courseOverGround", "Course over ground", CourseOverGroundDegrees, "{0:0.#}°");
        Add("heading", "Heading", HeadingDegrees, "{0:0.#}°");
        Add("speedOverGround", "Speed over ground", SpeedOverGroundKnots, "{0:0.#} kn");
        Add("length", "Length", LengthMetres, "{0:0.#} m");
        Add("beam", "Beam", BeamMetres, "{0:0.#} m");
        return rows;

        void Add(string code, string name, double? value, string format)
        {
            if (value is { } v)
                rows.Add(new PickAttribute { Code = code, Name = name, RawValue = string.Format(CultureInfo.InvariantCulture, format, v) });
        }
    }
}

/// <summary>Source-generated JSON metadata for <see cref="OwnShipSection"/>.</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(OwnShipSection))]
internal sealed partial class OwnShipSectionJsonContext : JsonSerializerContext;
