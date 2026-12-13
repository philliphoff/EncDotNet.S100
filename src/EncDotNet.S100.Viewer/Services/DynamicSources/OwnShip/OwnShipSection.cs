using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using EncDotNet.S100.Datasets.Pipelines;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;

/// <summary>
/// Own ship picked on the chart (own-ship UX design P8): the vessel
/// distances and closest approaches are measured from, whether its position
/// is simulated, and its course, speed and size. Object information shows it
/// as the own-ship card in place of a vessel's.
/// </summary>
/// <param name="IsSimulated">Whether the position is simulated rather than from a position input.</param>
/// <param name="CourseOverGroundDegrees">Course over ground, degrees true.</param>
/// <param name="HeadingDegrees">Heading, degrees true.</param>
/// <param name="SpeedOverGroundKnots">Speed over ground, knots.</param>
/// <param name="LengthMetres">Length overall, metres.</param>
/// <param name="BeamMetres">Beam, metres.</param>
internal sealed record OwnShipSection(
    bool IsSimulated,
    double? CourseOverGroundDegrees,
    double? HeadingDegrees,
    double? SpeedOverGroundKnots,
    double? LengthMetres,
    double? BeamMetres) : PickSection
{
    /// <summary>The kind of an <see cref="OwnShipSection"/>.</summary>
    public const string KindName = "soundcharts.own-ship";

    /// <inheritdoc />
    [JsonIgnore]
    public override string Kind => KindName;

    /// <summary>The own-ship section of a vessel section describing own ship.</summary>
    /// <param name="vessel">Own ship's vessel section.</param>
    /// <param name="isSimulated">Whether the position is simulated.</param>
    public static OwnShipSection From(VesselSection vessel, bool isSimulated)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        return new OwnShipSection(
            isSimulated,
            vessel.CourseOverGroundDegrees,
            vessel.HeadingDegrees,
            vessel.SpeedOverGroundKnots,
            vessel.LengthMetres,
            vessel.BeamMetres);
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
            "SoundCharts' own ship: whether its position is simulated, its course and speed over ground, heading, length and beam. Distances and closest approaches are measured from it."));
    }

    /// <inheritdoc />
    public override IReadOnlyList<PickAttribute> ToRows()
    {
        var rows = new List<PickAttribute>
        {
            new() { Code = "simulated", Name = "Simulated", RawValue = IsSimulated ? "Yes" : "No" },
        };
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
