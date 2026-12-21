namespace EncDotNet.S100.Addins.Sdk.Sonar;

/// <summary>
/// One ping of a forward-looking sonar or echo sounder. Distances are in
/// metres in the transducer's frame, which points to the bow and tilts with
/// the vessel unless the sonar compensates for motion. The host places the
/// ping with own ship's position and heading at <see cref="Timestamp"/>.
/// </summary>
/// <remarks>
/// The SDK checks values when the ping is reported: <see cref="MaxRangeMetres"/>
/// must be more than 0, <see cref="SectorWidthDegrees"/> more than 0 and at
/// most 360, every distance finite, and a return's confidence from 0 to 1.
/// Either every return gives its confidence or none does.
/// </remarks>
public sealed class SonarPing
{
    /// <summary>When the sonar measured it: the time of the sounding, not of its arrival.</summary>
    public required DateTimeOffset Timestamp { get; init; }

    /// <summary>The sonar's range setting, in metres.</summary>
    public required float MaxRangeMetres { get; init; }

    /// <summary>The width of the sector, in degrees.</summary>
    public required float SectorWidthDegrees { get; init; }

    /// <summary>The returns.</summary>
    public required IReadOnlyList<SonarReturn> Returns { get; init; }

    /// <summary>The motion at the time of the ping, when the sonar has its own sensor.</summary>
    public SonarMotion? Motion { get; init; }
}

/// <summary>One return of a ping, in the transducer's frame.</summary>
/// <param name="ForwardMetres">Ahead of the transducer.</param>
/// <param name="StarboardMetres">To starboard of the transducer; negative to port.</param>
/// <param name="DepthMetres">Below the transducer.</param>
public readonly record struct SonarReturn(float ForwardMetres, float StarboardMetres, float DepthMetres)
{
    /// <summary>The vertical uncertainty, in metres; <c>null</c> when it isn't known.</summary>
    public float? UncertaintyMetres { get; init; }

    /// <summary>The sonar's confidence, from 0 to 1; <c>null</c> when it doesn't give one.</summary>
    public float? Confidence { get; init; }

    /// <summary>Whether it's an object in the water rather than the seabed.</summary>
    public bool IsInWaterTarget { get; init; }
}

/// <summary>
/// The vessel's motion at the time of a ping. What's left out is taken from
/// own ship's motion sensor, if there is one.
/// </summary>
public sealed record SonarMotion
{
    /// <summary>The pitch, in degrees; positive bow up.</summary>
    public double? PitchDegrees { get; init; }

    /// <summary>The roll, in degrees; positive starboard down.</summary>
    public double? RollDegrees { get; init; }

    /// <summary>The heave, in metres; positive up, from the mean waterline.</summary>
    public double? HeaveMetres { get; init; }
}

/// <summary>What a sonar provider is doing, as the host shows it.</summary>
public enum SonarProviderState
{
    /// <summary>Connecting to the sonar.</summary>
    Connecting,

    /// <summary>Connected, whether or not it's pinging.</summary>
    Streaming,

    /// <summary>The sonar can't be reached or used; the message says why.</summary>
    Error,
}
