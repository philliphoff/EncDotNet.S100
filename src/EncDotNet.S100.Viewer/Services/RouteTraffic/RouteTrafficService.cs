using System.ComponentModel;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Viewer.Routing;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using EncDotNet.S100.Viewer.Services.Voyages;

namespace EncDotNet.S100.Viewer.Services.RouteTraffic;

/// <summary>
/// Predicts which AIS vessels pass close to own ship along the active route in
/// the next 30 minutes, for the Routes panel's Traffic ahead and the map. It's
/// live, so it's kept apart from the route check: it has no findings, doesn't
/// affect the verdict and raises no alert.
/// </summary>
/// <remarks>
/// <para>
/// It evaluates every <see cref="Interval"/> off the UI thread, and at once
/// when the active route, own ship's visibility, the AIS layer or the vessel
/// settings change. Editing the route waits for the next interval.
/// </para>
/// <para>
/// Own ship is assumed to follow the rest of the route at its current speed
/// over ground, not at the legs' planned speeds: the plan says when it should
/// have been somewhere, its speed where it will be. Other vessels hold their
/// course and speed. The distance is the close approach limit; its time
/// doesn't apply.
/// </para>
/// <para>
/// When a fleet vessel is selected in the Vessels panel and the active route
/// is its route (#2151), the prediction is made from that vessel instead, at
/// its speed over ground, and leaves it out of the vessels it checks.
/// </para>
/// </remarks>
internal sealed class RouteTrafficService : IDisposable
{
    /// <summary>How far ahead vessels are predicted.</summary>
    public static readonly TimeSpan Horizon = TimeSpan.FromMinutes(30);

    /// <summary>How often the prediction is made.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(3);

    private static readonly Speed UnderWay = Speed.FromKnots(0.5);

    private readonly RoutesService _routes;
    private readonly AisLayerSession _session;
    private readonly IAisInputMonitor _inputs;
    private readonly VesselTrafficState _traffic;
    private readonly IOwnShipPositionProvider _ownShip;
    private readonly OwnShipSource _ownShipSource;
    private readonly Func<uint?> _followedMmsi;
    private readonly VoyageBindingService? _voyages;
    private readonly SelectedVessel? _selection;
    private volatile FleetSubject? _subject;
    private readonly TimeProvider _time;
    private readonly Action<Action> _post;
    private readonly ITimer _timer;
    private readonly Lock _evaluating = new();
    private volatile RouteInput? _route;
    private (RouteInput Route, uint? Subject, RouteProgress Progress)? _last;
    private volatile bool _disposed;

    /// <summary>Creates the service and starts it. Call it on the UI thread.</summary>
    /// <param name="routes">The routes; the active one is used.</param>
    /// <param name="session">The loaded AIS layer.</param>
    /// <param name="inputs">Whether the AIS inputs are receiving.</param>
    /// <param name="traffic">The close approach limits.</param>
    /// <param name="ownShip">Own ship's position.</param>
    /// <param name="ownShipSource">Whether own ship is shown.</param>
    /// <param name="followedMmsi">The vessel own ship is following, which is at its own position.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="post">Runs an action on the UI thread.</param>
    /// <param name="voyages">The routes assigned to fleet vessels.</param>
    /// <param name="selection">The vessel selected in the Vessels panel.</param>
    public RouteTrafficService(
        RoutesService routes,
        AisLayerSession session,
        IAisInputMonitor inputs,
        VesselTrafficState traffic,
        IOwnShipPositionProvider ownShip,
        OwnShipSource ownShipSource,
        Func<uint?> followedMmsi,
        TimeProvider timeProvider,
        Action<Action> post,
        VoyageBindingService? voyages = null,
        SelectedVessel? selection = null)
    {
        ArgumentNullException.ThrowIfNull(routes);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(traffic);
        ArgumentNullException.ThrowIfNull(ownShip);
        ArgumentNullException.ThrowIfNull(ownShipSource);
        ArgumentNullException.ThrowIfNull(followedMmsi);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(post);
        _routes = routes;
        _session = session;
        _inputs = inputs;
        _traffic = traffic;
        _ownShip = ownShip;
        _ownShipSource = ownShipSource;
        _followedMmsi = followedMmsi;
        _time = timeProvider;
        _post = post;
        _voyages = voyages;
        _selection = selection;
        _route = RouteInput.Of(routes.Routes.ActiveRoute);
        _subject = SubjectOf(_route);
        _timer = timeProvider.CreateTimer(_ => Evaluate(), null, TimeSpan.Zero, Interval);
        _routes.Routes.Changed += OnRoutesChanged;
        _session.CurrentChanged += OnInputChanged;
        _traffic.Changed += OnInputChanged;
        _ownShipSource.PropertyChanged += OnOwnShipPropertyChanged;
        if (_voyages is not null)
            _voyages.BindingsChanged += OnSubjectChanged;
        if (_selection is not null)
            _selection.Changed += OnSubjectChanged;
    }

    /// <summary>The last prediction, for the active route. Read it on the UI thread.</summary>
    public RouteTrafficSnapshot Current { get; private set; } = RouteTrafficSnapshot.Empty;

