using System.Globalization;
using System.Text;
using EncDotNet.S100.Addins.Fleet;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Routes.Rtz;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Fleet;
using EncDotNet.S100.Tracking.Voyage;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Routing;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.Notifications;

namespace EncDotNet.S100.Viewer.Services.Voyages;

/// <summary>A fleet vessel's assigned route.</summary>
/// <param name="Vessel">The fleet vessel.</param>
/// <param name="RouteId">The route's id, which finds a planned route.</param>
/// <param name="RouteFilePath">The file a received route was opened from, which finds it after a restart.</param>
/// <param name="RouteName">The route's name when it was assigned.</param>
/// <param name="AssignedAt">When it was assigned.</param>
/// <param name="ProviderId">Owning fleet provider source id for provider-pushed voyages, or <see langword="null"/> for manual assignments.</param>
internal sealed record VoyageBinding(
    VesselKey Vessel,
    string RouteId,
    string? RouteFilePath,
    string? RouteName,
    DateTimeOffset AssignedAt,
    string? ProviderId = null)
{
    /// <summary>Whether this binding was pushed by an external fleet provider.</summary>
    public bool IsProviderManaged => !string.IsNullOrWhiteSpace(ProviderId);

    /// <summary>Whether <paramref name="route"/> is the route this binding names.</summary>
    /// <param name="route">An open route.</param>
    public bool Names(Route route)
    {
        ArgumentNullException.ThrowIfNull(route);
        if (IsProviderManaged)
            return false;
        if (RouteFilePath is { } path)
            return route.Source is { Kind: RouteSourceKind.File } source && SamePath(source.FilePath, path);
        return (route.Source is null || route.Source.Kind == RouteSourceKind.Provider)
            && string.Equals(route.Id, RouteId, StringComparison.Ordinal);
    }

    private static bool SamePath(string a, string b)
    {
        var comparison = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        if (string.Equals(a, b, comparison))
            return true;
        try
        {
            return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), comparison);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }
}

/// <summary>A fleet vessel's last report, as its voyage uses it.</summary>
/// <param name="Position">Where it was.</param>
/// <param name="SpeedOverGround">Its speed, or <see langword="null"/> when it's stationary, drifting or doesn't say.</param>
internal sealed record VoyageFix(GeoPosition Position, Speed? SpeedOverGround);

/// <summary>
/// The routes assigned to managed fleet vessels and how each vessel is doing
/// on its route (#2151). It keeps the assignments in the settings, finds each
/// one's route among the open routes, follows the vessels with
/// <see cref="VoyageMonitor"/> every <see cref="Interval"/>, drops an
/// assignment when its route is closed or deleted or its vessel leaves every
/// fleet, and offers to assign a received route that names a fleet vessel.
/// </summary>
/// <remarks>
/// Call its members on the UI thread. A route that isn't open yet, such as a
/// received route that is reopened after start-up, keeps its assignment until
/// it opens.
/// </remarks>
internal sealed class VoyageBindingService : IDisposable
{
    /// <summary>How often the voyages are evaluated.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);

    // Slower than this (about 0.5 kn) is drift, not a speed to plan with; as VoyageMonitor.
    private const double SlowestMetresPerSecond = 0.25;

    private readonly RoutesService _routes;
    private readonly FleetState _fleets;
    private readonly Func<TargetTracker?> _tracker;
    private readonly Action<VoyageSettings> _persist;
    private readonly TimeProvider _time;
    private readonly Action<Action> _post;
    private readonly INotificationService? _notifications;
    private readonly VoyageMonitor _monitor = new();
    private readonly Dictionary<VesselKey, VoyageBinding> _bindings = [];
    private readonly Dictionary<VesselKey, ProviderVoyageRoute> _providerRoutes = [];
    private readonly Dictionary<VesselKey, Resolved> _resolved = [];
    private readonly HashSet<Route> _knownRoutes = [];
    private readonly HashSet<Route> _offered = [];
    private readonly Lock _evaluating = new();
    private readonly ITimer? _timer;
    private IReadOnlyDictionary<VesselKey, VoyageAssessment> _assessments = new Dictionary<VesselKey, VoyageAssessment>();
    private IReadOnlyDictionary<VesselKey, VoyageFix> _fixes = new Dictionary<VesselKey, VoyageFix>();
    private volatile Work[] _work = [];
    private bool _disposed;

