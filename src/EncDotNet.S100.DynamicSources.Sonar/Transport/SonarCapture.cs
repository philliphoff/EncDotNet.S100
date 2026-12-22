using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.DynamicSources.Sonar.Transport;

/// <summary>
/// Writes a sonar's messages to a capture file exactly as they arrived, with
/// the vessel's motion beside them, for support, debugging and tests.
/// </summary>
/// <remarks>
/// The file is the magic <c>S1SC</c>, a version byte (1) and three zero bytes,
/// then records: kind (<c>u8</c>), UTC time in .NET ticks (<c>i64</c>), length
/// (<c>i32</c>) and that many bytes, all little-endian. A capture records the
/// vessel's track, so treat it as you would a voyage log. Every member is safe
/// to call from several threads at once.
/// </remarks>
public sealed class SonarCaptureWriter : IDisposable
{
    private readonly Lock _gate = new();
    private readonly Stream _stream;
    private readonly bool _leaveOpen;

    /// <summary>Starts a capture.</summary>
    /// <param name="stream">The stream to write to.</param>
    /// <param name="leaveOpen">Whether to leave the stream open when the writer is disposed.</param>
    public SonarCaptureWriter(Stream stream, bool leaveOpen = false)
    {
        ArgumentNullException.ThrowIfNull(stream);
        _stream = stream;
        _leaveOpen = leaveOpen;
        _stream.Write(SonarCapture.Header);
    }

    /// <summary>Writes a message from the sonar.</summary>
    /// <param name="packet">The message.</param>
    public void Write(SonarPacket packet) => Write(SonarCaptureKind.Packet, packet.ReceivedUtc, packet.Payload.Span);

    /// <summary>Writes a position fix.</summary>
    /// <param name="timestampUtc">The time of the fix.</param>
    /// <param name="position">The position.</param>
    /// <param name="speedOverGround">The speed over the ground, when known.</param>
    public void WritePosition(DateTimeOffset timestampUtc, GeoPosition position, Speed? speedOverGround = null) =>
        WriteValues(SonarCaptureKind.Position, timestampUtc, position.Latitude, position.Longitude, speedOverGround?.TotalMetresPerSecond ?? double.NaN);

    /// <summary>Writes a heading.</summary>
    /// <param name="timestampUtc">The time of the measurement.</param>
    /// <param name="trueHeading">The true heading.</param>
    public void WriteHeading(DateTimeOffset timestampUtc, Angle trueHeading) =>
        WriteValues(SonarCaptureKind.Heading, timestampUtc, trueHeading.TotalDegrees);

    /// <summary>Writes an attitude.</summary>
    /// <param name="timestampUtc">The time of the measurement.</param>
    /// <param name="pitch">The pitch, positive bow up.</param>
    /// <param name="roll">The roll, positive starboard down.</param>
    /// <param name="heaveMetres">The heave in metres, positive up.</param>
    public void WriteAttitude(DateTimeOffset timestampUtc, Angle pitch, Angle roll, double heaveMetres) =>
        WriteValues(SonarCaptureKind.Attitude, timestampUtc, pitch.TotalDegrees, roll.TotalDegrees, heaveMetres);

    /// <summary>Flushes the capture, and closes the stream unless it was to be left open.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_leaveOpen)
            {
                _stream.Flush();
            }
            else
            {
                _stream.Dispose();
            }
        }
    }

    private void WriteValues(SonarCaptureKind kind, DateTimeOffset timestampUtc, params ReadOnlySpan<double> values)
    {
        Span<byte> bytes = stackalloc byte[values.Length * sizeof(double)];
        for (var i = 0; i < values.Length; i++)
        {
            BinaryPrimitives.WriteDoubleLittleEndian(bytes[(i * sizeof(double))..], values[i]);
        }

        Write(kind, timestampUtc, bytes);
    }

    private void Write(SonarCaptureKind kind, DateTimeOffset timestampUtc, ReadOnlySpan<byte> payload)
    {
        if (payload.Length > SonarCapture.MaxRecordLength)
        {
            throw new ArgumentException($"A record holds at most {SonarCapture.MaxRecordLength} bytes, not {payload.Length}.", nameof(payload));
        }

        Span<byte> header = stackalloc byte[SonarCapture.RecordHeaderLength];
        header[0] = (byte)kind;
        BinaryPrimitives.WriteInt64LittleEndian(header[1..], timestampUtc.UtcTicks);
        BinaryPrimitives.WriteInt32LittleEndian(header[9..], payload.Length);
        lock (_gate)
        {
            _stream.Write(header);
            _stream.Write(payload);
        }
    }
}

/// <summary>Reads capture files made by <see cref="SonarCaptureWriter"/>.</summary>
public static class SonarCapture
{
    internal const int RecordHeaderLength = 13;
    internal const int MaxRecordLength = 16 * 1024 * 1024;

    internal static ReadOnlySpan<byte> Header => "S1SC\u0001\0\0\0"u8;

    /// <summary>
    /// Reads the vessel's motion from a capture, for replaying it through a
    /// <see cref="SonarIngestPipeline"/>.
    /// </summary>
    /// <param name="path">The capture file.</param>
    /// <param name="options">The limits; the retention is ignored, since the whole capture is kept.</param>
    /// <param name="cancellationToken">Cancels the reading.</param>
    /// <returns>The motion.</returns>
    /// <exception cref="InvalidDataException">The file isn't a capture.</exception>
    public static Task<SonarPoseHistory> ReadPosesAsync(string path, SonarPoseHistoryOptions? options = null, CancellationToken cancellationToken = default) =>
        ReadPosesAsync(path, TimeSpan.Zero, options, cancellationToken);

