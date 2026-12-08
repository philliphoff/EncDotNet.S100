using EncDotNet.S100.Core;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.DynamicSources;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Portrayals.Application;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using EncDotNet.S100.Viewer.Services.Sources;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

/// <summary>
/// Single aggregated AIS map layer for SoundCharts: fuses built-in AIS
/// providers (aisstream.io, local NMEA 0183 <c>!AIVDM</c>/<c>!AIVDO</c>) and
/// any dynamically registered add-in providers from
/// <see cref="AisProviderRegistry"/> into one
/// <see cref="AggregatedAisFeatureSource"/> backed by
/// <see cref="TargetTracker"/>, wrapped in
/// <see cref="ExcludingAisFeatureSource"/> for pirate mode.
/// </summary>
internal static class AisSource
{
    /// <summary>The registration id.</summary>
    public const string Id = S100Sources.AisStreamId;

    /// <summary>
    /// The registration, with defaults from the key and threshold
    /// <paramref name="settings"/> held before slice 9b, plus any external
    /// providers registered in <paramref name="providerRegistry"/>.
    /// </summary>
    /// <param name="settings">SoundCharts' settings.</param>
    /// <param name="providerRegistry">Optional dynamic AIS provider registry (for gRPC add-ins).</param>
    public static SourceRegistration Registration(ViewerSettings settings, AisProviderRegistry? providerRegistry = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var defaults = LegacyOptions(settings);
        return S100Sources.AisRegistration(defaults) with
        {
            DisplayName = Strings.Ais_SourceName,
            Description = Strings.Ais_SourceDescription,
            Create = context => Create(context, context.GetOptions(defaults), providerRegistry),
        };
    }

    /// <summary>The key and threshold Settings › Vessels held before slice 9b, as options.</summary>
    /// <param name="settings">SoundCharts' settings.</param>
    internal static AisFeedOptions LegacyOptions(ViewerSettings settings)
    {
        var overlay = settings.AisOverlay;
        return new AisFeedOptions
        {
            ApiKey = string.IsNullOrWhiteSpace(overlay?.ApiKey) ? null : overlay.ApiKey,
            ActivationSpanDegrees = overlay is null
                ? AisFeedOptions.DefaultActivationSpanDegrees
                : overlay.ActivationViewportSpanDegrees ?? 0,
        };
    }

    private static IDatasetProcessor Create(
        SourceCreationContext context,
        AisFeedOptions options,
        AisProviderRegistry? providerRegistry)
    {
        var externalProviders = providerRegistry?.Providers;
        var hasKey = context.ResolveSecret(options.ApiKey, AisFeedOptions.KeyEnvironmentVariable) is not null;
        var hasNmea = !string.IsNullOrWhiteSpace(options.NmeaInput)
            || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(AisFeedOptions.NmeaInputEnvironmentVariable));
        var hasExternal = externalProviders is { Count: > 0 };

        if (!hasKey && !hasNmea && !hasExternal)
        {
            throw new InvalidOperationException(string.Format(
                System.Globalization.CultureInfo.CurrentCulture,
                Strings.Ais_KeyNeededFormat,
                AisFeedOptions.KeyEnvironmentVariable));
        }

        var aggregate = S100Sources.CreateAggregatedAisSource(
            context,
            options,
            externalProviders,
            deferSubscription: true);
        // Pirate mode hides the target own-ship impersonates (PirateModeController).
        var excluding = new ExcludingAisFeatureSource(aggregate);
        return new DynamicSourceProcessor(
            excluding,
            VesselPortrayal.Ais,
            new SpecRef(SpecName.Ais, default),
            ownsSource: true,
            timeProvider: context.TimeProvider);
    }

    /// <summary>The loaded entry's AIS source, or <see langword="null"/> for another processor.</summary>
    public static ExcludingAisFeatureSource? SourceOf(IDatasetProcessor processor) =>
        processor is DynamicSourceProcessor { Source: ExcludingAisFeatureSource excluding } ? excluding : null;
}

/// <summary>
/// Pirate mode, the vessel list, dynamic AIS provider hot-plugging, periodic
/// lifecycle sweeps, and own-ship cross-tracking follow the loaded AIS entry:
/// they attach to its source while it's loaded and let go when it's removed.
/// </summary>
internal sealed class AisHostExtension : ISourceHostExtension
{
    private static readonly TimeSpan SweepInterval = TimeSpan.FromSeconds(5);

    private readonly PirateModeController? _pirateMode;
    private readonly Func<VesselListViewModel?> _vesselList;
    private readonly Action<bool>? _aisLoadedChanged;
    private readonly AisProviderRegistry? _providerRegistry;
    private readonly IOwnShipPositionProvider? _ownShip;
    private readonly IOwnShipVesselGeometryProvider? _ownShipGeometry;
    private readonly Func<bool> _followOwnShip;
    private readonly TimeProvider _timeProvider;
    private readonly AisLayerSession? _session;
    private readonly List<Attachment> _attachments = [];

