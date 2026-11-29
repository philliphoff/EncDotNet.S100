using EncDotNet.S100.Renderers.Mapsui;

namespace EncDotNet.S100.Viewer.Services;

/// <summary>
/// The loaded time range the Timeline lays out: the range, the samples, the
/// coverage, the timed datasets, whether open-ended predictions give the view
/// time a meaning, and the app clock (split map step 3 §2.1, #1797).
/// </summary>
/// <remarks>
/// <para>
/// The range is the same for every map, because every map's session holds
/// every loaded dataset (step 2 hides, it doesn't unload), so it reads the
/// first attached session (the primary). When the primary is detached the
/// next session becomes primary.
/// </para>
/// <para>
/// The view time itself is per map and lives in <see cref="MapTimes"/>.
/// </para>
/// </remarks>
internal sealed class TimelineRange
{
    private readonly List<IMapDatasetSession> _sessions = [];
    private MapsuiMapTimeSnapshot _snapshot = MapsuiMapTimeSnapshot.Empty;
    private bool _openEnded;

    /// <summary>
    /// The app's clock (the test clock under <c>--mcp-test-hooks</c>), which
    /// the map session takes a storm's advisory age at (V28); set before
    /// <see cref="AttachTo"/>.
    /// </summary>
    public TimeProvider Clock { get; init; } = TimeProvider.System;

    /// <summary>The earliest sample across all registered datasets.</summary>
    public DateTime? MinTime => _snapshot.Minimum;

    /// <summary>The latest sample across all registered datasets.</summary>
    public DateTime? MaxTime => _snapshot.Maximum;

    /// <summary>
    /// Whether something with no end and no samples, such as tide predictions,
    /// gives the view time a meaning (tide predictions design D14): the
    /// Timeline and its HUD show, and the view time can be set, even with no
    /// timed dataset loaded. It never sets the loaded range.
    /// </summary>
    public bool HasOpenEndedTime => _openEnded;

    /// <summary>Whether there's a view time: a timed dataset is loaded, or <see cref="HasOpenEndedTime"/>.</summary>
    public bool HasViewTime => _snapshot.IsActive || _openEnded;

    /// <summary>
    /// Turns <see cref="HasOpenEndedTime"/> on or off and raises
    /// <see cref="RangeChanged"/>. <see cref="MapTimes"/> puts every map Live
    /// when this gives the view time a meaning with no timed dataset loaded.
    /// </summary>
    /// <param name="openEnded">On or off.</param>
    public void SetOpenEndedTime(bool openEnded)
    {
        if (_openEnded == openEnded)
            return;
        _openEnded = openEnded;
        RangeChanged?.Invoke();
    }

    /// <summary>True when at least one registered dataset has time samples.</summary>
    public bool IsActive => _snapshot.IsActive;

    /// <summary>All distinct registered samples in ascending order.</summary>
    public IReadOnlyList<DateTime> AllSamples => _snapshot.Samples;

    /// <summary>
    /// Merged, ascending intervals over which at least one registered dataset
    /// portrays data.
    /// </summary>
    public IReadOnlyList<CoverageSegment> CoverageSegments { get; private set; } = [];

    /// <summary>The registered datasets with time samples, and the span each covers.</summary>
    public IReadOnlyList<MapsuiMapTimedDataset> TimedDatasets => _snapshot.Datasets;

    /// <summary>Raised whenever the range, or <see cref="HasViewTime"/>, changes.</summary>
    public event Action? RangeChanged;

    private IMapDatasetSession? Primary => _sessions.Count == 0 ? null : _sessions[0];

    /// <summary>
    /// Attaches a map session. The first one attached is the primary, which
    /// the range reads; attaching one again does nothing.
    /// </summary>
    /// <param name="session">The session.</param>
    public void AttachTo(IMapDatasetSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (_sessions.Contains(session))
            return;

        session.Clock = Clock;
        _sessions.Add(session);
        if (_sessions.Count == 1)
            Follow(session);
    }

    /// <summary>
    /// Detaches a map session. Detaching the primary makes the next session
    /// primary, and the range reads it from then on.
    /// </summary>
    /// <param name="session">The session.</param>
    /// <returns><see langword="true"/> when the session was attached.</returns>
    public bool Detach(IMapDatasetSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        var index = _sessions.IndexOf(session);
        if (index < 0)
            return false;

        _sessions.RemoveAt(index);
        if (index == 0)
        {
            session.TimeRangeChanged -= OnTimeRangeChanged;
            if (Primary is { } next)
            {
                Follow(next);
            }
            else
            {
                UpdateSnapshot();
                RangeChanged?.Invoke();
            }
        }

        return true;
    }

    private void Follow(IMapDatasetSession session)
    {
        session.TimeRangeChanged += OnTimeRangeChanged;
        UpdateSnapshot();
        RangeChanged?.Invoke();
    }

    /// <summary>
    /// Sets the range without a session, for a host with no map: the
    /// snapshot's <see cref="MapsuiMapTimeSnapshot.Current"/> is ignored, the
    /// view time being <see cref="MapTimes"/>'.
    /// </summary>
    /// <param name="snapshot">The range.</param>
    /// <exception cref="InvalidOperationException">A session is attached.</exception>
    internal void ApplySnapshot(MapsuiMapTimeSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (_sessions.Count > 0)
            throw new InvalidOperationException(
                "An attached time range can only be updated by its map session.");

        _snapshot = snapshot;
        CoverageSegments = ToSegments(snapshot);
        RangeChanged?.Invoke();
    }

    private void OnTimeRangeChanged(object? sender, EventArgs e)
    {
        UpdateSnapshot();
        RangeChanged?.Invoke();
    }

    private void UpdateSnapshot()
    {
        _snapshot = Primary?.GetTimeSnapshot() ?? MapsuiMapTimeSnapshot.Empty;
        CoverageSegments = ToSegments(_snapshot);
    }

    private static CoverageSegment[] ToSegments(MapsuiMapTimeSnapshot snapshot) =>
        snapshot.CoverageSegments
            .Select(segment => new CoverageSegment(segment.Start, segment.End))
            .ToArray();
}

/// <summary>
/// A single contiguous time range over which the timeline has data.
/// </summary>
internal readonly record struct CoverageSegment(DateTime Start, DateTime End);