    internal static async Task<SonarPoseHistory> ReadPosesAsync(string path, TimeSpan timeOffset, SonarPoseHistoryOptions? options, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        var history = new SonarPoseHistory((options ?? new SonarPoseHistoryOptions()) with { Retention = null });
        await foreach (var record in ReadRecordsAsync(path, null, cancellationToken).ConfigureAwait(false))
        {
            var time = record.TimestampUtc + timeOffset;
            switch (record.Kind)
            {
                case SonarCaptureKind.Position when record.Payload.Length == 24:
                    var speed = Value(record, 2);
                    history.AddPosition(
                        time,
                        new GeoPosition(Value(record, 0), Value(record, 1)),
                        double.IsNaN(speed) ? null : Speed.FromMetresPerSecond(speed));
                    break;
                case SonarCaptureKind.Heading when record.Payload.Length == 8:
                    history.AddHeading(time, Angle.FromDegrees(Value(record, 0)));
                    break;
                case SonarCaptureKind.Attitude when record.Payload.Length == 24:
                    history.AddAttitude(time, Angle.FromDegrees(Value(record, 0)), Angle.FromDegrees(Value(record, 1)), Value(record, 2));
                    break;
            }
        }

        return history;

        static double Value(Record record, int index) => BinaryPrimitives.ReadDoubleLittleEndian(record.Payload.AsSpan(index * sizeof(double)));
    }

    // A capture cut off by a crash or a full disk ends at its last whole record.
    internal static async IAsyncEnumerable<Record> ReadRecordsAsync(string path, Action? opened, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        await using (stream.ConfigureAwait(false))
        {
            var header = new byte[RecordHeaderLength];
            var start = header.AsMemory(0, Header.Length);
            if (await stream.ReadAtLeastAsync(start, start.Length, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false) < start.Length
                || !start.Span.SequenceEqual(Header))
            {
                throw new InvalidDataException($"{path} isn't a sonar capture this version can read.");
            }

            opened?.Invoke();
            while (await stream.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false) == header.Length)
            {
                var ticks = BinaryPrimitives.ReadInt64LittleEndian(header.AsSpan(1));
                var length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(9));
                if (length is < 0 or > MaxRecordLength || ticks < 0 || ticks > DateTime.MaxValue.Ticks)
                {
                    throw new InvalidDataException($"{path} is damaged near byte {stream.Position}.");
                }

                var payload = new byte[length];
                if (await stream.ReadAtLeastAsync(payload, length, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false) < length)
                {
                    yield break;
                }

                yield return new Record((SonarCaptureKind)header[0], new DateTimeOffset(ticks, TimeSpan.Zero), payload);
            }
        }
    }

    internal readonly record struct Record(SonarCaptureKind Kind, DateTimeOffset TimestampUtc, byte[] Payload);
}

/// <summary>What a capture record holds. A reader skips kinds it doesn't know.</summary>
internal enum SonarCaptureKind : byte
{
    Packet = 1,
    Position = 2,
    Heading = 3,
    Attitude = 4,
}

/// <summary>
/// Replays the sonar's messages from a capture file with the times they first
/// arrived, so a replay gives the same result every time.
/// </summary>
public sealed class SonarCaptureTransport : ISonarPingTransport
{
    private readonly TimeProvider? _pace;

    /// <summary>Creates a replay.</summary>
    /// <param name="path">The capture file.</param>
    /// <param name="pace">
    /// The clock to replay at the recorded pace on, or <c>null</c> to read as
    /// fast as the consumer takes it, as tests want.
    /// </param>
    public SonarCaptureTransport(string path, TimeProvider? pace = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        Path = path;
        _pace = pace;
    }

    /// <summary>The capture file.</summary>
    public string Path { get; }

    /// <inheritdoc />
    public string Description => "file://" + Path;

    /// <inheritdoc />
    public bool IsLive => false;

    /// <inheritdoc />
    public async IAsyncEnumerable<SonarPacket> ReadPacketsAsync(Action? opened = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        (DateTimeOffset Recorded, DateTimeOffset Replayed)? start = null;
        await foreach (var record in SonarCapture.ReadRecordsAsync(Path, opened, cancellationToken).ConfigureAwait(false))
        {
            if (record.Kind != SonarCaptureKind.Packet)
            {
                continue;
            }

            if (_pace is not null)
            {
                start ??= (record.TimestampUtc, _pace.GetUtcNow());
                var wait = record.TimestampUtc - start.Value.Recorded - (_pace.GetUtcNow() - start.Value.Replayed);
                if (wait > TimeSpan.Zero)
                {
                    await Task.Delay(wait, _pace, cancellationToken).ConfigureAwait(false);
                }
            }

            yield return new SonarPacket(record.Payload, record.TimestampUtc);
        }
    }
}

/// <summary>Passes another transport's messages on while writing them to a capture.</summary>
public sealed class CapturingSonarTransport : ISonarPingTransport
{
    private readonly ISonarPingTransport _inner;
    private readonly SonarCaptureWriter _writer;

    /// <summary>Wraps a transport.</summary>
    /// <param name="inner">The transport to read.</param>
    /// <param name="writer">The capture. The caller disposes it.</param>
    public CapturingSonarTransport(ISonarPingTransport inner, SonarCaptureWriter writer)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(writer);
        _inner = inner;
        _writer = writer;
    }

    /// <inheritdoc />
    public string Description => _inner.Description;

    /// <inheritdoc />
    public bool IsLive => _inner.IsLive;

    /// <inheritdoc />
    public async IAsyncEnumerable<SonarPacket> ReadPacketsAsync(Action? opened = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var packet in _inner.ReadPacketsAsync(opened, cancellationToken).ConfigureAwait(false))
        {
            _writer.Write(packet);
            yield return packet;
        }
    }
}
