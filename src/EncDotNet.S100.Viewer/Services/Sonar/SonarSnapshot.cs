using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.Navigation;

namespace EncDotNet.S100.Viewer.Services.Sonar;

/// <summary>Whether the sonar is working, and if not, why.</summary>
internal enum SonarStatus
{
    /// <summary>Switched off.</summary>
    Off,

    /// <summary>Own ship is off, so there's no position to sound from.</summary>
    OwnShipOff,

    /// <summary>There's no current position and heading.</summary>
    NoPosition,

    /// <summary>The network input is open but no usable ping has arrived lately.</summary>
    WaitingForPings,

    /// <summary>The network input can't be opened.</summary>
    InputFailed,

    /// <summary>The simulator has no charted depth to sound here.</summary>
    NoCharts,

    /// <summary>The last look went wrong; the next one tries again.</summary>
    Failed,

    /// <summary>Pings are arriving.</summary>
    Running,
}

/// <summary>What the sonar holds at one moment; replaced, never changed.</summary>
internal sealed record SonarSnapshot(SonarConfiguration Configuration, SonarStatus Status)
{
    /// <summary>The sonar switched off.</summary>
    public static SonarSnapshot Off { get; } = new(SonarConfiguration.Default, SonarStatus.Off);

    /// <summary>Whether the sonar is switched on, working or not.</summary>
    public bool IsOn => Status != SonarStatus.Off;

    /// <summary>Whether pings come from the simulator, not a sonar.</summary>
    public bool IsSimulated => Configuration.Input == SonarInput.Simulator;

    /// <summary>The look-ahead's result, or <see langword="null"/> while the sonar isn't working.</summary>
    public LookAheadReport? Report { get; init; }

    /// <summary>What depths are measured from.</summary>
    public DynamicCoverageVerticalReferenceKind VerticalReference { get; init; }

    /// <summary>The S-100 code of the datum depths are reduced to, or <see langword="null"/>.</summary>
    public int? VerticalDatum { get; init; }

    /// <summary>When the last ping in the swath was taken, or <see langword="null"/> for none.</summary>
    public DateTimeOffset? LastPing { get; init; }

    /// <summary>The water level used to reduce the last ping to a datum, and why if it doesn't apply; <see langword="null"/> when depths aren't reduced.</summary>
    public WaterLevelAtPoint? WaterLevel { get; init; }

    /// <summary>The sector the sonar sees, and targets in the water, for the map.</summary>
    public IReadOnlyList<DynamicFeature> Features { get; init; } = [];

    /// <summary>Why the network input failed, or <see langword="null"/>.</summary>
    public string? InputError { get; init; }

    /// <summary>How many simulated shoals there are.</summary>
    public int SimulatedShoals { get; init; }
}

/// <summary>What Object information reads the live sonar through.</summary>
internal interface ISonarDepths
{
    /// <summary>Whether the depths are made up by the simulator.</summary>
    bool IsSimulated { get; }

    /// <summary>The live depth at a place beside the chart's, by the rules the look-ahead uses.</summary>
    /// <param name="position">The place.</param>
    /// <returns>The reading, or <see langword="null"/> where the sonar has seen nothing.</returns>
    LiveDepthReading? ReadAt(DataModel.GeoPosition position);

    /// <summary>Raised after each ping or change, on any thread.</summary>
    event EventHandler? Changed;
}