    /// <summary>Creates the AIS host extension.</summary>
    public AisHostExtension(
        PirateModeController? pirateMode,
        Func<VesselListViewModel?> vesselList,
        Action<bool>? aisLoadedChanged = null,
        AisProviderRegistry? providerRegistry = null,
        IOwnShipPositionProvider? ownShip = null,
        IOwnShipVesselGeometryProvider? ownShipGeometry = null,
        Func<bool>? followOwnShip = null,
        TimeProvider? timeProvider = null,
        AisLayerSession? session = null)
    {
        _session = session;
        _pirateMode = pirateMode;
        _vesselList = vesselList;
        _aisLoadedChanged = aisLoadedChanged;
        _providerRegistry = providerRegistry;
        _ownShip = ownShip;
        _ownShipGeometry = ownShipGeometry;
        _followOwnShip = followOwnShip ?? (static () => true);
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public string SourceId => AisSource.Id;

    /// <inheritdoc />
    public IDisposable? Attach(DatasetEntry entry, IDatasetProcessor processor)
    {
        if (AisSource.SourceOf(processor) is not { } source)
        {
            return null;
        }

        _pirateMode?.AttachAis(source);
        _vesselList()?.SetAisSource(source, source.Inner);
        _aisLoadedChanged?.Invoke(true);

        var aggregate = source.Inner as AggregatedAisFeatureSource;
        _providerRegistry?.AttachAggregate(aggregate);
        if (aggregate is not null)
        {
            _session?.Attach(aggregate);
        }

        var attachment = new Attachment(this, aggregate);
        lock (_attachments)
        {
            _attachments.Add(attachment);
        }

        attachment.Start();
        return attachment;
    }

    /// <summary>Re-forwards the current own-ship fix after own-ship visibility changes.</summary>
    public void RefreshOwnShip()
    {
        Attachment[] snapshot;
        lock (_attachments)
        {
            snapshot = [.. _attachments];
        }

        foreach (var attachment in snapshot)
        {
            attachment.ForwardOwnShip(_ownShip?.Current);
        }
    }

    private EncounterParticipant? BuildOwnShipParticipant(OwnShipPosition? fix)
    {
        if (fix is null || !_followOwnShip())
        {
            return null;
        }

        return new EncounterParticipant
        {
            Id = TargetId.OwnShip,
            Position = new GeoPosition(fix.Latitude, fix.Longitude),
            CourseOverGround = fix.CourseOverGround,
            Heading = fix.Heading,
            SpeedOverGround = fix.SpeedOverGround,
            VesselGeometry = _ownShipGeometry?.Current,
        };
    }

    private sealed class Attachment(AisHostExtension owner, AggregatedAisFeatureSource? aggregate) : IDisposable
    {
        private ITimer? _sweepTimer;
        private int _disposed;

        public void Start()
        {
            if (aggregate is null)
            {
                return;
            }

            if (owner._ownShip is not null)
            {
                owner._ownShip.Updated += OnOwnShipUpdated;
                ForwardOwnShip(owner._ownShip.Current);
            }

            _sweepTimer = owner._timeProvider.CreateTimer(OnSweepTick, null, SweepInterval, SweepInterval);
        }

        public void ForwardOwnShip(OwnShipPosition? fix)
        {
            if (aggregate is null || Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            try
            {
                aggregate.UpdateOwnShip(owner.BuildOwnShipParticipant(fix));
            }
            catch (ObjectDisposedException)
            {
                // The source was unloaded concurrently.
            }
        }

        private void OnOwnShipUpdated(object? sender, OwnShipPosition fix) => ForwardOwnShip(fix);

        private void OnSweepTick(object? state)
        {
            if (aggregate is null || Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            try
            {
                aggregate.Sweep();
            }
            catch (ObjectDisposedException)
            {
                // The source was unloaded concurrently.
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            _sweepTimer?.Dispose();
            _sweepTimer = null;

            if (owner._ownShip is not null)
            {
                owner._ownShip.Updated -= OnOwnShipUpdated;
            }

            if (aggregate is not null)
            {
                owner._session?.Detach(aggregate);
            }

            owner._providerRegistry?.AttachAggregate(null);
            owner._pirateMode?.AttachAis(null);
            owner._vesselList()?.SetAisSource(null, null);
            owner._aisLoadedChanged?.Invoke(false);

            lock (owner._attachments)
            {
                owner._attachments.Remove(this);
            }
        }
    }
}
