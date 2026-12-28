using EncDotNet.S100.Datasets.Pipelines.Navigation;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Tracking.Fleet;
using EncDotNet.S100.Tracking.Voyage;
using EncDotNet.S100.Viewer.Routing;
using EncDotNet.S100.Viewer.Services.PassageCheck;

namespace EncDotNet.S100.Viewer.Services.Voyages;

/// <summary>What the last check of a fleet vessel's remaining passage found.</summary>
/// <param name="Delta">The report, and what's new since the findings were last reviewed.</param>
/// <param name="EvaluatedAt">When it was checked.</param>
internal sealed record VoyageRisk(VoyageRiskDelta Delta, DateTimeOffset EvaluatedAt);

/// <summary>
/// Checks what lies ahead of each fleet vessel on its assigned route (#2152):
/// areas, S-124 warnings, under keel clearance and weather, from where the
/// vessel is and at the times it will get there.
/// </summary>
/// <remarks>
/// A vessel is checked when its voyage is first followed, then every
/// <see cref="Cadence"/>, and sooner when the loaded data or the settings the
/// checks read change, its route or profile is edited, or its arrival moves by
/// <see cref="ScheduleSlip"/>; never more often than <see cref="MinimumGap"/>.
/// The voyages' own update drives it, so a burst of changes is one check. The
/// checks run one after another on the thread pool; everything else is on the
/// UI thread. A vessel that has gone silent keeps its last result, and one
/// that has arrived has none.
/// </remarks>
internal sealed class VoyageRiskService : IDisposable
{
    /// <summary>How often a voyage is checked when nothing else calls for it.</summary>
    public static readonly TimeSpan Cadence = TimeSpan.FromMinutes(10);

    /// <summary>The shortest time between two checks of one voyage.</summary>
    public static readonly TimeSpan MinimumGap = TimeSpan.FromSeconds(30);

    /// <summary>How far the estimated arrival moves before the voyage is checked again.</summary>
    public static readonly TimeSpan ScheduleSlip = TimeSpan.FromMinutes(15);

    /// <summary>
    /// How long after a voyage is first checked its findings count as already
    /// there, not new: the data open at launch loads after the routes do.
    /// Reviewing the findings ends it.
    /// </summary>
    public static readonly TimeSpan Settling = TimeSpan.FromMinutes(2);

    private readonly VoyageBindingService _voyages;
    private readonly PassageCheckService _check;
    private readonly RouteFindingsService _findings;
    private readonly TimeProvider _time;
    private readonly Action<Action> _post;
    private readonly Dictionary<VesselKey, Watch> _watches = [];
    private readonly CancellationTokenSource _stopping = new();
    private Task _running = Task.CompletedTask;
    private bool _isRunning;
    private bool _disposed;
    private (RouteCheckSources Sources, VoyageRiskEvaluator Evaluator)? _evaluator;

    /// <summary>Starts checking the voyages.</summary>
    /// <param name="voyages">The fleet vessels' voyages.</param>
    /// <param name="check">Check route, whose data and settings the checks read.</param>
    /// <param name="findings">The Findings list that <see cref="Review"/> opens.</param>
    /// <param name="time">The clock.</param>
    /// <param name="post">Runs an action on the UI thread.</param>
    public VoyageRiskService(
        VoyageBindingService voyages,
        PassageCheckService check,
        RouteFindingsService findings,
        TimeProvider time,
        Action<Action> post)
    {
        ArgumentNullException.ThrowIfNull(voyages);
        ArgumentNullException.ThrowIfNull(check);
        ArgumentNullException.ThrowIfNull(findings);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(post);
        _voyages = voyages;
        _check = check;
        _findings = findings;
        _time = time;
        _post = post;
        _voyages.Changed += OnVoyagesChanged;
        _check.DataChanged += OnDataChanged;
    }

    /// <summary>Raised on the UI thread when a vessel's result changed.</summary>
    public event EventHandler? Changed;

    /// <summary>For tests: awaited on the thread pool before each round of checks.</summary>
    internal Func<CancellationToken, Task>? HoldHook { get; set; }

    /// <summary>For tests: how many checks have finished.</summary>
    internal int Evaluations { get; private set; }

    /// <summary>What was last found ahead of a vessel, or <see langword="null"/> when its passage hasn't been checked or has ended.</summary>
    /// <param name="vessel">The vessel.</param>
    public VoyageRisk? RiskOf(VesselKey vessel) => _watches.TryGetValue(vessel, out var watch) ? watch.Risk : null;

    /// <summary>Why a vessel's last check failed, or <see langword="null"/>.</summary>
    /// <param name="vessel">The vessel.</param>
    public string? ErrorOf(VesselKey vessel) => _watches.TryGetValue(vessel, out var watch) ? watch.Error : null;