    /// <summary>Creates the service and, unless told not to, starts evaluating.</summary>
    /// <param name="routes">The open routes.</param>
    /// <param name="fleets">The managed fleets.</param>
    /// <param name="tracker">The AIS layer's tracker, or <see langword="null"/> while there is none.</param>
    /// <param name="saved">The saved assignments.</param>
    /// <param name="persist">Saves the assignments.</param>
    /// <param name="time">The clock.</param>
    /// <param name="post">Runs an action on the UI thread.</param>
    /// <param name="notifications">Where the offer to assign a received route appears.</param>
    /// <param name="start">Whether to evaluate every <see cref="Interval"/>; tests call <see cref="EvaluateNow"/>.</param>
    public VoyageBindingService(
        RoutesService routes,
        FleetState fleets,
        Func<TargetTracker?> tracker,
        VoyageSettings? saved,
        Action<VoyageSettings> persist,
        TimeProvider time,
        Action<Action> post,
        INotificationService? notifications = null,
        bool start = true)
    {
        ArgumentNullException.ThrowIfNull(routes);
        ArgumentNullException.ThrowIfNull(fleets);
        ArgumentNullException.ThrowIfNull(tracker);
        ArgumentNullException.ThrowIfNull(persist);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(post);
        _routes = routes;
        _fleets = fleets;
        _tracker = tracker;
        _persist = persist;
        _time = time;
        _post = post;
        _notifications = notifications;

        foreach (var voyage in saved?.Voyages ?? [])
        {
            if (VesselKey.TryParse(voyage.VesselKey, out var key) && !string.IsNullOrWhiteSpace(voyage.RouteId))
            {
                var providerId = string.IsNullOrWhiteSpace(voyage.ProviderId) ? null : voyage.ProviderId.Trim();
                _bindings[key] = new VoyageBinding(key, voyage.RouteId, voyage.RouteFilePath, voyage.RouteName, voyage.AssignedAt, providerId);
                if (providerId is not null && voyage.Waypoints is { Count: >= 2 } waypoints)
                {
                    if (BuildProviderRouteFromSaved(providerId, key, voyage.RouteId, voyage.RouteName, waypoints) is { } restored)
                        _providerRoutes[key] = restored;
                }
            }
        }

        // Routes open before this service don't prompt: they aren't newly opened.
        _knownRoutes.UnionWith(_routes.Routes.Routes);
        _offered.UnionWith(_routes.Routes.Routes);
        _routes.Routes.Changed += OnRoutesChanged;
        _fleets.Changed += OnFleetsChanged;
        Resolve();
        if (start)
            _timer = time.CreateTimer(_ => Evaluate(), null, TimeSpan.Zero, Interval);
    }

    /// <summary>Raised on the UI thread after an assignment or an assessment changes.</summary>
    public event EventHandler? Changed;

    /// <summary>Raised on the UI thread after an assignment is made, dropped or finds its route; <see cref="Changed"/> follows.</summary>
    public event EventHandler? BindingsChanged;

    /// <summary>The managed fleets.</summary>
    public FleetState Fleets => _fleets;

    /// <summary>The open routes, which can be assigned when they have a leg.</summary>
    public IReadOnlyList<Route> OpenRoutes => _routes.Routes.Routes;

    /// <summary>The assignments, by vessel.</summary>
    public IReadOnlyList<VoyageBinding> Bindings => [.. _bindings.Values.OrderBy(b => b.Vessel)];

    /// <summary>The voyage monitor, whose assignments are those of the open routes.</summary>
    public VoyageMonitor Monitor => _monitor;

