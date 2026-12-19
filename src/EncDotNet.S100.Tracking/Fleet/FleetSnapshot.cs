using System.Collections.ObjectModel;

namespace EncDotNet.S100.Tracking.Fleet;

/// <summary>
/// Point-in-time evaluation snapshot for a single <see cref="FleetDefinition"/>,
/// including per-vessel member states and aggregate presence counts.
/// </summary>
public sealed class FleetSnapshot
{
    private readonly IReadOnlyList<FleetMemberSnapshot> _members;

    /// <summary>Creates an immutable fleet snapshot.</summary>
    /// <param name="fleet">The evaluated fleet definition.</param>
    /// <param name="evaluatedAt">The UTC timestamp at which the fleet was evaluated.</param>
    /// <param name="members">The evaluated member snapshots in fleet order.</param>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="fleet"/>, <paramref name="members"/>, or any member is <see langword="null"/>.
    /// </exception>
    public FleetSnapshot(
        FleetDefinition fleet,
        DateTimeOffset evaluatedAt,
        IReadOnlyList<FleetMemberSnapshot> members)
    {
        ArgumentNullException.ThrowIfNull(fleet);
        ArgumentNullException.ThrowIfNull(members);

        Fleet = fleet;
        EvaluatedAt = evaluatedAt;

        var live = 0;
        var stale = 0;
        var silent = 0;
        var unheard = 0;

        if (members.Count == 0)
        {
            _members = ReadOnlyCollection<FleetMemberSnapshot>.Empty;
        }
        else
        {
            var copy = new FleetMemberSnapshot[members.Count];
            for (var i = 0; i < members.Count; i++)
            {
                var member = members[i];
                ArgumentNullException.ThrowIfNull(member, nameof(members));
                copy[i] = member;

                switch (member.Presence)
                {
                    case FleetVesselPresence.Live:
                        live++;
                        break;
                    case FleetVesselPresence.Stale:
                        stale++;
                        break;
                    case FleetVesselPresence.Silent:
                        silent++;
                        break;
                    case FleetVesselPresence.Unheard:
                        unheard++;
                        break;
                }
            }

            _members = Array.AsReadOnly(copy);
        }

        LiveCount = live;
        StaleCount = stale;
        SilentCount = silent;
        UnheardCount = unheard;
    }

    /// <summary>The evaluated fleet definition.</summary>
    public FleetDefinition Fleet { get; }

    /// <summary>UTC timestamp at which this snapshot was evaluated.</summary>
    public DateTimeOffset EvaluatedAt { get; }

    /// <summary>Evaluated snapshots for each vessel in <see cref="Fleet"/>.</summary>
    public IReadOnlyList<FleetMemberSnapshot> Members => _members;

    /// <summary>Number of vessels with <see cref="FleetVesselPresence.Live"/> presence.</summary>
    public int LiveCount { get; }

    /// <summary>Number of vessels with <see cref="FleetVesselPresence.Stale"/> presence.</summary>
    public int StaleCount { get; }

    /// <summary>Number of vessels with <see cref="FleetVesselPresence.Silent"/> presence.</summary>
    public int SilentCount { get; }

    /// <summary>Number of vessels with <see cref="FleetVesselPresence.Unheard"/> presence.</summary>
    public int UnheardCount { get; }
}