    /// <summary>The vessel chosen in the panel, which the map labels first.</summary>
    public uint? SelectedMmsi { get; private set; }

    /// <summary>Raised on the UI thread after <see cref="Current"/> or <see cref="SelectedMmsi"/> changes.</summary>
    public event EventHandler? Changed;

    /// <summary>Chooses a vessel. Call it on the UI thread.</summary>
    /// <param name="mmsi">The vessel, or <see langword="null"/> for none.</param>
    public void Select(uint? mmsi)
    {
        if (SelectedMmsi == mmsi)
            return;
        SelectedMmsi = mmsi;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void OnRoutesChanged(object? sender, EventArgs e)
    {
        // The route can only be read on the UI thread, so its legs are copied here.
        var previous = _route;
        var next = RouteInput.Of(_routes.Routes.ActiveRoute);
        if (previous is not null && next is not null && previous.IsSameAs(next))
            return;
        _route = next;
        _subject = SubjectOf(next);
        if (ReferenceEquals(previous?.Route, next?.Route))
            return;
        Publish(next, RouteTrafficSnapshot.Empty);
        EvaluateSoon();
    }

    private void OnInputChanged(object? sender, EventArgs e) => EvaluateSoon();

    private void OnSubjectChanged(object? sender, EventArgs e)
    {
        var next = SubjectOf(_route);
        if (next == _subject)
            return;
        _subject = next;
        EvaluateSoon();
    }

    // The selected fleet vessel, when the active route is its route. Read on the UI thread.
    private FleetSubject? SubjectOf(RouteInput? route)
    {
        if (route is null || _voyages is null || _selection?.Mmsi is not { } mmsi
            || _voyages.Fleets.FindProfile(mmsi) is not { } vessel
            || !ReferenceEquals(_voyages.RouteOf(vessel.Key), route.Route))
        {
            return null;
        }

        return new FleetSubject(route.Route, mmsi, VoyageBindingService.NameOf(vessel));
    }

    private void OnOwnShipPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(OwnShipSource.IsEnabled))
            EvaluateSoon();
    }

    private void EvaluateSoon()
    {
        if (!_disposed)
            _timer.Change(TimeSpan.Zero, Interval);
    }

    private void Evaluate()
    {
        RouteInput? route;
        RouteTrafficSnapshot snapshot;
        lock (_evaluating)
        {
            if (_disposed)
                return;
            route = _route;
            snapshot = route is null ? RouteTrafficSnapshot.Empty : Evaluate(route);
        }

        _post(() => Publish(route, snapshot));
    }

    private void Publish(RouteInput? route, RouteTrafficSnapshot snapshot)
    {
        // The active route may have changed while this was on its way.
        if (_disposed || !ReferenceEquals(route?.Route, _route?.Route))
            return;
        if (snapshot == Current)
            return;
        Current = snapshot;
        if (SelectedMmsi is { } selected && !snapshot.Vessels.Any(v => v.Mmsi == selected))
            SelectedMmsi = null;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private RouteTrafficSnapshot Evaluate(RouteInput route)
    {
        if (_session.Current is not { } layer)
            return RouteTrafficSnapshot.Empty;

        var now = _time.GetUtcNow();
        var subject = _subject is { } fleet && ReferenceEquals(fleet.Route, route.Route) ? fleet : null;
        var snapshot = new RouteTrafficSnapshot
        {
            EvaluatedAt = now,
            IsOwnShipSimulated = subject is null && _ownShip.Kind == DynamicSourceKind.Simulated,
            Departure = route.Departure,
            SubjectName = subject?.Name,
        };
        if (subject is null && (!_ownShipSource.IsEnabled || _ownShip.Current is null))
            return snapshot with { State = RouteTrafficState.OwnShipOff };
        if (_inputs.ReceivingCount == 0)
        {
            return snapshot with
            {
                State = RouteTrafficState.NotReceiving,
                LastReceivedAt = _inputs.Inputs.Max(i => i.LastReceivedAt),
            };
        }

        EncounterParticipant own;
        if (subject is not null)
        {
            if (FleetParticipant(layer, subject.Mmsi, now) is not { } vessel)
            {
                _last = null;
                return snapshot with { State = RouteTrafficState.NotOnRoute };
            }

            own = vessel;
        }
        else if (_ownShip.Current is { } fix)
        {
            own = new EncounterParticipant
            {
                Id = TargetId.OwnShip,
                Position = new GeoPosition(fix.Latitude, fix.Longitude),
                CourseOverGround = fix.CourseOverGround,
                Heading = fix.Heading,
                SpeedOverGround = fix.SpeedOverGround,
            };
        }
        else
        {
            return snapshot with { State = RouteTrafficState.OwnShipOff };
        }

        if (own.SpeedOverGround is not { } speed || speed < UnderWay)
            return snapshot with { State = RouteTrafficState.NotUnderWay };

        var previous = _last is { } last && ReferenceEquals(last.Route, route) && last.Subject == subject?.Mmsi ? last.Progress : null;
        if (RouteProgress.Locate(route.Legs, own, previous) is not { } progress)
        {
            _last = null;
            return snapshot with { State = RouteTrafficState.NotOnRoute };
        }

        _last = (route, subject?.Mmsi, progress);
        var settings = _traffic.Current;
        var limits = settings.ToThresholds() with { MaxTcpa = Horizon, LookaheadHorizon = Horizon };
        var vessels = Vessels(layer, now, settings.IncludeStationary, subject?.Mmsi);
        var approaches = EncounterAnalyzer.EvaluateAgainstRoute(
            route.Legs, progress, speed, vessels.Values.Select(v => v.Participant), now, limits);
        return snapshot with
        {
            State = RouteTrafficState.Live,
            LegIndex = progress.LegIndex,
            Speed = speed,
            DistanceChecked = Length.FromMetres(
                Math.Min(progress.DistanceToGo.TotalMetres, speed.TotalMetresPerSecond * Horizon.TotalSeconds)),
            VesselsChecked = approaches.Count,
            Limit = limits.MaxCpa,
            Vessels =
            [
                .. approaches
                    .Where(a => a.IsDangerous)
                    .OrderBy(a => a.Tcpa)
                    .Select(a => vessels[a.TargetId].ToVessel(a)),
            ],
        };
    }

    // The vessels on the map, moved on to now, without own ship's own reports.
    private Dictionary<TargetId, Candidate> Vessels(AggregatedAisFeatureSource layer, DateTimeOffset now, bool includeStationary, uint? subject)
    {
        var features = layer.CurrentFeatures.ToDictionary(f => f.Id, StringComparer.Ordinal);
        var followed = _followedMmsi();
        var vessels = new Dictionary<TargetId, Candidate>();
        foreach (var target in layer.Tracker.GetSnapshot())
        {
            if ((target.IsStationary && !includeStationary)
                || !features.TryGetValue(target.Id.Value, out var feature)
                || feature.Attributes.GetValueOrDefault(AisTargetAttributes.Mmsi) is not uint mmsi
                || mmsi == followed
                || mmsi == subject
                || feature.Attributes.GetValueOrDefault(AisTargetAttributes.IsOwnVessel) is true)
            {
                continue;
            }

            var projected = TargetKinematics.Project(target, now, layer.Tracker.Options);
            if (projected.LifecycleState is TargetLifecycleState.Lost or TargetLifecycleState.Silent)
                continue;
            var participant = EncounterParticipant.FromProjected(projected);
            vessels[target.Id] = new Candidate(
                mmsi,
                feature,
                target.IsStationary ? participant with { SpeedOverGround = null } : participant,
                target.IsStationary);
        }

        return vessels;
    }

    // The fleet vessel as the prediction starts from it: moved on to now, while it's heard.
    private static EncounterParticipant? FleetParticipant(AggregatedAisFeatureSource layer, uint mmsi, DateTimeOffset now)
    {
        if (!layer.Tracker.TryGetTarget(TargetId.ForMmsi(mmsi), out var target) || target is null)
            return null;
        var projected = TargetKinematics.Project(target, now, layer.Tracker.Options);
        return projected.LifecycleState is TargetLifecycleState.Lost or TargetLifecycleState.Silent
            ? null
            : EncounterParticipant.FromProjected(projected);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _disposed = true;
        _timer.Dispose();
        _routes.Routes.Changed -= OnRoutesChanged;
        _session.CurrentChanged -= OnInputChanged;
        _traffic.Changed -= OnInputChanged;
        _ownShipSource.PropertyChanged -= OnOwnShipPropertyChanged;
        if (_voyages is not null)
            _voyages.BindingsChanged -= OnSubjectChanged;
        if (_selection is not null)
            _selection.Changed -= OnSubjectChanged;
    }

    // A selected fleet vessel on the active route, which Traffic ahead follows instead of own ship.
    private sealed record FleetSubject(Route Route, uint Mmsi, string Name);

    private sealed record Candidate(uint Mmsi, DynamicFeature Feature, EncounterParticipant Participant, bool IsStationary)
    {
        public RouteTrafficVessel ToVessel(RouteEncounterAssessment approach) => new()
        {
            Mmsi = Mmsi,
            Name = Feature.Attributes.GetValueOrDefault("vesselName") is string name && !string.IsNullOrWhiteSpace(name)
                ? name.Trim()
                : null,
            ShipTypeClass = Feature.Attributes.GetValueOrDefault("shipTypeClass") is AisShipTypeClass type
                ? type
                : AisShipTypeClass.Unknown,
            IsStationary = IsStationary,
            Position = Participant.Position,
            Approach = approach,
        };
    }

    // What the prediction needs of a route, copied so it can be read off the UI thread.
    private sealed record RouteInput(Route Route, IReadOnlyList<EncounterRouteLeg> Legs, DateTimeOffset? Departure)
    {
        public static RouteInput? Of(Route? route) => route is { Legs.Count: > 0 }
            ? new RouteInput(route, RouteVoyages.ToEncounterLegs(route), route.Passage.Departure)
            : null;

        public bool IsSameAs(RouteInput other) =>
            ReferenceEquals(Route, other.Route) && Departure == other.Departure && Legs.SequenceEqual(other.Legs);
    }
}