    /// <summary><paramref name="vessel"/>'s assignment, if it has one.</summary>
    /// <param name="vessel">The fleet vessel.</param>
    public VoyageBinding? BindingOf(VesselKey vessel) => _bindings.GetValueOrDefault(vessel);

    /// <summary>The open route assigned to <paramref name="vessel"/>, if it's open.</summary>
    /// <param name="vessel">The fleet vessel.</param>
    public Route? RouteOf(VesselKey vessel) => _resolved.TryGetValue(vessel, out var resolved) ? resolved.Route : null;

    /// <summary>The fleet vessels <paramref name="route"/> is assigned to.</summary>
    /// <param name="route">An open route.</param>
    public IReadOnlyList<VesselKey> VesselsOn(Route route) =>
        [.. _resolved.Where(p => ReferenceEquals(p.Value.Route, route)).Select(p => p.Key).Order()];

    /// <summary>The latest assessment of <paramref name="vessel"/>'s voyage, while its route is open.</summary>
    /// <param name="vessel">The fleet vessel.</param>
    public VoyageAssessment? AssessmentOf(VesselKey vessel) => _assessments.GetValueOrDefault(vessel);

    /// <summary>Where <paramref name="vessel"/> was when its voyage was last assessed, while it's tracked.</summary>
    /// <param name="vessel">The fleet vessel.</param>
    public GeoPosition? PositionOf(VesselKey vessel) =>
        _fixes.TryGetValue(vessel, out var fix) ? fix.Position : null;

    /// <summary>Where the vessel was last heard and how fast it was going, or <see langword="null"/> before it's heard.</summary>
    /// <param name="vessel">The vessel.</param>
    public VoyageFix? FixOf(VesselKey vessel) => _fixes.GetValueOrDefault(vessel);

    /// <summary>The latest assessments, by vessel.</summary>
    public IReadOnlyDictionary<VesselKey, VoyageAssessment> Assessments => _assessments;

    /// <summary>Assigns <paramref name="route"/> to <paramref name="vessel"/>, replacing any route it had.</summary>
    /// <param name="vessel">A fleet vessel.</param>
    /// <param name="route">An open route with at least one leg.</param>
    /// <exception cref="ArgumentException">The vessel isn't in a fleet, or the route isn't open or has no leg.</exception>
    public void Assign(VesselKey vessel, Route route)
    {
        ArgumentNullException.ThrowIfNull(route);
        if (_fleets.FindProfile(vessel) is null)
            throw new ArgumentException("Only a fleet vessel can be assigned a route.", nameof(vessel));
        if (!_routes.Routes.Routes.Contains(route) || route.Legs.Count == 0)
            throw new ArgumentException("The route must be open and have a leg.", nameof(route));

        if (_bindings.TryGetValue(vessel, out var existing) && existing.Names(route))
            return;
        _providerRoutes.Remove(vessel);
        var filePath = route.Source is { Kind: RouteSourceKind.File } fileSource ? fileSource.FilePath : null;
        _bindings[vessel] = new VoyageBinding(vessel, route.Id, filePath, route.Name, _time.GetUtcNow());
        Save();
        Resolve();
        EvaluateSoon();
        RaiseBindingsChanged();
    }

    /// <summary>Takes <paramref name="vessel"/>'s route away.</summary>
    /// <param name="vessel">The fleet vessel.</param>
    /// <returns>Whether it had one.</returns>
    public bool Unassign(VesselKey vessel)
    {
        if (!_bindings.Remove(vessel))
            return false;
        _providerRoutes.Remove(vessel);
        Save();
        Resolve();
        RaiseBindingsChanged();
        return true;
    }

    /// <summary>
    /// Atomically applies optional voyage route assignments pushed by a <c>fleet.provider.v1</c>
    /// provider without overwriting manual user voyage assignments or another provider's bindings (#2226).
    /// </summary>
    /// <param name="providerId">Stable identifier of the owning fleet provider source.</param>
    /// <param name="voyages">The provider's current voyage assignments.</param>
    public void SyncProviderVoyages(string providerId, IReadOnlyList<AddinFleetVoyage> voyages)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        ArgumentNullException.ThrowIfNull(voyages);
        if (_disposed)
            return;

