using Avalonia.Threading;
using EncDotNet.S100.Addins.Host.HostServices;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Fleet;
using EncDotNet.S100.Tracking.Voyage;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.Voyages;
using EncDotNet.S100.Viewer.Services.Watch;
using Microsoft.Extensions.DependencyInjection;

namespace EncDotNet.S100.Viewer.Services.Addins;

/// <summary>
/// Managed fleets, vessels, assigned voyages, passage risks and active fleet
/// alerts as SoundCharts knows them, for <c>host.fleet.v1</c>.
/// </summary>
/// <remarks>
/// Fleet, voyage and risk services are resolved lazily when an add-in first
/// reads them and evaluated on the UI thread, caching the latest immutable
/// <see cref="HostFleetSnapshot"/> so gRPC calls can read it safely from any
/// thread.
/// </remarks>
internal sealed class ViewerFleetHostSource : IHostFleetSource
{
    private readonly Lazy<Parts> _parts;
    private readonly Action<Action> _invoke;
    private readonly Lock _gate = new();
    private volatile HostFleetSnapshot? _current;
    private AggregatedAisFeatureSource? _attachedAis;
    private EventHandler? _changed;

    /// <summary>Creates the source backed by SoundCharts' DI services.</summary>
    /// <param name="services">The viewer's service provider, resolved on first read.</param>
    public ViewerFleetHostSource(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _parts = new Lazy<Parts>(() =>
        {
            var fleets = services.GetRequiredService<FleetState>();
            var voyages = services.GetService<VoyageBindingService>();
            var risks = services.GetService<VoyageRiskService>();
            var aisSession = services.GetService<AisLayerSession>();
            var compliance = services.GetService<IWatchCompliance>();
            var alertService = services.GetService<IFleetAlertService>();
            var alertMonitor = alertService is null ? services.GetService<FleetAlertMonitor>() : null;
            Func<IReadOnlyList<FleetAlert>>? alerts = alertService is not null
                ? () => alertService.Current.Alerts
                : alertMonitor is not null
                    ? () => alertMonitor.Current.Alerts
                    : null;
            Action<EventHandler>? subscribeAlerts = alertService is not null
                ? handler => alertService.Changed += (_, _) => handler(alertService, EventArgs.Empty)
                : alertMonitor is not null
                    ? handler => alertMonitor.Changed += (_, _) => handler(alertMonitor, EventArgs.Empty)
                    : null;
            return new Parts(
                fleets,
                voyages,
                risks,
                aisSession,
                () => aisSession?.Current?.Tracker,
                alerts,
                subscribeAlerts,
                compliance);
        });
        _invoke = static action =>
        {
            if (Dispatcher.UIThread.CheckAccess())
            {
                action();
            }
            else
            {
                Dispatcher.UIThread.Invoke(action);
            }
        };
    }

    /// <summary>Creates the source over fleet, voyage, risk and optional alert parts directly.</summary>
    /// <param name="fleets">Managed fleets and vessel profiles.</param>
    /// <param name="voyages">Optional assigned voyages and adherence assessments.</param>
    /// <param name="risks">Optional underway passage-risk evaluations.</param>
    /// <param name="tracker">Returns the live AIS target tracker, or <see langword="null"/> when unavailable.</param>
    /// <param name="alerts">Optional callback returning active proactive fleet alerts.</param>
    /// <param name="subscribeAlerts">Optional callback to subscribe to alert changes.</param>
    /// <param name="invoke">Optional dispatcher onto the UI thread; defaults to synchronous execution for tests.</param>
    /// <param name="compliance">Optional watch compliance service providing live UKC assessments.</param>
    internal ViewerFleetHostSource(
        FleetState fleets,
        VoyageBindingService? voyages,
        VoyageRiskService? risks,
        Func<TargetTracker?> tracker,
        Func<IReadOnlyList<FleetAlert>>? alerts = null,
        Action<EventHandler>? subscribeAlerts = null,
        Action<Action>? invoke = null,
        IWatchCompliance? compliance = null)
    {
        ArgumentNullException.ThrowIfNull(fleets);
        ArgumentNullException.ThrowIfNull(tracker);
        _parts = new Lazy<Parts>(new Parts(fleets, voyages, risks, null, tracker, alerts, subscribeAlerts, compliance));
        _invoke = invoke ?? (static action => action());
    }

    /// <inheritdoc />
    public event EventHandler? Changed
    {
        add
        {
            EnsureStarted();
            lock (_gate)
            {
                _changed += value;
            }
        }

        remove
        {
            lock (_gate)
            {
                _changed -= value;
            }
        }
    }

