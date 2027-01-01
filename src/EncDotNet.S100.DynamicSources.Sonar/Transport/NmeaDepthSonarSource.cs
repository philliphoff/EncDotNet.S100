using System.Runtime.CompilerServices;
using EncDotNet.S100.Core;
using EncDotNet.S100.Nmea;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EncDotNet.S100.DynamicSources.Sonar.Transport;

/// <summary>
/// An echo sounder on an NMEA 0183 input, read with <see cref="NmeaDepthDecoder"/>.
/// </summary>
/// <remarks>
/// Take the lines from an <see cref="NmeaLineHub"/> to share one connection with
/// AIS and position. They're taken as live and timed on arrival, so don't pass
/// a recorded NMEA file: its depths would be placed where the vessel is now.
/// </remarks>
public sealed class NmeaDepthSonarSource : ISonarSource
{
    private readonly INmeaLineSource _lines;
    private readonly TimeProvider _time;
    private readonly SonarReconnectOptions _options;
    private readonly ILogger _logger;

    /// <summary>Creates a source.</summary>
    /// <param name="id">The source's id.</param>
    /// <param name="displayName">The name to show.</param>
    /// <param name="lines">The NMEA 0183 input.</param>
    /// <param name="timeProvider">The clock arrivals and waits run on.</param>
    /// <param name="options">The waits between reconnections; <c>null</c> for the defaults.</param>
    /// <param name="logger">Receives connection failures and the first rejected line.</param>
    public NmeaDepthSonarSource(
        string id,
        string displayName,
        INmeaLineSource lines,
        TimeProvider timeProvider,
        SonarReconnectOptions? options = null,
        ILogger<NmeaDepthSonarSource>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(timeProvider);
        Metadata = new SonarSourceMetadata { Id = id, DisplayName = displayName, Kind = DynamicSourceKind.Live };
        _lines = lines;
        _time = timeProvider;
        _options = options ?? new SonarReconnectOptions();
        _options.Validate(nameof(options));
        _logger = logger ?? NullLogger<NmeaDepthSonarSource>.Instance;
    }

    /// <inheritdoc />
    public SonarSourceMetadata Metadata { get; }

    /// <inheritdoc />
    public ISonarSubscription Subscribe() => new Subscription(this);

    private sealed class Subscription(NmeaDepthSonarSource source)
        : ReconnectingSonarSubscription(source._lines.Description, reconnects: true, source._options, source._time, source._logger)
    {
        private readonly NmeaDepthDecoder _decoder = new();

        protected override async IAsyncEnumerable<IReadOnlyList<DecodedSonarPing>> ReadMessagesAsync([EnumeratorCancellation] CancellationToken cancellationToken)
        {
            var lines = source._lines is INmeaConnectionSource connection
                ? connection.ReadLinesAsync(OnConnectionChanged, cancellationToken)
                : source._lines.ReadLinesAsync(cancellationToken);
            await foreach (var line in lines.ConfigureAwait(false))
            {
                // Also for an input that doesn't report its connection.
                SetState(SonarConnectionState.Connected, null);
                var pings = new List<DecodedSonarPing>();
                CountMessage(_decoder.TryDecodeLine(line, source._time.GetUtcNow(), pings));
                yield return pings;
            }
        }

        // A TCP input reconnects by itself, so its failures only show here.
        private void OnConnectionChanged(NmeaConnectionChange change)
        {
            if (change.IsOpen)
            {
                SetState(SonarConnectionState.Connected, null);
            }
            else
            {
                SetState(SonarConnectionState.Waiting, change.Error ?? new CodedError(ConnectionErrors.Failed).WithDetail("The connection was closed."));
            }
        }
    }
}