        var normalizedProviderId = providerId.Trim();
        var seenVessels = new HashSet<VesselKey>();
        var changed = false;
        var now = _time.GetUtcNow();

        foreach (var voyage in voyages)
        {
            if (voyage is null || _fleets.FindProfile(voyage.VesselKey) is null)
                continue;

            // Never overwrite a manual user assignment or a different provider's voyage binding.
            if (_bindings.TryGetValue(voyage.VesselKey, out var existing)
                && !string.Equals(existing.ProviderId, normalizedProviderId, StringComparison.Ordinal))
            {
                continue;
            }

            if (BuildProviderRoute(normalizedProviderId, voyage) is not { } built)
                continue;

            seenVessels.Add(voyage.VesselKey);

            if (existing is not null
                && string.Equals(existing.RouteId, voyage.RouteId, StringComparison.Ordinal)
                && string.Equals(existing.RouteName, voyage.RouteName, StringComparison.Ordinal)
                && _providerRoutes.TryGetValue(voyage.VesselKey, out var existingRoute)
                && existingRoute.Shape.IsSameAs(built.Shape))
            {
                continue;
            }

            _providerRoutes[voyage.VesselKey] = built;
            _bindings[voyage.VesselKey] = new VoyageBinding(
                voyage.VesselKey,
                voyage.RouteId,
                RouteFilePath: null,
                voyage.RouteName,
                now,
                normalizedProviderId);
            changed = true;
        }

        // Remove stale bindings belonging ONLY to this provider that were dropped from the snapshot.
        foreach (var (vessel, binding) in _bindings.ToArray())
        {
            if (string.Equals(binding.ProviderId, normalizedProviderId, StringComparison.Ordinal)
                && !seenVessels.Contains(vessel))
            {
                _bindings.Remove(vessel);
                _providerRoutes.Remove(vessel);
                changed = true;
            }
        }

        if (!changed)
            return;

