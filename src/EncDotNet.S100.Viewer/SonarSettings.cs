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

    /// <summary>Where pings come from: <c>Simulator</c> or <c>Network</c>.</summary>
    public string? Input { get; set; }

    /// <summary>The UDP port a network sonar sends to.</summary>
    public int? UdpPort { get; set; }

    /// <summary>What the swath shows: <c>Depth</c>, <c>Difference</c> or <c>Off</c>.</summary>
    public string? Swath { get; set; }

    /// <summary>The swath's opacity, from 0.1 to 1.</summary>
    public double? Opacity { get; set; }

    /// <summary>The age, in minutes, at which old soundings are faintest; 0 for no fade.</summary>
    public double? FadeMinutes { get; set; }

    /// <summary>How far the transducer is behind the bow.</summary>
    public double? TransducerAftOfBowMetres { get; set; }

    /// <summary>How far the transducer is to starboard of the centreline; negative to port.</summary>
    public double? TransducerStarboardMetres { get; set; }

    /// <summary>How deep the transducer is below the waterline.</summary>
    public double? TransducerDepthMetres { get; set; }

    /// <summary>Whether depths are reduced to the chart datum, rather than left below the waterline.</summary>
    public bool ReduceToChartDatum { get; set; }

    /// <summary>The vessel's draught.</summary>
    public double? DraughtMetres { get; set; }

    /// <summary>The required under-keel clearance.</summary>
    public double? RequiredUkcMetres { get; set; }
}
