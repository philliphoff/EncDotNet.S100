namespace EncDotNet.S100.DynamicSources.Sonar.Transport;

/// <summary>What an <see cref="ISonarStreamFramer"/> found in a buffer.</summary>
/// <param name="Consumed">The bytes at the start of the buffer that are done with: noise, and the frame if there is one.</param>
/// <param name="FrameStart">Where the frame starts.</param>
/// <param name="FrameLength">The frame's length, or 0 when more bytes are needed.</param>
public readonly record struct SonarFrameScan(int Consumed, int FrameStart = 0, int FrameLength = 0);

/// <summary>Cuts a byte stream, which has no message boundaries, into messages.</summary>
public interface ISonarStreamFramer
{
    /// <summary>Looks for the first whole message.</summary>
    /// <param name="buffer">The bytes received and not yet consumed.</param>
    /// <returns>What to consume, and the message if one is complete.</returns>
    SonarFrameScan Scan(ReadOnlySpan<byte> buffer);
}

/// <summary>Cuts a stream of text lines, such as NMEA 0183, at CR and LF.</summary>
public sealed class LineSonarFramer : ISonarStreamFramer
{
    private const int MaxLineLength = 1024;

    /// <inheritdoc />
    public SonarFrameScan Scan(ReadOnlySpan<byte> buffer)
    {
        var start = buffer.IndexOfAnyExcept((byte)'\r', (byte)'\n');
        if (start < 0)
        {
            return new SonarFrameScan(buffer.Length);
        }

        var length = buffer[start..].IndexOfAny((byte)'\r', (byte)'\n');
        if (length < 0)
        {
            // A run without a line ending is noise; drop it and start again.
            return new SonarFrameScan(buffer.Length - start > MaxLineLength ? buffer.Length : start);
        }

        return new SonarFrameScan(start + length + 1, start, length);
    }
}
