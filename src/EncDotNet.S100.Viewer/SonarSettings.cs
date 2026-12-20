using System.Text.Json.Serialization;

namespace EncDotNet.S100.Viewer;

/// <summary>
/// The forward-looking sonar's saved settings
/// (<see cref="ViewerSettings.Sonar"/>); read and change them through
/// <c>SonarState</c>, which replaces values that are out of range. Lengths are
/// in metres.
/// </summary>
public sealed class SonarSettings
{
    /// <summary>Whether the sonar runs.</summary>
    public bool IsOn { get; set; }

    /// <summary>The sonar inputs, or <see langword="null"/> in settings saved before there was a list.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<SonarInputSettings>? Inputs { get; set; }

    /// <summary>What the swath shows: <c>Depth</c>, <c>Difference</c> or <c>Off</c>.</summary>
    public string? Swath { get; set; }

    /// <summary>The swath's opacity, from 0.1 to 1.</summary>
    public double? Opacity { get; set; }

    /// <summary>The age, in minutes, at which old soundings are faintest; 0 for no fade.</summary>
    public double? FadeMinutes { get; set; }

    /// <summary>Whether depths are reduced to the chart datum, rather than left below the waterline.</summary>
    public bool ReduceToChartDatum { get; set; }

    /// <summary>The vessel's draught.</summary>
    public double? DraughtMetres { get; set; }

    /// <summary>The required under-keel clearance.</summary>
    public double? RequiredUkcMetres { get; set; }

    /// <summary>Before <see cref="Inputs"/>: where pings came from, <c>Simulator</c> or <c>Network</c>. Only read.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Input { get; set; }

    /// <summary>Before <see cref="Inputs"/>: the UDP port a network sonar sent to. Only read.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? UdpPort { get; set; }

    /// <summary>Before <see cref="Inputs"/>: how far the transducer was behind the bow. Only read.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? TransducerAftOfBowMetres { get; set; }

    /// <summary>Before <see cref="Inputs"/>: how far the transducer was to starboard of the centreline. Only read.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? TransducerStarboardMetres { get; set; }

    /// <summary>Before <see cref="Inputs"/>: how deep the transducer was below the waterline. Only read.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? TransducerDepthMetres { get; set; }
}

/// <summary>One sonar input saved in <see cref="SonarSettings.Inputs"/>.</summary>
public sealed class SonarInputSettings
{
    /// <summary>The input's id, which stays the same when it's renamed.</summary>
    public string? Id { get; set; }

    /// <summary>Where its pings come from: <c>Simulator</c>, <c>PingFrames</c>, <c>Nmea</c>, <c>Recording</c>, <c>Addin</c> or <c>Remote</c>.</summary>
    public string? Kind { get; set; }

    /// <summary>The user's name for it, or <see langword="null"/> for the default.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; set; }

    /// <summary>Its address, a recording's file, or an add-in's id.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Address { get; set; }

    /// <summary>An add-in's or endpoint's options; a secret is a reference to the secret store.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string>? Options { get; set; }

    /// <summary>Whether an add-in or endpoint has said that its pings are made up.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsSimulated { get; set; }

    /// <summary>Whether it's used while the sonar is on.</summary>
    public bool IsOn { get; set; }

    /// <summary>How far the transducer is behind the bow.</summary>
    public double? TransducerAftOfBowMetres { get; set; }

    /// <summary>How far the transducer is to starboard of the centreline; negative to port.</summary>
    public double? TransducerStarboardMetres { get; set; }

    /// <summary>How deep the transducer is below the waterline.</summary>
    public double? TransducerDepthMetres { get; set; }

    /// <summary>Seconds added to the time of each ping.</summary>
    public double? ClockCorrectionSeconds { get; set; }
}
