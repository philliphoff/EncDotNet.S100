using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Addins.Host.HostServices;

/// <summary>
/// Own ship as a host knows it, read by <see cref="IHostOwnShipSource"/> for
/// <see cref="Protocol.AddinHostServices.OwnShipV1"/>.
/// </summary>
public sealed record HostOwnShip
{
    /// <summary>Own ship with no fix and no dimensions.</summary>
    public static HostOwnShip None { get; } = new();

    /// <summary>The latest fix, or <see langword="null"/> when there is none yet.</summary>
    public HostOwnShipFix? Fix { get; init; }

    /// <summary>The vessel's dimensions, or <see langword="null"/> when they aren't known.</summary>
    public HostOwnShipVessel? Vessel { get; init; }
}

/// <summary>One own-ship fix and where it came from.</summary>
public sealed record HostOwnShipFix
{
    /// <summary>When the fix was taken.</summary>
    public required DateTimeOffset Timestamp { get; init; }

    /// <summary>WGS 84 latitude, in degrees.</summary>
    public required double Latitude { get; init; }

    /// <summary>WGS 84 longitude, in degrees.</summary>
    public required double Longitude { get; init; }

    /// <summary>Course over ground, true.</summary>
    public Angle? CourseOverGround { get; init; }

    /// <summary>Speed over ground.</summary>
    public Speed? SpeedOverGround { get; init; }

    /// <summary>Heading, true.</summary>
    public Angle? Heading { get; init; }

    /// <summary>Rate of turn, in degrees a minute; positive to starboard.</summary>
    public double? RateOfTurnDegreesPerMinute { get; init; }

    /// <summary>Horizontal accuracy.</summary>
    public Length? HorizontalAccuracy { get; init; }

    /// <summary>
    /// Whether the fix is real and current, made up (by the host's simulator or
    /// a simulated input) or played back from a recording.
    /// </summary>
    public required DynamicSourceKind Kind { get; init; }

    /// <summary>Whether the input stopped sending and the fix is old.</summary>
    public bool IsStale { get; init; }

    /// <summary>The identifier of the input the fix came from, when the host has one.</summary>
    public string? SourceId { get; init; }

    /// <summary>The name of the input the fix came from, as the user sees it.</summary>
    public string? SourceName { get; init; }

    /// <summary>
    /// The add-in the fix came from, when the input is an add-in. The host
    /// never gives an add-in its own fixes back.
    /// </summary>
    public string? SourceAddinId { get; init; }
}

/// <summary>Own ship's dimensions.</summary>
public sealed record HostOwnShipVessel
{
    /// <summary>Length overall.</summary>
    public Length? Length { get; init; }

    /// <summary>Beam.</summary>
    public Length? Beam { get; init; }

    /// <summary>How far aft of the bow the position reference (the antenna) is.</summary>
    public Length? BowOffset { get; init; }

    /// <summary>How far from the port side the position reference (the antenna) is.</summary>
    public Length? PortOffset { get; init; }

    /// <summary>Draught.</summary>
    public Length? Draught { get; init; }

    /// <summary>Air draft.</summary>
    public Length? AirDraft { get; init; }
}

/// <summary>
/// Own ship as the host knows it, for <see cref="AddinHostServiceDefinition.OwnShip"/>.
/// </summary>
public interface IHostOwnShipSource
{
    /// <summary>Own ship now. Called on any thread.</summary>
    /// <returns>Own ship; <see cref="HostOwnShip.None"/> when the host knows nothing of it.</returns>
    HostOwnShip Read();

    /// <summary>Raised, on any thread, after own ship changes: a new fix, or new dimensions.</summary>
    event EventHandler? Changed;
}