    /// <summary>What was last found, in a line for the vessel's row and card.</summary>
    /// <param name="vessel">The vessel.</param>
    public VoyageRiskSummary? SummaryOf(VesselKey vessel) =>
        ErrorOf(vessel) is not null ? VoyageRiskSummary.Failed
        : RiskOf(vessel) is { } risk ? VoyageRiskSummary.Of(risk.Delta, _findings.RenderOne)
        : null;

    /// <summary>
    /// Opens the Findings list for what the vessel has left of its route, from
    /// where it is now. Its findings so far no longer count as new.
    /// </summary>
    /// <param name="vessel">The vessel.</param>
    /// <returns><c>false</c> when the vessel has no passage to check.</returns>
    public bool Review(VesselKey vessel)
    {
        if (_voyages.RouteOf(vessel) is not { } route || RemainingOf(vessel, route) is not { } remaining
            || !_check.CheckRemaining(route, remaining))
            return false;

        _findings.OpenList();
        if (_watches.TryGetValue(vessel, out var watch) && watch.Risk is { } risk)
        {
            watch.Reviewed = risk.Delta.CurrentReport;
            watch.IsSettled = true;
            watch.Risk = risk with { Delta = VoyageRiskDelta.Diff(watch.Reviewed, watch.Reviewed) };
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return true;
    }

    /// <summary>For tests: completes when no check is running.</summary>
    internal Task WhenIdle() => _running;

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _voyages.Changed -= OnVoyagesChanged;
        _check.DataChanged -= OnDataChanged;
        _stopping.Cancel();
    }

    private void OnDataChanged(object? sender, EventArgs e)
    {
        foreach (var watch in _watches.Values)
            watch.IsOutOfDate = true;
    }

    private void OnVoyagesChanged(object? sender, EventArgs e)
    {
        if (_disposed)
            return;

        var now = _time.GetUtcNow();
        var dropped = false;
        foreach (var (vessel, watch) in _watches.ToArray())
        {
            if (!ReferenceEquals(_voyages.RouteOf(vessel), watch.Route)
                || _voyages.AssessmentOf(vessel) is { Status: VoyageStatus.Arrived })
                dropped |= _watches.Remove(vessel);
        }

        if (dropped)
            Changed?.Invoke(this, EventArgs.Empty);
        if (_isRunning)
            return;

        var due = new List<Job>();
        foreach (var binding in _voyages.Bindings)
        {
            var vessel = binding.Vessel;
            if (_voyages.RouteOf(vessel) is not { } route
                || _voyages.AssessmentOf(vessel) is not { Status: not (VoyageStatus.Arrived or VoyageStatus.SignalLost) } assessment
                || RemainingOf(vessel, route) is not { } remaining)
                continue;

            var profile = _voyages.Fleets.FindProfile(vessel);
            var whole = _check.InputFor(route, remaining: null);
            if (whole is null)
                continue;
            if (!_watches.TryGetValue(vessel, out var watch))
                _watches[vessel] = watch = new Watch(route, now);
            else if (!IsDue(watch, assessment, whole, profile, now))
                continue;

            if (_check.InputFor(route, remaining) is not { } input)
                continue;
            watch.IsOutOfDate = false;
            watch.CheckedAt = now;
            watch.Arrival = assessment.EstimatedArrival;
            watch.Whole = whole;
            watch.Profile = profile;
            due.Add(new Job(vessel, watch, input, !watch.IsSettled && now - watch.Since < Settling ? null : watch.Reviewed));
        }

        if (due.Count == 0)
            return;
        _isRunning = true;
        _running = Task.Run(() => RunAsync(due, now, _stopping.Token));
    }

    private static bool IsDue(Watch watch, VoyageAssessment assessment, PassageCheckService.CheckInput whole, VesselProfile? profile, DateTimeOffset now)
    {
        var since = now - watch.CheckedAt;
        if (since < MinimumGap)
            return false;
        return watch.IsOutOfDate
            || since >= Cadence
            || !ReferenceEquals(profile, watch.Profile)
            || watch.Whole is not { } last || !last.SameLegs(whole) || last.VesselLimits != whole.VesselLimits
            || last.AirDraft != whole.AirDraft || last.RequiredAirGap != whole.RequiredAirGap
            || (watch.Arrival is null) != (assessment.EstimatedArrival is null)
            || (assessment.EstimatedArrival - watch.Arrival) is { } slip && slip.Duration() >= ScheduleSlip;
    }

