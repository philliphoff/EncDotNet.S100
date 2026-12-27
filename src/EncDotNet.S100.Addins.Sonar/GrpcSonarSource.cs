using System.Runtime.CompilerServices;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.Sonar.V1;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Sonar;
using EncDotNet.S100.DynamicSources.Sonar.Transport;
using EncDotNet.S100.Quantities;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EncDotNet.S100.Addins.Sonar;

/// <summary>
/// A sonar whose pings come from a <c>sonar.provider.v1</c> service: an add-in
/// in its own process, or an endpoint on another computer.
/// </summary>
/// <remarks>
/// A service that says its pings are made up is read only when
/// <see cref="Metadata"/> has <see cref="DynamicSourceKind.Simulated"/>, and one
/// that says they're real only when it has <see cref="DynamicSourceKind.Live"/>.
/// Otherwise the reading fails before its first ping, so made-up depths can't
/// be taken for real ones.
/// </remarks>
public sealed class GrpcSonarSource : ISonarSource
{
    private readonly Func<Connection> _createConnection;
    private readonly Action<SonarProviderCapabilities>? _onCapabilities;
    private readonly TimeProvider _time;
    private readonly SonarReconnectOptions _options;
    private readonly ILogger _logger;

    private GrpcSonarSource(
        SonarSourceMetadata metadata,
        Func<Connection> createConnection,
        TimeProvider timeProvider,
        Action<SonarProviderCapabilities>? onCapabilities,
        SonarReconnectOptions? options,
        ILogger<GrpcSonarSource>? logger)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(timeProvider);
        if (metadata.Kind == DynamicSourceKind.Replayed)
        {
            throw new ArgumentException("A service's pings can't be a recording.", nameof(metadata));
        }