    /// <inheritdoc />
    public HostFleetSnapshot Read()
    {
        EnsureStarted();
        return _current ?? HostFleetSnapshot.Empty;
    }

    /// <summary>Re-evaluates the underlying sources and notifies watchers when the snapshot changed.</summary>
    internal void Refresh() => _invoke(() =>
    {
        var parts = _parts.Value;
        var next = Compute(parts);
        if (Same(_current, next))
        {
            return;
        }

        _current = next;
        EventHandler? changed;
        lock (_gate)
        {
            changed = _changed;
        }

        changed?.Invoke(this, EventArgs.Empty);
    });

    internal static HostFleetSnapshot Compute(
        IReadOnlyList<FleetSnapshot> fleetSnapshots,
        VoyageBindingService? voyages,
        VoyageRiskService? risks,
        IReadOnlyList<FleetAlert> alerts,
        DateTimeOffset now,
        IWatchCompliance? compliance = null)
    {
        var fleets = new List<HostFleetSummaryInfo>(fleetSnapshots.Count);
        var membersByKey = new Dictionary<string, (HostFleetMemberInfo Info, List<string> FleetIds)>(StringComparer.Ordinal);
        var memberOrder = new List<string>();

        foreach (var snapshot in fleetSnapshots)
        {
            fleets.Add(new HostFleetSummaryInfo
            {
                Id = snapshot.Fleet.Id,
                Name = snapshot.Fleet.Name,
                ShortLabel = snapshot.Fleet.ShortLabel,
                ColourKey = snapshot.Fleet.ColourKey,
                IsReadOnly = snapshot.Fleet.IsReadOnly,
                VesselCount = snapshot.Members.Count,
                LiveCount = snapshot.LiveCount,
                StaleCount = snapshot.StaleCount,
                SilentCount = snapshot.SilentCount,
                UnheardCount = snapshot.UnheardCount,
            });

            foreach (var member in snapshot.Members)
            {
                var key = member.Profile.Key.Value;
                if (membersByKey.TryGetValue(key, out var existing))
                {
                    if (!existing.FleetIds.Contains(snapshot.Fleet.Id, StringComparer.Ordinal))
                    {
                        existing.FleetIds.Add(snapshot.Fleet.Id);
                    }

                    continue;
                }

                var fleetIds = new List<string> { snapshot.Fleet.Id };
                membersByKey[key] = (MapMember(member, fleetIds, compliance), fleetIds);
                memberOrder.Add(key);
            }
        }

        var members = new List<HostFleetMemberInfo>(memberOrder.Count);
        foreach (var key in memberOrder)
        {
            var (info, fleetIds) = membersByKey[key];
            members.Add(info with { FleetIds = [.. fleetIds] });
        }

        var hostVoyages = new List<HostFleetVoyageInfo>();
        if (voyages is not null)
        {
            foreach (var binding in voyages.Bindings)
            {
                hostVoyages.Add(MapVoyage(binding, voyages, risks));
            }
        }

        var hostAlerts = new List<HostFleetAlertInfo>(alerts.Count);
        foreach (var alert in alerts)
        {
            hostAlerts.Add(MapAlert(alert));
        }

        return new HostFleetSnapshot
        {
            UpdatedAt = now,
            Fleets = fleets,
            Members = members,
            Voyages = hostVoyages,
            Alerts = hostAlerts,
        };
    }

    private static HostFleetSnapshot Compute(Parts parts)
    {
        var now = parts.Fleets.Time.GetUtcNow();
        var snapshots = parts.Fleets.GetSnapshots(parts.Tracker(), now);
        var alerts = parts.Alerts?.Invoke() ?? [];
        return Compute(snapshots, parts.Voyages, parts.Risks, alerts, now, parts.Compliance);
    }