        Save();
        Resolve();
        EvaluateSoon();
        RaiseBindingsChanged();
    }

    /// <summary>
    /// Removes all provider-managed voyage bindings belonging to <paramref name="providerId"/>.
    /// Called only when the user explicitly removes a configured fleet source.
    /// </summary>
    /// <param name="providerId">Stable identifier of the owning fleet provider source.</param>
    /// <returns>The number of voyage bindings removed.</returns>
    public int RemoveProviderVoyages(string providerId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        if (_disposed)
            return 0;

        var normalizedProviderId = providerId.Trim();
        var removed = 0;
        foreach (var (vessel, binding) in _bindings.ToArray())
        {
            if (string.Equals(binding.ProviderId, normalizedProviderId, StringComparison.Ordinal))
            {
                _bindings.Remove(vessel);
                _providerRoutes.Remove(vessel);
                removed++;
            }
        }

        if (removed == 0)
            return 0;

        Save();
        Resolve();
        RaiseBindingsChanged();
        return removed;
    }

    /// <summary>
    /// The fleet vessel a received route names by IMO number, else by MMSI, or
    /// <see langword="null"/> when it names none of them.
    /// </summary>
    /// <param name="vessel">The vessel the route file names.</param>
    /// <param name="fleets">The managed fleets.</param>
    public static VesselProfile? MatchFleetVessel(RouteVesselInfo? vessel, FleetState fleets)
    {
        ArgumentNullException.ThrowIfNull(fleets);
        if (vessel is null)
            return null;

        var profiles = fleets.Fleets.SelectMany(f => f.Vessels).ToArray();
        if (ParseImo(vessel.Imo) is { } imo
            && profiles.FirstOrDefault(p => p.Imo == imo || p.Key.Imo == imo) is { } byImo)
        {
            return byImo;
        }

        if (uint.TryParse(vessel.Mmsi?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var mmsi) && mmsi > 0)
            return profiles.FirstOrDefault(p => fleets.BoundMmsiOf(p.Key) == mmsi || p.Key.Mmsi == mmsi);

        return null;
    }

    /// <summary>Evaluates the voyages now, off the timer; the result is published through the post action.</summary>
    public void EvaluateNow() => Evaluate();

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _timer?.Dispose();
        _routes.Routes.Changed -= OnRoutesChanged;
        _fleets.Changed -= OnFleetsChanged;
    }

    private static ImoNumber? ParseImo(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var digits = new string([.. text.Where(char.IsAsciiDigit)]);
        return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            && ImoNumber.TryCreate(value, out var imo)
                ? imo
                : null;
    }

    private void OnRoutesChanged(object? sender, EventArgs e)
    {
        if (_disposed)
            return;

        var open = _routes.Routes.Routes;
        var removed = _knownRoutes.Where(r => !open.Contains(r)).ToArray();
        var added = open.Where(r => !_knownRoutes.Contains(r)).ToArray();
        _knownRoutes.Clear();
        _knownRoutes.UnionWith(open);

        // A route that is closed or deleted takes its assignments with it.
        var dropped = false;
        foreach (var route in removed)
        {
            _offered.Remove(route);
            foreach (var (vessel, resolved) in _resolved.ToArray())
            {
                if (ReferenceEquals(resolved.Route, route))
                    dropped |= _bindings.Remove(vessel);
            }
        }

        if (dropped)
            Save();
        var changed = Resolve() || dropped;
        foreach (var route in added)
            OfferToAssign(route);
        if (changed)
        {
            EvaluateSoon();
            RaiseBindingsChanged();
        }
    }

    private void OnFleetsChanged(object? sender, EventArgs e) => _post(() =>
    {
        if (_disposed)
            return;

        // A vessel that leaves every fleet loses its route.
        var gone = _bindings.Keys.Where(k => _fleets.FindProfile(k) is null).ToArray();
        foreach (var vessel in gone)
        {
            _bindings.Remove(vessel);
            _providerRoutes.Remove(vessel);
        }
        if (gone.Length > 0)
            Save();
        if (Resolve() || gone.Length > 0)
            RaiseBindingsChanged();
    });

    private void OfferToAssign(Route route)
    {
        if (_notifications is null || route.Source is not { Kind: RouteSourceKind.File } || route.Legs.Count == 0 || !_offered.Add(route))
            return;
        if (MatchFleetVessel(route.Info.Vessel, _fleets) is not { } vessel)
            return;
        if (_bindings.TryGetValue(vessel.Key, out var existing) && existing.Names(route))
            return;

        var vesselName = NameOf(vessel);
        var routeName = string.IsNullOrWhiteSpace(route.Name) ? route.Source.FileName : route.Name;
        var content = existing is null
            ? string.Format(CultureInfo.CurrentCulture, Strings.Voyage_MatchFormat, routeName, vesselName)
            : string.Format(CultureInfo.CurrentCulture, Strings.Voyage_MatchReplaceFormat, routeName, vesselName, existing.RouteName ?? Strings.Voyage_UnnamedRoute);
        _notifications.Create(Strings.Voyage_MatchTitle)
            .WithSeverity(NotificationSeverity.Info)
            .WithContent(content)
            .WithAction(Strings.Voyage_MatchAssign, () =>
            {
                if (_routes.Routes.Routes.Contains(route) && _fleets.FindProfile(vessel.Key) is not null)
                    Assign(vessel.Key, route);
            }, isPrimary: true)
            .WithAction(Strings.Voyage_MatchDismiss, () => { })
            .Show();
    }

    /// <summary>The name a fleet vessel goes by: its name, MMSI or IMO number.</summary>
    /// <param name="vessel">The vessel.</param>
    public static string NameOf(VesselProfile vessel)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        if (!string.IsNullOrWhiteSpace(vessel.Name))
            return vessel.Name.Trim();
        if ((vessel.BoundMmsi ?? vessel.Key.Mmsi) is { } mmsi)
            return mmsi.ToString(CultureInfo.InvariantCulture);
        return vessel.Imo?.ToPrefixedString() ?? vessel.Key.Value;
    }

    // Finds each assignment's open route and keeps the monitor's assignments
    // in step, replacing one only when its route's shape changed so a vessel
    // keeps its progress through ordinary edits elsewhere.
    private bool Resolve()
    {
        var changed = false;
        var open = _routes.Routes.Routes;
        foreach (var vessel in _resolved.Keys.Where(k => !_bindings.ContainsKey(k)).ToArray())
        {
            _resolved.Remove(vessel);
            _monitor.RemoveAssignment(vessel);
            changed = true;
        }

        foreach (var (vessel, binding) in _bindings)
        {
            if (binding.IsProviderManaged)
            {
                if (!_providerRoutes.TryGetValue(vessel, out var providerRoute))
                {
                    if (_resolved.Remove(vessel))
                    {
                        _monitor.RemoveAssignment(vessel);
                        changed = true;
                    }

                    continue;
                }

                if (_resolved.TryGetValue(vessel, out var currentProvider)
                    && ReferenceEquals(currentProvider.Route, providerRoute.Route)
                    && currentProvider.Shape.IsSameAs(providerRoute.Shape))
                {
                    continue;
                }

                _monitor.SetAssignment(providerRoute.Assignment);
                _resolved[vessel] = new Resolved(providerRoute.Route, providerRoute.Shape, providerRoute.Assignment);
                changed = true;
                continue;
            }

            var route = open.FirstOrDefault(binding.Names);
            var shape = route is null ? null : RouteShape.Of(route);
            if (route is null || shape is null)
            {
                if (_resolved.Remove(vessel))
                {
                    _monitor.RemoveAssignment(vessel);
                    changed = true;
                }

                continue;
            }

            if (_resolved.TryGetValue(vessel, out var current)
                && ReferenceEquals(current.Route, route)
                && current.Shape.IsSameAs(shape))
            {
                continue;
            }

            if (RouteVoyages.ToAssignment(route, vessel) is not { } assignment)
                continue;
            _monitor.SetAssignment(assignment);
            _resolved[vessel] = new Resolved(route, shape, assignment);
            changed = true;
        }

        if (changed)
        {
            _work = [.. _resolved.Select(p => new Work(p.Key, p.Value.Assignment))];
            // A voyage that changed route starts again; one that ended has no assessment.
            _assessments = _assessments
                .Where(p => _resolved.TryGetValue(p.Key, out var r) && string.Equals(p.Value.VoyageId, r.Assignment.VoyageId, StringComparison.Ordinal))
                .ToDictionary();
            _fixes = _fixes.Where(p => _assessments.ContainsKey(p.Key)).ToDictionary();
        }

        return changed;
    }

    private void EvaluateSoon()
    {
        if (!_disposed)
            _timer?.Change(TimeSpan.Zero, Interval);
    }

    private void Evaluate()
    {
        Work[] work;
        Dictionary<VesselKey, VoyageAssessment> results;
        Dictionary<VesselKey, VoyageFix> fixes;
        lock (_evaluating)
        {
            if (_disposed)
                return;
            work = _work;
            var tracker = _tracker();
            var now = _time.GetUtcNow();
            results = new Dictionary<VesselKey, VoyageAssessment>(work.Length);
            fixes = new Dictionary<VesselKey, VoyageFix>(work.Length);
            foreach (var item in work)
            {
                TrackedTargetSnapshot? target = null;
                if (tracker is not null && _fleets.BoundMmsiOf(item.Vessel) is { } mmsi)
                    tracker.TryGetTarget(TargetId.ForMmsi(mmsi), out target);
                results[item.Vessel] = _monitor.Evaluate(item.Assignment, target, now);
                if (target is not null)
                    fixes[item.Vessel] = new VoyageFix(target.LastPosition, target is { IsStationary: false, SpeedOverGround.TotalMetresPerSecond: >= SlowestMetresPerSecond } ? target.SpeedOverGround : null);
            }
        }

        _post(() =>
        {
            // The assignments may have changed while this was on its way.
            if (_disposed || !ReferenceEquals(work, _work))
                return;
            _assessments = results;
            _fixes = fixes;
            Changed?.Invoke(this, EventArgs.Empty);
        });
    }

    private void RaiseBindingsChanged()
    {
        BindingsChanged?.Invoke(this, EventArgs.Empty);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Save() => _persist(new VoyageSettings
    {
        Voyages =
        [
            .. _bindings.Values.OrderBy(b => b.Vessel).Select(b => new SavedVoyage
            {
                VesselKey = b.Vessel.Value,
                RouteId = b.RouteId,
                RouteFilePath = b.RouteFilePath,
                RouteName = b.RouteName,
                AssignedAt = b.AssignedAt,
                ProviderId = b.ProviderId,
                Waypoints = b.IsProviderManaged && _providerRoutes.TryGetValue(b.Vessel, out var pr)
                    ? [.. pr.SavedWaypoints]
                    : null,
            }),
        ],
    });

    private static ProviderVoyageRoute? BuildProviderRoute(string providerId, AddinFleetVoyage voyage)
    {
        if (voyage.Waypoints.Count >= 2 && voyage.TryToVoyageAssignment() is { } assignment)
        {
            var route = BuildInMemoryRoute(providerId, voyage.RouteId, voyage.RouteName, voyage.Waypoints);
            var shape = RouteShape.Of(route);
            if (shape is null)
                return null;
            var saved = voyage.Waypoints
                .Select(wp => new SavedVoyageWaypoint
                {
                    Latitude = wp.Position.Latitude,
                    Longitude = wp.Position.Longitude,
                    Name = wp.Name,
                    PlannedSpeedKnots = wp.PlannedSpeed?.TotalKnots,
                    PlannedEta = wp.PlannedEta,
                    PortCrossTrackMetres = wp.PortCrossTrackLimit?.TotalMetres,
                    StarboardCrossTrackMetres = wp.StarboardCrossTrackLimit?.TotalMetres,
                })
                .ToArray();
            return new ProviderVoyageRoute(providerId, route, shape, assignment, saved);
        }

        var viewerId = ProviderRouteDecoder.BuildRouteId(providerId, voyage.RouteId);
        if (!string.IsNullOrWhiteSpace(voyage.RtzXml)
            && ProviderRouteDecoder.TryDecodeRtzXml(voyage.RtzXml, viewerId, voyage.RouteName) is { } rtzRoute
            && RouteShape.Of(rtzRoute) is { } rtzShape
            && RouteVoyages.ToAssignment(rtzRoute, voyage.VesselKey) is { } rtzAssignment)
        {
            return new ProviderVoyageRoute(providerId, rtzRoute, rtzShape, rtzAssignment, ExtractSavedWaypoints(rtzRoute));
        }

        if (!voyage.S421Payload.IsEmpty
            && ProviderRouteDecoder.TryDecodeS421Payload(voyage.S421Payload, viewerId, voyage.RouteName) is { } s421Route
            && RouteShape.Of(s421Route) is { } s421Shape
            && RouteVoyages.ToAssignment(s421Route, voyage.VesselKey) is { } s421Assignment)
        {
            return new ProviderVoyageRoute(providerId, s421Route, s421Shape, s421Assignment, ExtractSavedWaypoints(s421Route));
        }

        return null;
    }

    private static ProviderVoyageRoute? BuildProviderRouteFromSaved(
        string providerId,
        VesselKey vessel,
        string routeId,
        string? routeName,
        IReadOnlyList<SavedVoyageWaypoint> savedWaypoints)
    {
        var waypoints = new List<AddinFleetWaypoint>(savedWaypoints.Count);
        foreach (var wp in savedWaypoints)
        {
            if (!double.IsFinite(wp.Latitude) || wp.Latitude is < -90 or > 90
                || !double.IsFinite(wp.Longitude) || wp.Longitude is < -180 or > 180)
            {
                return null;
            }

            waypoints.Add(new AddinFleetWaypoint(
                new GeoPosition(wp.Latitude, wp.Longitude),
                wp.Name,
                wp.PlannedSpeedKnots is { } kn && double.IsFinite(kn) && kn > 0 ? Speed.FromKnots(kn) : null,
                wp.PlannedEta,
                wp.PortCrossTrackMetres is { } port && double.IsFinite(port) && port >= 0 ? Length.FromMetres(port) : null,
                wp.StarboardCrossTrackMetres is { } stbd && double.IsFinite(stbd) && stbd >= 0 ? Length.FromMetres(stbd) : null));
        }

        var synthetic = new AddinFleetVoyage(vessel, routeId, routeName, waypoints);
        return BuildProviderRoute(providerId, synthetic);
    }

    private static Route BuildInMemoryRoute(
        string providerId,
        string routeId,
        string? routeName,
        IReadOnlyList<AddinFleetWaypoint> waypoints)
    {
        var route = new Route($"provider:{providerId}:{routeId}", routeName);
        for (var i = 0; i < waypoints.Count; i++)
        {
            var wp = waypoints[i];
            var added = route.AppendWaypoint(wp.Position);
            added.Name = wp.Name;
            if (i > 0)
            {
                var leg = route.Legs[i - 1];
                leg.PlannedSpeedKnots = wp.PlannedSpeed?.TotalKnots;
                leg.PortCrossTrackDistanceLimitMeters = wp.PortCrossTrackLimit?.TotalMetres;
                leg.StarboardCrossTrackDistanceLimitMeters = wp.StarboardCrossTrackLimit?.TotalMetres;
            }
        }

        if (waypoints.Count > 0)
            route.Passage.Departure = waypoints[0].PlannedEta;
        return route;
    }

    private static SavedVoyageWaypoint[] ExtractSavedWaypoints(Route route)
    {
        var list = new SavedVoyageWaypoint[route.Waypoints.Count];
        for (var i = 0; i < route.Waypoints.Count; i++)
        {
            var wp = route.Waypoints[i];
            var leg = i > 0 ? route.Legs[i - 1] : null;
            list[i] = new SavedVoyageWaypoint
            {
                Latitude = wp.Position.Latitude,
                Longitude = wp.Position.Longitude,
                Name = wp.Name,
                PlannedSpeedKnots = leg?.PlannedSpeedKnots,
                PlannedEta = i == 0 ? route.Passage.Departure : null,
                PortCrossTrackMetres = leg?.PortCrossTrackDistanceLimitMeters,
                StarboardCrossTrackMetres = leg?.StarboardCrossTrackDistanceLimitMeters,
            };
        }

        return list;
    }

    private sealed record ProviderVoyageRoute(
        string ProviderId,
        Route Route,
        RouteShape Shape,
        VoyageAssignment Assignment,
        IReadOnlyList<SavedVoyageWaypoint> SavedWaypoints);

    private sealed record Resolved(Route Route, RouteShape Shape, VoyageAssignment Assignment);

    private sealed record Work(VesselKey Vessel, VoyageAssignment Assignment);

    // What a voyage depends on of its route.
    private sealed record RouteShape(
        IReadOnlyList<EncounterRouteLeg> Legs,
        IReadOnlyList<Speed?> Speeds,
        DateTimeOffset? Departure,
        string? Name)
    {
        public static RouteShape? Of(Route route) => route.Legs.Count == 0
            ? null
            : new RouteShape(
                RouteVoyages.ToEncounterLegs(route),
                [.. RouteEtas.ToPassageLegs(route).Select(l => l.Speed)],
                route.Passage.Departure,
                route.Name);

        public bool IsSameAs(RouteShape other) =>
            Departure == other.Departure
            && Name == other.Name
            && Legs.SequenceEqual(other.Legs)
            && Speeds.SequenceEqual(other.Speeds);
    }
}
