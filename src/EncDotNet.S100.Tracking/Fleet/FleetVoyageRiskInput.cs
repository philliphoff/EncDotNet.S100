using System.Collections.ObjectModel;
using EncDotNet.S100.DataModel;

namespace EncDotNet.S100.Tracking.Fleet;

/// <summary>
/// Chart-neutral summary of voyage risk changes for a single vessel, allowing
/// navigation-layer evaluators (such as viewer or headless voyage risk services)
/// to feed new or worsened route findings into <see cref="FleetAlertMonitor"/>
/// without coupling <c>EncDotNet.S100.Tracking</c> to chart or navigation assemblies.
/// </summary>
public sealed class FleetVoyageRiskInput
{
    private readonly IReadOnlyList<string> _addedFindingKeys = ReadOnlyCollection<string>.Empty;
    private readonly IReadOnlyList<string> _worsenedFindingKeys = ReadOnlyCollection<string>.Empty;
    private readonly int _addedCount;
    private readonly int _worsenedCount;
    private readonly FleetAlertSeverity _worstSeverity = FleetAlertSeverity.Info;
    private readonly FleetAlertSeverity? _worstAddedSeverity;
    private readonly FleetAlertSeverity? _worstWorsenedSeverity;

    /// <summary>Durable key of the monitored vessel.</summary>
    public required VesselKey VesselKey { get; init; }

    /// <summary>UTC timestamp at which the voyage risk assessment was evaluated.</summary>
    public required DateTimeOffset EvaluatedAt { get; init; }

    /// <summary>Optional identifier of the route or voyage that was evaluated.</summary>
    public string? RouteId { get; init; }

    /// <summary>Optional human-readable name of the route or voyage.</summary>
    public string? RouteName { get; init; }

    /// <summary>
    /// Stable keys or identifiers of newly added risk findings. Used by
    /// <see cref="FleetAlertMonitor"/> to detect unseen findings and escalate
    /// previously acknowledged <see cref="FleetAlertKind.VoyageRiskAdded"/> alerts.
    /// </summary>
    /// <exception cref="ArgumentNullException">Thrown when set to <see langword="null"/> or contains a <see langword="null"/> element.</exception>
    public IReadOnlyList<string> AddedFindingKeys
    {
        get => _addedFindingKeys;
        init => _addedFindingKeys = CopyKeys(value, nameof(AddedFindingKeys));
    }

    /// <summary>
    /// Stable keys or identifiers of existing risk findings whose severity worsened.
    /// Used by <see cref="FleetAlertMonitor"/> to detect unseen worsened findings and
    /// escalate previously acknowledged <see cref="FleetAlertKind.VoyageRiskWorsened"/> alerts.
    /// </summary>
    /// <exception cref="ArgumentNullException">Thrown when set to <see langword="null"/> or contains a <see langword="null"/> element.</exception>
    public IReadOnlyList<string> WorsenedFindingKeys
    {
        get => _worsenedFindingKeys;
        init => _worsenedFindingKeys = CopyKeys(value, nameof(WorsenedFindingKeys));
    }

    /// <summary>
    /// Number of newly added risk findings. When omitted or smaller than
    /// <see cref="AddedFindingKeys"/> count, the count of <see cref="AddedFindingKeys"/> is used.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when negative.</exception>
    public int AddedCount
    {
        get => _addedCount;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value, nameof(value));
            _addedCount = value;
        }
    }

    /// <summary>
    /// Number of worsened risk findings. When omitted or smaller than
    /// <see cref="WorsenedFindingKeys"/> count, the count of <see cref="WorsenedFindingKeys"/> is used.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when negative.</exception>
    public int WorsenedCount
    {
        get => _worsenedCount;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value, nameof(value));
            _worsenedCount = value;
        }
    }

    /// <summary>
    /// Overall worst severity across the reported risk changes. Used as the
    /// fallback when <see cref="WorstAddedSeverity"/> or
    /// <see cref="WorstWorsenedSeverity"/> is not specified.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when set to an undefined severity value.</exception>
    public FleetAlertSeverity WorstSeverity
    {
        get => _worstSeverity;
        init
        {
            if (!Enum.IsDefined(value))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(value),
                    value,
                    $"'{value}' is not a valid {nameof(FleetAlertSeverity)}.");
            }

            _worstSeverity = value;
        }
    }

    /// <summary>
    /// Worst severity specifically among newly added findings, or
    /// <see langword="null"/> to fall back to <see cref="WorstSeverity"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when set to an undefined severity value.</exception>
    public FleetAlertSeverity? WorstAddedSeverity
    {
        get => _worstAddedSeverity;
        init
        {
            if (value is { } severity && !Enum.IsDefined(severity))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(value),
                    value,
                    $"'{value}' is not a valid {nameof(FleetAlertSeverity)}.");
            }

            _worstAddedSeverity = value;
        }
    }

    /// <summary>
    /// Worst severity specifically among worsened findings, or
    /// <see langword="null"/> to fall back to <see cref="WorstSeverity"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when set to an undefined severity value.</exception>
    public FleetAlertSeverity? WorstWorsenedSeverity
    {
        get => _worstWorsenedSeverity;
        init
        {
            if (value is { } severity && !Enum.IsDefined(severity))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(value),
                    value,
                    $"'{value}' is not a valid {nameof(FleetAlertSeverity)}.");
            }

            _worstWorsenedSeverity = value;
        }
    }

    /// <summary>Optional human-readable summary of the risk changes (for example from a voyage risk summary).</summary>
    public string? Summary { get; init; }

    /// <summary>Optional geographic position associated with the risk observation.</summary>
    public GeoPosition? Position { get; init; }

    private static IReadOnlyList<string> CopyKeys(IReadOnlyList<string> keys, string paramName)
    {
        ArgumentNullException.ThrowIfNull(keys, paramName);
        if (keys.Count == 0)
        {
            return ReadOnlyCollection<string>.Empty;
        }

        var copy = new string[keys.Count];
        for (var i = 0; i < keys.Count; i++)
        {
            var key = keys[i];
            ArgumentNullException.ThrowIfNull(key, paramName);
            copy[i] = key;
        }

        return Array.AsReadOnly(copy);
    }
}