    private static HostFleetMemberInfo MapMember(
        FleetMemberSnapshot member,
        IReadOnlyList<string> fleetIds,
        IWatchCompliance? compliance)
    {
        double? latitude = null;
        double? longitude = null;
        double? cog = null;
        double? sog = null;
        double? heading = null;

        if (member.TrackedTarget is { } target)
        {
            latitude = target.LastPosition.Latitude;
            longitude = target.LastPosition.Longitude;
            cog = target.CourseOverGround?.TotalDegrees;
            sog = target.SpeedOverGround?.TotalKnots;
            heading = target.Heading?.TotalDegrees;
        }
        else if (member.LastKnown is { } lastKnown)
        {
            latitude = lastKnown.Position.Latitude;
            longitude = lastKnown.Position.Longitude;
            cog = lastKnown.CourseOverGround?.TotalDegrees;
            sog = lastKnown.SpeedOverGround?.TotalKnots;
            heading = lastKnown.Heading?.TotalDegrees;
        }

        var boundMmsi = member.BoundMmsi ?? member.Profile.BoundMmsi ?? member.Profile.Key.Mmsi;
        HostFleetLiveUkcInfo? liveUkc = null;
        if (boundMmsi is { } mmsi && compliance?.GetLiveUkc(TargetId.ForMmsi(mmsi)) is { } assessment)
        {
            liveUkc = MapLiveUkc(assessment);
        }

        return new HostFleetMemberInfo
        {
            VesselKey = member.Profile.Key.Value,
            FleetIds = fleetIds,
            Imo = member.Profile.Imo?.Value,
            Mmsi = boundMmsi,
            Name = member.Profile.Name,
            CallSign = member.Profile.CallSign,
            Presence = member.Presence switch
            {
                FleetVesselPresence.Live => HostFleetPresence.Live,
                FleetVesselPresence.Stale => HostFleetPresence.Stale,
                FleetVesselPresence.Silent => HostFleetPresence.Silent,
                FleetVesselPresence.Unheard => HostFleetPresence.Unheard,
                _ => HostFleetPresence.Unknown,
            },
            LastSeenAt = member.LastSeenAt,
            SilenceDuration = member.SilenceDuration,
            Latitude = latitude,
            Longitude = longitude,
            CourseOverGroundDegrees = cog,
            SpeedOverGroundKnots = sog,
            HeadingDegrees = heading,
            ProfileDraftMetres = member.Profile.Draft?.TotalMetres,
            ReportedDraughtMetres = member.ReportedDraught?.TotalMetres,
            HasDraftDiscrepancy = member.HasDraftDiscrepancy,
            DraftDiscrepancyMetres = member.DraftDiscrepancy?.TotalMetres,
            LiveUkc = liveUkc,
        };
    }

    private static HostFleetLiveUkcInfo MapLiveUkc(LiveUkcAssessment assessment)
    {
        LiveUkcFinding? worstUkcBreach = null;
        LiveUkcFinding? worstGrounding = null;
        for (var i = 0; i < assessment.Findings.Count; i++)
        {
            var finding = assessment.Findings[i];
            if (worstUkcBreach is null
                && finding.Kind is LiveUkcFindingKind.UnderHullUkcBreach or LiveUkcFindingKind.LookAheadUkcBreach)
            {
                worstUkcBreach = finding;
            }
            else if (worstGrounding is null
                && finding.Kind is LiveUkcFindingKind.LookAheadLand or LiveUkcFindingKind.LookAheadHazard or LiveUkcFindingKind.LookAheadSafetyContour)
            {
                worstGrounding = finding;
            }
        }

        var controllingFinding = assessment.Findings.Count > 0 ? assessment.Findings[0] : null;
        var basis = controllingFinding?.Basis ?? assessment.UnderHull.Basis;
        var waterDepth = controllingFinding?.WaterDepth ?? assessment.WorstCorridorSample?.WaterDepth ?? assessment.UnderHull.WaterDepth;
        var ttr = worstGrounding?.TimeToReach ?? worstUkcBreach?.TimeToReach ?? controllingFinding?.TimeToReach;

        return new HostFleetLiveUkcInfo
        {
            UnderHullUkcMetres = assessment.UnderHull.Clearance?.TotalMetres,
            MinimumLookAheadUkcMetres = assessment.MinimumCorridorClearance?.TotalMetres,
            RequiredUkcMetres = assessment.EffectiveRequiredUkc.TotalMetres,
            WaterDepthMetres = waterDepth?.TotalMetres,
            DepthBasis = WatchComplianceService.FormatDepthBasis(basis),
            IsUkcBreach = worstUkcBreach is not null,
            IsGroundingAhead = worstGrounding is not null,
            TimeToReach = ttr,
            HazardSummary = controllingFinding?.Summary,
            EvaluatedAt = assessment.EvaluatedAt,
        };
    }