    /// <summary>What the vessel has left of its route now; all of it when it hasn't started.</summary>
    private RemainingPassage? RemainingOf(VesselKey vessel, Route route)
    {
        if (route.Legs.Count == 0 || _voyages.AssessmentOf(vessel) is not { } assessment || assessment.Status == VoyageStatus.Arrived)
            return null;

        var now = _time.GetUtcNow();
        var profile = _voyages.Fleets.FindProfile(vessel);
        var name = profile is null ? vessel.Value : VoyageBindingService.NameOf(profile);
        var limits = profile is null ? null : FleetPassages.LimitsOf(profile);
        if (assessment.Status == VoyageStatus.BeforeStart)
        {
            var departure = route.Passage.Departure is { } planned && planned > now ? planned : now;
            return new RemainingPassage(route.Id, route.Legs.Count, name, 0, route.Waypoints[0].Position, departure, null, limits);
        }

        return _voyages.FixOf(vessel) is { } fix && assessment.NearestLegIndex < route.Legs.Count
            ? new RemainingPassage(route.Id, route.Legs.Count, name, assessment.NearestLegIndex, fix.Position, now, fix.SpeedOverGround, limits)
            : null;
    }

    private async Task RunAsync(IReadOnlyList<Job> due, DateTimeOffset now, CancellationToken token)
    {
        try
        {
            if (HoldHook is { } hold)
                await hold(token).ConfigureAwait(false);

            // The charts ahead of every vessel first, wherever the maps are, so
            // the round checks them all against one set of data.
            var inputs = new List<PassageCheckService.CheckInput>(due.Count);
            foreach (var job in due)
                inputs.Add(await _check.ReadRouteAsync(job.Input, token).ConfigureAwait(false));

            // Reading them put the vessels out of date. What changed until here
            // is in the data taken next, so it isn't a reason to check again.
            _post(() =>
            {
                foreach (var job in due)
                    job.Watch.IsOutOfDate = false;
            });
            var sources = _check.CurrentSources();
            foreach (var (job, input) in due.Zip(inputs))
            {
                token.ThrowIfCancellationRequested();
                VoyageRiskDelta? delta = null;
                string? error = null;
                try
                {
                    delta = EvaluatorFor(sources).Evaluate(input.Plan, input.Settings, job.Reviewed, token);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    error = ex.Message;
                }

                _post(() => Publish(job, delta, error, now));
            }
        }
        catch (OperationCanceledException)
        {
            // The app is closing.
        }
        finally
        {
            _post(() => _isRunning = false);
        }
    }

    // One evaluator per set of loaded data, so its checks keep what they worked
    // out. Only the one running round uses it.
    private VoyageRiskEvaluator EvaluatorFor(RouteCheckSources sources)
    {
        if (_evaluator is { } current && ReferenceEquals(current.Sources, sources))
            return current.Evaluator;
        var evaluator = new VoyageRiskEvaluator(sources);
        _evaluator = (sources, evaluator);
        return evaluator;
    }

    private void Publish(Job job, VoyageRiskDelta? delta, string? error, DateTimeOffset now)
    {
        // The vessel may have been given another route, or arrived, meanwhile.
        if (_disposed || !_watches.TryGetValue(job.Vessel, out var watch) || !ReferenceEquals(watch, job.Watch))
            return;
        Evaluations++;
        watch.Error = error;
        if (delta is not null)
        {
            // With nothing to compare with, what's there now is the start.
            // Reviewed meanwhile, the newer review counts.
            if (job.Reviewed is null && !watch.IsSettled)
                watch.Reviewed = delta.CurrentReport;
            if (!ReferenceEquals(watch.Reviewed, job.Reviewed))
                delta = VoyageRiskDelta.Diff(delta.CurrentReport, watch.Reviewed);
            watch.Risk = new VoyageRisk(delta, now);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private sealed record Job(VesselKey Vessel, Watch Watch, PassageCheckService.CheckInput Input, RouteCheckReport? Reviewed);

    private sealed class Watch(Route route, DateTimeOffset since)
    {
        public Route Route { get; } = route;

        public DateTimeOffset Since { get; } = since;

        public DateTimeOffset CheckedAt { get; set; }

        public DateTimeOffset? Arrival { get; set; }

        public PassageCheckService.CheckInput? Whole { get; set; }

        public VesselProfile? Profile { get; set; }

        public bool IsOutOfDate { get; set; }

        public RouteCheckReport? Reviewed { get; set; }

        /// <summary>Whether someone has reviewed the findings, which ends <see cref="Settling"/> early.</summary>
        public bool IsSettled { get; set; }

        public VoyageRisk? Risk { get; set; }

        public string? Error { get; set; }
    }
}
