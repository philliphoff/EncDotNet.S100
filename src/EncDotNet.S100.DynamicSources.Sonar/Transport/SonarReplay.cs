using Microsoft.Extensions.Logging;

namespace EncDotNet.S100.DynamicSources.Sonar.Transport;

/// <summary>
/// A capture ready to replay at its recorded pace through a
/// <see cref="SonarIngestPipeline"/>, with its times moved so the first ping is
/// now and the swath ages as a live one does.
/// </summary>
/// <remarks>
/// The depths were measured at <see cref="RecordedUtc"/>. To reduce them to chart
/// datum, use the water level then: subtract <see cref="TimeOffset"/> from the
/// current time.
/// </remarks>
public sealed class SonarReplay
{
    private SonarReplay(ISonarSource source, SonarPoseHistory poses, DateTimeOffset recordedUtc, TimeSpan timeOffset)
    {
        Source = source;
        Poses = poses;
        RecordedUtc = recordedUtc;
        TimeOffset = timeOffset;
    }

    /// <summary>The recorded pings.</summary>
    public ISonarSource Source { get; }

    /// <summary>The recorded motion of the vessel, moved by <see cref="TimeOffset"/>.</summary>
    public SonarPoseHistory Poses { get; }

    /// <summary>When the first message was recorded.</summary>
    public DateTimeOffset RecordedUtc { get; }

    /// <summary>
    /// What was added to the recorded times. Pass it as
    /// <see cref="SonarIngestOptions.TimeOffset"/>, plus the sonar's clock
    /// correction if it has one.
    /// </summary>
    public TimeSpan TimeOffset { get; }

    /// <summary>Opens a capture, to be replayed from now.</summary>
    /// <param name="id">The source's id.</param>
    /// <param name="displayName">The name to show.</param>
    /// <param name="path">The capture file.</param>
    /// <param name="timeProvider">The clock to replay on.</param>
    /// <param name="createDecoder">
    /// Creates the decoder for the messages; <c>null</c> to tell
    /// <see cref="SonarPingFrame"/> from NMEA 0183 by the first one.
    /// </param>
    /// <param name="poseOptions">The limits for the recorded motion; <c>null</c> for the defaults.</param>
    /// <param name="logger">Receives the first rejected message.</param>
    /// <param name="cancellationToken">Cancels the opening.</param>
    /// <returns>The replay.</returns>
    /// <exception cref="InvalidDataException">The file isn't a capture, has no sonar messages, or its protocol isn't recognized.</exception>
    public static async Task<SonarReplay> OpenAsync(
        string id,
        string displayName,
        string path,
        TimeProvider timeProvider,
        Func<ISonarPacketDecoder>? createDecoder = null,
        SonarPoseHistoryOptions? poseOptions = null,
        ILogger<PacketSonarSource>? logger = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(timeProvider);
        SonarCapture.Record? first = null;
        await foreach (var record in SonarCapture.ReadRecordsAsync(path, null, cancellationToken).ConfigureAwait(false))
        {
            if (record.Kind == SonarCaptureKind.Packet)
            {
                first = record;
                break;
            }
        }

        if (first is not { } start)
        {
            throw new InvalidDataException($"{path} has no sonar messages.");
        }

        createDecoder ??= Recognize(start.Payload)
            ?? throw new InvalidDataException($"{path} has messages of an unknown protocol.");

        var offset = timeProvider.GetUtcNow() - start.TimestampUtc;
        var poses = await SonarCapture.ReadPosesAsync(path, offset, poseOptions, cancellationToken).ConfigureAwait(false);
        var source = new PacketSonarSource(
            new SonarSourceMetadata { Id = id, DisplayName = displayName, Kind = DynamicSourceKind.Replayed },
            new SonarCaptureTransport(path, timeProvider),
            createDecoder,
            timeProvider,
            logger: logger);
        return new SonarReplay(source, poses, start.TimestampUtc, offset);
    }

    private static Func<ISonarPacketDecoder>? Recognize(ReadOnlySpan<byte> payload)
    {
        if (SonarPingFrame.IsFrame(payload))
        {
            return static () => new SonarPingFrame();
        }

        return payload.TrimStart("\r\n "u8) is [(byte)'$' or (byte)'!', ..] ? static () => new NmeaDepthDecoder() : null;
    }
}
