namespace EncDotNet.S100.Addins.Sdk.Ais;

/// <summary>
/// Which targets the host wants: the areas and MMSIs it last sent. The SDK
/// replaces a session's filter when the host sends <c>UpdateArea</c> or
/// <c>UpdateMmsis</c>.
/// </summary>
public sealed class AisFilter
{
    private readonly HashSet<uint>? _mmsis;

    /// <summary>Creates a filter.</summary>
    /// <param name="areas">The areas; empty for everywhere.</param>
    /// <param name="mmsis">The MMSIs; empty for every target.</param>
    public AisFilter(IEnumerable<AisArea> areas, IEnumerable<uint> mmsis)
    {
        ArgumentNullException.ThrowIfNull(areas);
        ArgumentNullException.ThrowIfNull(mmsis);
        Areas = [.. areas];
        var set = new HashSet<uint>(mmsis);
        _mmsis = set.Count == 0 ? null : set;
        Mmsis = _mmsis is null ? [] : [.. _mmsis.Order()];
    }

    /// <summary>A filter that accepts every target everywhere.</summary>
    public static AisFilter Everything { get; } = new([], []);

    /// <summary>The areas targets must be in; empty for everywhere.</summary>
    public IReadOnlyList<AisArea> Areas { get; }

    /// <summary>The MMSIs of the targets wanted, in order; empty for every target.</summary>
    public IReadOnlyList<uint> Mmsis { get; }

    /// <summary>Whether a target is wanted, wherever it is.</summary>
    /// <param name="mmsi">The target's MMSI.</param>
    /// <returns><c>true</c> when it is.</returns>
    public bool Accepts(uint mmsi) => _mmsis is null || _mmsis.Contains(mmsi);

    /// <summary>Whether a target at a position is wanted.</summary>
    /// <param name="mmsi">The target's MMSI.</param>
    /// <param name="latitude">The latitude, in degrees.</param>
    /// <param name="longitude">The longitude, in degrees.</param>
    /// <returns><c>true</c> when it is.</returns>
    public bool Accepts(uint mmsi, double latitude, double longitude) =>
        Accepts(mmsi) && IsInAreas(latitude, longitude);

    /// <summary>Whether a position is in any of the areas, or there are no areas.</summary>
    /// <param name="latitude">The latitude, in degrees.</param>
    /// <param name="longitude">The longitude, in degrees.</param>
    /// <returns><c>true</c> when it is.</returns>
    public bool IsInAreas(double latitude, double longitude)
    {
        if (Areas.Count == 0)
        {
            return true;
        }

        foreach (var area in Areas)
        {
            if (area.Contains(latitude, longitude))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether a report is wanted. A position must pass the MMSIs and areas;
    /// static data and a lost target only the MMSIs.
    /// </summary>
    /// <param name="report">The report.</param>
    /// <returns><c>true</c> when it is.</returns>
    public bool Accepts(AisReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        return report is AisPositionReport position
            ? Accepts(position.Mmsi, position.Latitude, position.Longitude)
            : Accepts(report.Mmsi);
    }
}