    private static HostFleetVoyageInfo MapVoyage(VoyageBinding binding, VoyageBindingService voyages, VoyageRiskService? risks)
    {
        var route = voyages.RouteOf(binding.Vessel);
        var assessment = voyages.AssessmentOf(binding.Vessel);
        var risk = risks?.RiskOf(binding.Vessel);
        var riskError = risks?.ErrorOf(binding.Vessel);
        var riskSummary = risks?.SummaryOf(binding.Vessel);

        var verdict = HostFleetRiskLevel.Unknown;
        var newRisks = 0;
        var totalRisks = 0;
        if (riskError is not null)
        {
            verdict = HostFleetRiskLevel.Failed;
        }
        else if (risk is not null)
        {
            verdict = risk.Delta.CurrentVerdict.Kind switch
            {
                RouteCheckVerdictKind.Clear => HostFleetRiskLevel.Clear,
                RouteCheckVerdictKind.Check => HostFleetRiskLevel.Check,
                RouteCheckVerdictKind.WaterLevelEndsBeforeArrival => HostFleetRiskLevel.WaterLevelEndsBeforeArrival,
                RouteCheckVerdictKind.MustReview => HostFleetRiskLevel.MustReview,
                _ => HostFleetRiskLevel.Unknown,
            };
            newRisks = risk.Delta.Added.Count(f => f.Group != RouteFindingGroup.Info)
                + risk.Delta.Worsened.Count(w => w.Current.Group != RouteFindingGroup.Info);
            totalRisks = risk.Delta.CurrentReport.Findings.Count(f => f.Group != RouteFindingGroup.Info);
        }

        return new HostFleetVoyageInfo
        {
            VesselKey = binding.Vessel.Value,
            VoyageId = assessment?.VoyageId ?? route?.Id ?? binding.RouteId,
            RouteId = route?.Id ?? binding.RouteId,
            RouteName = route?.Name ?? assessment?.RouteName ?? binding.RouteName,
            Status = assessment?.Status switch
            {
                VoyageStatus.BeforeStart => HostFleetVoyagePhase.BeforeStart,
                VoyageStatus.OnTrack => HostFleetVoyagePhase.OnTrack,
                VoyageStatus.OffTrack => HostFleetVoyagePhase.OffTrack,
                VoyageStatus.Diverted => HostFleetVoyagePhase.Diverted,
                VoyageStatus.Arrived => HostFleetVoyagePhase.Arrived,
                VoyageStatus.SignalLost => HostFleetVoyagePhase.SignalLost,
                _ => HostFleetVoyagePhase.Unknown,
            },
            NextWaypointIndex = assessment?.NextWaypointIndex,
            CrossTrackMetres = assessment?.CrossTrack.TotalMetres,
            ActiveCrossTrackLimitMetres = assessment?.ActiveCrossTrackLimit.TotalMetres,
            DistanceToGoMetres = assessment?.DistanceToGo.TotalMetres,
            TotalRouteDistanceMetres = assessment?.TotalRouteDistance.TotalMetres,
            ProgressFraction = assessment?.ProgressFraction,
            EstimatedArrival = assessment?.EstimatedArrival,
            PlannedArrival = assessment?.PlannedArrival,
            ScheduleVariance = assessment?.ScheduleVariance,
            IsScheduleDelayed = assessment?.IsScheduleDelayed ?? false,
            RiskVerdict = verdict,
            NewRiskCount = newRisks,
            TotalRiskCount = totalRisks,
            RiskSummary = riskSummary?.Text,
        };
    }

    private static HostFleetAlertInfo MapAlert(FleetAlert alert) => new()
    {
        AlertId = alert.AlertId,
        VesselKey = alert.VesselKey.Value,
        VesselName = alert.VesselName,
        FleetIds = [.. alert.FleetIds],
        Kind = alert.Kind switch
        {
            FleetAlertKind.VoyageDiverted => HostFleetAlertCategory.VoyageDiverted,
            FleetAlertKind.VoyageOffTrack => HostFleetAlertCategory.VoyageOffTrack,
            FleetAlertKind.VoyageSignalLost => HostFleetAlertCategory.VoyageSignalLost,
            FleetAlertKind.VoyageRiskAdded => HostFleetAlertCategory.VoyageRiskAdded,
            FleetAlertKind.VoyageRiskWorsened => HostFleetAlertCategory.VoyageRiskWorsened,
            FleetAlertKind.MmsiRebound => HostFleetAlertCategory.MmsiRebound,
            FleetAlertKind.VoyageDelayed => HostFleetAlertCategory.VoyageDelayed,
            FleetAlertKind.DraftDiscrepancy => HostFleetAlertCategory.DraftDiscrepancy,
            FleetAlertKind.VesselSilent => HostFleetAlertCategory.VesselSilent,
            FleetAlertKind.VoyageArrived => HostFleetAlertCategory.VoyageArrived,
            FleetAlertKind.UkcBreach => HostFleetAlertCategory.UkcBreach,
            FleetAlertKind.GroundingAhead => HostFleetAlertCategory.GroundingAhead,
            _ => HostFleetAlertCategory.Unknown,
        },
        Severity = alert.Severity switch
        {
            FleetAlertSeverity.Info => HostFleetAlertUrgency.Info,
            FleetAlertSeverity.Warning => HostFleetAlertUrgency.Warning,
            FleetAlertSeverity.Critical => HostFleetAlertUrgency.Critical,
            _ => HostFleetAlertUrgency.Unknown,
        },
        State = alert.State switch
        {
            FleetAlertState.New => HostFleetAlertLifecycle.New,
            FleetAlertState.Acknowledged => HostFleetAlertLifecycle.Acknowledged,
            FleetAlertState.Muted => HostFleetAlertLifecycle.Muted,
            _ => HostFleetAlertLifecycle.Unknown,
        },
        Title = alert.Title,
        Summary = alert.Summary,
        Latitude = alert.Position?.Latitude,
        Longitude = alert.Position?.Longitude,
        RouteId = alert.RouteId,
        RouteName = alert.RouteName,
        RaisedAt = alert.RaisedAt,
        UpdatedAt = alert.UpdatedAt,
        AcknowledgedAt = alert.AcknowledgedAt,
        MutedUntil = alert.MutedUntil,
    };

