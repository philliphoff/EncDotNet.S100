using System.Collections.ObjectModel;

namespace EncDotNet.S100.Tracking.Fleet;

/// <summary>
/// Named collection of managed <see cref="VesselProfile"/> entries monitored
/// together as a fleet.
/// </summary>
public sealed class FleetDefinition
{
    private readonly string _id = string.Empty;
    private readonly string _name = string.Empty;
    private IReadOnlyList<VesselProfile> _vessels = ReadOnlyCollection<VesselProfile>.Empty;

    /// <summary>Stable unique identifier for this fleet.</summary>
    /// <exception cref="ArgumentException">Thrown when null, empty, or whitespace.</exception>
    public required string Id
    {
        get => _id;
        init
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(value);
            _id = value;
        }
    }

    /// <summary>Display name of the fleet.</summary>
    /// <exception cref="ArgumentException">Thrown when null, empty, or whitespace.</exception>
    public required string Name
    {
        get => _name;
        init
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(value);
            _name = value;
        }
    }

    /// <summary>Optional short label or abbreviation for compact UI badges.</summary>
    public string? ShortLabel { get; init; }

    /// <summary>Optional logical colour key used by presentation layers to style fleet markers.</summary>
    public string? ColourKey { get; init; }

    /// <summary>Whether the fleet definition is externally managed and should be treated as read-only.</summary>
    public bool IsReadOnly { get; init; }

    /// <summary>Managed vessels belonging to this fleet.</summary>
    /// <exception cref="ArgumentNullException">Thrown when the list or any element is <see langword="null"/>.</exception>
    public IReadOnlyList<VesselProfile> Vessels
    {
        get => _vessels;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            if (value.Count == 0)
            {
                _vessels = ReadOnlyCollection<VesselProfile>.Empty;
                return;
            }

            var copy = new VesselProfile[value.Count];
            for (var i = 0; i < value.Count; i++)
            {
                var vessel = value[i];
                ArgumentNullException.ThrowIfNull(vessel, nameof(value));
                copy[i] = vessel;
            }

            _vessels = Array.AsReadOnly(copy);
        }
    }
}