        Metadata = metadata;
        _createConnection = createConnection;
        _time = timeProvider;
        _onCapabilities = onCapabilities;
        _options = options ?? new SonarReconnectOptions();
        _logger = logger ?? NullLogger<GrpcSonarSource>.Instance;
    }

    /// <inheritdoc />
    public SonarSourceMetadata Metadata { get; }

    /// <summary>
    /// A local add-in. Its process is started when the pings are first read, if
    /// the user has allowed it, and can be shared with its other capabilities.
    /// </summary>
    /// <param name="addins">The add-ins.</param>
    /// <param name="addinId">The add-in's id.</param>
    /// <param name="metadata">What the source is.</param>
    /// <param name="resolveConfig">Gives the options to send, from the add-in's manifest. Called at each connection.</param>
    /// <param name="timeProvider">The clock the waits run on.</param>
    /// <param name="onCapabilities">Receives the sonar's description at each connection, on a background thread.</param>
    /// <param name="options">The waits between reconnections; <c>null</c> for the defaults.</param>
    /// <param name="logger">Receives failures and the first rejected ping.</param>
    /// <returns>The source.</returns>
    public static GrpcSonarSource ForAddin(
        AddinHostManager addins,
        string addinId,
        SonarSourceMetadata metadata,
        Func<AddinManifestFile, IReadOnlyDictionary<string, string>> resolveConfig,
        TimeProvider timeProvider,
        Action<SonarProviderCapabilities>? onCapabilities = null,
        SonarReconnectOptions? options = null,
        ILogger<GrpcSonarSource>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(addins);
        ArgumentException.ThrowIfNullOrWhiteSpace(addinId);
        ArgumentNullException.ThrowIfNull(resolveConfig);
        return new GrpcSonarSource(metadata, () => new AddinConnection(addins, addinId, resolveConfig), timeProvider, onCapabilities, options, logger);
    }

    /// <summary>A service at an address.</summary>
    /// <param name="address">An address that <see cref="AddinChannelFactory.IsAllowedRemoteAddress"/> accepts.</param>
    /// <param name="metadata">What the source is.</param>
    /// <param name="config">The options to send, with any secrets resolved.</param>
    /// <param name="timeProvider">The clock the waits run on.</param>
    /// <param name="onCapabilities">Receives the sonar's description at each connection, on a background thread.</param>
    /// <param name="options">The waits between reconnections; <c>null</c> for the defaults.</param>
    /// <param name="logger">Receives failures and the first rejected ping.</param>
    /// <returns>The source.</returns>
    public static GrpcSonarSource ForEndpoint(
        Uri address,
        SonarSourceMetadata metadata,
        IReadOnlyDictionary<string, string> config,
        TimeProvider timeProvider,
        Action<SonarProviderCapabilities>? onCapabilities = null,
        SonarReconnectOptions? options = null,
        ILogger<GrpcSonarSource>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(address);
        ArgumentNullException.ThrowIfNull(config);
        if (!AddinChannelFactory.IsAllowedRemoteAddress(address))
        {
            throw new ArgumentException("The address must use https, unless it's on this computer.", nameof(address));
        }

        return new GrpcSonarSource(metadata, () => new EndpointConnection(address, config), timeProvider, onCapabilities, options, logger);
    }

    /// <inheritdoc />
    public ISonarSubscription Subscribe() => new Subscription(this);

    /// <summary>Reads a ping, or gives <c>null</c> when it makes no sense.</summary>
    internal static DecodedSonarPing? Decode(SonarPingProto ping, bool isMotionCompensated)
    {
        var count = ping.ForwardMetres.Count;
        if (ping.StarboardMetres.Count != count
            || ping.DepthMetres.Count != count
            || !IsOptional(ping.UncertaintyMetres.Count)
            || !IsOptional(ping.Confidence.Count)
            || !IsOptional(ping.IsInWaterTarget.Count)
            || !float.IsFinite(ping.MaxRangeMetres) || ping.MaxRangeMetres <= 0
            || !(ping.SectorWidthDeg is > 0 and <= 360)
            || ping.TimestampUnixUs <= 0
            || ping.TimestampUnixUs > (DateTimeOffset.MaxValue - DateTimeOffset.UnixEpoch).Ticks / TimeSpan.TicksPerMicrosecond)
        {
            return null;
        }

        var returns = new List<SonarBeamReturn>(count);
        for (var i = 0; i < count; i++)
        {
            var (forward, starboard, depth) = (ping.ForwardMetres[i], ping.StarboardMetres[i], ping.DepthMetres[i]);
            var confidence = ping.Confidence.Count == 0 ? 1 : ping.Confidence[i];
            if (float.IsFinite(forward) && float.IsFinite(starboard) && float.IsFinite(depth) && float.IsFinite(confidence))
            {
                returns.Add(new SonarBeamReturn(
                    forward,
                    starboard,
                    depth,
                    ping.UncertaintyMetres.Count == 0 ? float.NaN : ping.UncertaintyMetres[i],
                    confidence,
                    ping.IsInWaterTarget.Count != 0 && ping.IsInWaterTarget[i]));
            }
        }

        var motion = ping.Motion;
        var pitch = motion is { HasPitchDeg: true } ? motion.PitchDeg : (double?)null;
        var roll = motion is { HasRollDeg: true } ? motion.RollDeg : (double?)null;
        var heave = motion is { HasHeaveMetres: true } ? motion.HeaveMetres : (double?)null;
        if (pitch is { } p && !double.IsFinite(p) || roll is { } r && !double.IsFinite(r) || heave is { } h && !double.IsFinite(h))
        {
            return null;
        }

        // Level returns mustn't be levelled again, by the sonar's motion or own ship's.
        if (isMotionCompensated)
        {
            pitch = 0;
            roll = 0;
        }

        return new DecodedSonarPing(
            DateTimeOffset.UnixEpoch.AddTicks(ping.TimestampUnixUs * TimeSpan.TicksPerMicrosecond),
            ping.MaxRangeMetres,
            ping.SectorWidthDeg,
            returns)
        {
            Motion = pitch is null && roll is null && heave is null
                ? null
                : new SonarPingMotion(
                    pitch is { } pitchDegrees ? Angle.FromDegrees(pitchDegrees) : null,
                    roll is { } rollDegrees ? Angle.FromDegrees(rollDegrees) : null,
                    heave),
        };

        bool IsOptional(int length) => length == 0 || length == count;
    }

    internal static string ErrorText(Exception exception) => exception is RpcException rpc
        ? rpc.StatusCode == StatusCode.Unimplemented ? $"It doesn't offer {AddinCapabilities.SonarProviderV1}."
            : rpc.Status.DebugException is { } inner && rpc.StatusCode == StatusCode.Unavailable ? inner.GetBaseException().Message
            : rpc.Status.Detail is { Length: > 0 } detail ? detail : rpc.Message
        : exception.Message;

    private sealed class Subscription(GrpcSonarSource source)
        : ReconnectingSonarSubscription(source.Metadata.DisplayName, reconnects: true, source._options, source._time, source._logger)
    {
        private readonly Connection _connection = source._createConnection();

        protected override async IAsyncEnumerable<IReadOnlyList<DecodedSonarPing>> ReadMessagesAsync([EnumeratorCancellation] CancellationToken cancellationToken)
        {
            var (channel, config) = await _connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            var client = new SonarProvider.SonarProviderClient(channel);
            var capabilities = await client.GetCapabilitiesAsync(
                new GetSonarCapabilitiesRequest(), deadline: DateTime.UtcNow + SonarEndpointProbe.DefaultTimeout, cancellationToken: cancellationToken).ConfigureAwait(false);
            source._onCapabilities?.Invoke(capabilities);
            if (capabilities.IsSimulated != (source.Metadata.Kind == DynamicSourceKind.Simulated))
            {
                throw new InvalidOperationException(capabilities.IsSimulated
                    ? "Its soundings are made up, so they can't be used as a live sonar's."
                    : "Its soundings are real, so they can't be used as simulated ones.");
            }

            var request = new SonarSubscribeRequest();
            foreach (var (name, value) in config)
            {
                request.Config[name] = value;
            }

            using var call = client.Stream(request, cancellationToken: cancellationToken);
            var isStreaming = false;
            while (await call.ResponseStream.MoveNext(cancellationToken).ConfigureAwait(false))
            {
                var message = call.ResponseStream.Current;
                var state = message.Status?.State
                    ?? (message.Pings.Count > 0 && !isStreaming ? SonarStreamState.Streaming : SonarStreamState.Unknown);
                switch (state)
                {
                    case SonarStreamState.Connecting:
                        SetState(SonarConnectionState.Connecting, null);
                        break;
                    case SonarStreamState.Streaming:
                        SetState(SonarConnectionState.Connected, null);
                        break;
                    case SonarStreamState.Error:
                        SetState(SonarConnectionState.Waiting, message.Status is { Message: { Length: > 0 } text } ? text : "The add-in reported an error.");
                        break;
                }

                isStreaming = state == SonarStreamState.Streaming || (isStreaming && state == SonarStreamState.Unknown);
                var pings = new List<DecodedSonarPing>(message.Pings.Count);
                foreach (var ping in message.Pings)
                {
                    var decoded = Decode(ping, capabilities.IsMotionCompensated);
                    CountMessage(decoded is not null);
                    if (decoded is not null)
                    {
                        pings.Add(decoded);
                    }
                }

                yield return pings;
            }
        }

        protected override ValueTask CloseAsync() => _connection.DisposeAsync();

        protected override string Describe(Exception exception) => ErrorText(exception);
    }

    /// <summary>How one reading reaches its service.</summary>
    private abstract class Connection : IAsyncDisposable
    {
        /// <summary>Gives the channel and the options to send. Called again after a failure.</summary>
        public abstract Task<(GrpcChannel Channel, IReadOnlyDictionary<string, string> Config)> OpenAsync(CancellationToken cancellationToken);

        public abstract ValueTask DisposeAsync();
    }

    private sealed class EndpointConnection(Uri address, IReadOnlyDictionary<string, string> config) : Connection
    {
        private GrpcChannel? _channel;

        public override Task<(GrpcChannel Channel, IReadOnlyDictionary<string, string> Config)> OpenAsync(CancellationToken cancellationToken) =>
            Task.FromResult((_channel ??= AddinChannelFactory.CreateRemoteChannel(address), config));

        public override ValueTask DisposeAsync()
        {
            _channel?.Dispose();
            _channel = null;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class AddinConnection(
        AddinHostManager addins, string addinId, Func<AddinManifestFile, IReadOnlyDictionary<string, string>> resolveConfig) : Connection
    {
        private IAddinLease? _lease;

        public override async Task<(GrpcChannel Channel, IReadOnlyDictionary<string, string> Config)> OpenAsync(CancellationToken cancellationToken)
        {
            // The host starts a crashed add-in again by itself. Leasing it anew meanwhile
            // would take the process away from its other capabilities.
            if (_lease is { Host.Status: { State: OutOfProcAddinState.Restarting or OutOfProcAddinState.Starting } status })
            {
                throw new InvalidOperationException(status.Error ?? "The add-in is being started again.");
            }

            if (_lease is not { Host: { IsRunning: true, Channel: not null } })
            {
                await DisposeAsync().ConfigureAwait(false);
                _lease = await addins.AcquireAsync(addinId, AddinCapabilities.SonarProviderV1, cancellationToken).ConfigureAwait(false);
            }

            return (_lease.Host.Channel ?? _lease.Channel, resolveConfig(_lease.ManifestFile));
        }

        public override async ValueTask DisposeAsync()
        {
            if (_lease is { } lease)
            {
                _lease = null;
                await lease.DisposeAsync().ConfigureAwait(false);
            }
        }
    }
}