    private void EnsureStarted()
    {
        if (_current is not null)
        {
            return;
        }

        _invoke(() =>
        {
            if (_current is not null)
            {
                return;
            }

            var parts = _parts.Value;
            parts.Fleets.Changed += OnSourceChanged;
            parts.Fleets.VesselBindingChanged += OnSourceChanged;
            if (parts.Voyages is { } voyages)
            {
                voyages.Changed += OnSourceChanged;
            }

            if (parts.Risks is { } risks)
            {
                risks.Changed += OnSourceChanged;
            }

            if (parts.AisSession is { } aisSession)
            {
                aisSession.CurrentChanged += OnAisSessionChanged;
                AttachAis(aisSession.Current);
            }

            if (parts.Compliance is { } compliance)
            {
                compliance.Changed += OnSourceChanged;
            }

            parts.SubscribeAlerts?.Invoke(OnSourceChanged);
            _current = Compute(parts);
        });
    }

    private void OnSourceChanged(object? sender, EventArgs e) => Refresh();

    private void OnAisSessionChanged(object? sender, EventArgs e)
    {
        AttachAis(_parts.Value.AisSession?.Current);
        Refresh();
    }

    private void OnAisFeaturesChanged(object? sender, DynamicFeaturesChanged e) => Refresh();

    private void AttachAis(AggregatedAisFeatureSource? next)
    {
        lock (_gate)
        {
            if (ReferenceEquals(_attachedAis, next))
            {
                return;
            }

            if (_attachedAis is { } previous)
            {
                previous.Changed -= OnAisFeaturesChanged;
            }

            _attachedAis = next;
            if (next is not null)
            {
                next.Changed += OnAisFeaturesChanged;
            }
        }
    }

    private static bool Same(HostFleetSnapshot? a, HostFleetSnapshot b)
    {
        if (a is null)
        {
            return false;
        }

        if (a.Fleets.Count != b.Fleets.Count
            || a.Members.Count != b.Members.Count
            || a.Voyages.Count != b.Voyages.Count
            || a.Alerts.Count != b.Alerts.Count)
        {
            return false;
        }

        if (!a.Fleets.SequenceEqual(b.Fleets) || !a.Voyages.SequenceEqual(b.Voyages))
        {
            return false;
        }

        for (var i = 0; i < a.Members.Count; i++)
        {
            var left = a.Members[i];
            var right = b.Members[i];
            if ((left with { FleetIds = [] }) != (right with { FleetIds = [] })
                || !left.FleetIds.SequenceEqual(right.FleetIds, StringComparer.Ordinal))
            {
                return false;
            }
        }

        for (var i = 0; i < a.Alerts.Count; i++)
        {
            var left = a.Alerts[i];
            var right = b.Alerts[i];
            if ((left with { FleetIds = [] }) != (right with { FleetIds = [] })
                || !left.FleetIds.SequenceEqual(right.FleetIds, StringComparer.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private sealed record Parts(
        FleetState Fleets,
        VoyageBindingService? Voyages,
        VoyageRiskService? Risks,
        AisLayerSession? AisSession,
        Func<TargetTracker?> Tracker,
        Func<IReadOnlyList<FleetAlert>>? Alerts,
        Action<EventHandler>? SubscribeAlerts,
        IWatchCompliance? Compliance);
}
