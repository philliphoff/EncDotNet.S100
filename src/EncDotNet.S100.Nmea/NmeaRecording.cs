using System.Globalization;
using System.Runtime.CompilerServices;

namespace EncDotNet.S100.Nmea;

/// <summary>Which times in an <see cref="NmeaRecording"/> say when its lines were received.</summary>
public enum NmeaRecordingClock
{
    /// <summary>The recording has no times.</summary>
    None,

    /// <summary>The <c>c:</c> parameter of NMEA 4 tag blocks, written by the logger or receiver (NMEA 0183 v4.11 §7).</summary>
    TagBlock,

    /// <summary>The date and time of valid <c>RMC</c> sentences and of <c>ZDA</c> sentences.</summary>
    Sentence,

    /// <summary>The time in one AIS base station's reports (message 4, ITU-R M.1371-5 Annex 8 §3.2).</summary>
    AisBaseStation,
}

/// <summary>One line of an <see cref="NmeaRecording"/>.</summary>
/// <param name="Text">The line, without its line ending.</param>
/// <param name="Time">When it was received; <see langword="null"/> when the recording has no times.</param>
public readonly record struct NmeaRecordedLine(string Text, DateTimeOffset? Time);

/// <summary>
/// An NMEA recording and when its lines were received: a text file of
/// sentences, one per line. Lines starting with <c>#</c> are comments and are
/// skipped.
/// </summary>
/// <remarks>
/// <para>
/// One kind of time is used for the whole recording, since different clocks
/// disagree: tag blocks when there are any, else <c>RMC</c> and <c>ZDA</c>, else
/// the AIS base station heard most often. See <see cref="Clock"/>.
/// </para>
/// <para>
/// A line without a time of its own gets one between its neighbours', spread
/// evenly, or the earlier one's when they are over a minute apart. A time
/// earlier than the one before it is ignored, so times never go back.
/// </para>
/// </remarks>
public sealed class NmeaRecording
{
    // Base stations report every 10 s, so a longer gap is a break in the recording.
    private static readonly TimeSpan MaximumSpread = TimeSpan.FromMinutes(1);

    // Limits what is held while looking for the next time.
    private const int MaximumPending = 10_000;

    private readonly uint? _station;

    private NmeaRecording(string path, long lineCount, NmeaRecordingClock clock, uint? station, TimeRange? range)
    {
        Path = path;
        LineCount = lineCount;
        Clock = clock;
        _station = station;
        Start = range?.First;
        End = range?.Last;
    }

    /// <summary>The recording's path.</summary>
    public string Path { get; }

    /// <summary>How many lines it has, without comments.</summary>
    public long LineCount { get; }

    /// <summary>Where the times come from.</summary>
    public NmeaRecordingClock Clock { get; }

    /// <summary>When the recording starts; <see langword="null"/> when it has no times.</summary>
    public DateTimeOffset? Start { get; }

    /// <summary>When the recording ends; <see langword="null"/> when it has no times.</summary>
    public DateTimeOffset? End { get; }

    /// <summary>Reads a recording through once, to find its times and length.</summary>
    /// <param name="path">The recording.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <exception cref="IOException">The file can't be read.</exception>
    public static async Task<NmeaRecording> OpenAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        long lines = 0;
        TimeRange? tags = null, sentences = null;
        var stations = new Dictionary<uint, TimeRange>();
        await foreach (var line in ReadTextAsync(path, cancellationToken).ConfigureAwait(false))
        {
            lines++;
            if (TagBlockTime(line) is { } tag)
                tags = TimeRange.Add(tags, tag);
            if (SentenceTime(line) is { } time)
                sentences = TimeRange.Add(sentences, time);
            if (BaseStationTime(line) is { } report)
                stations[report.Station] = TimeRange.Add(stations.TryGetValue(report.Station, out var known) ? known : null, report.Time);
        }

        if (tags is not null)
            return new NmeaRecording(path, lines, NmeaRecordingClock.TagBlock, null, tags);
        if (sentences is not null)
            return new NmeaRecording(path, lines, NmeaRecordingClock.Sentence, null, sentences);
        if (stations.Count > 0)
        {
            var (station, range) = stations.OrderByDescending(s => s.Value.Count).ThenBy(s => s.Key).First();
            return new NmeaRecording(path, lines, NmeaRecordingClock.AisBaseStation, station, range);
        }

        return new NmeaRecording(path, lines, NmeaRecordingClock.None, null, null);
    }

    /// <summary>Reads the lines with their times, as fast as they're asked for.</summary>
    /// <param name="cancellationToken">Stops the reading and closes the file.</param>
    public async IAsyncEnumerable<NmeaRecordedLine> ReadLinesAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        DateTimeOffset? last = null;
        var pending = new List<string>();
        await foreach (var line in ReadTextAsync(Path, cancellationToken).ConfigureAwait(false))
        {
            if (Clock == NmeaRecordingClock.None)
            {
                yield return new NmeaRecordedLine(line, null);
                continue;
            }

            if (TimeOf(line) is not { } time || time < last)
            {
                pending.Add(line);
                if (pending.Count < MaximumPending)
                    continue;
                foreach (var text in pending)
                    yield return new NmeaRecordedLine(text, last ?? Start);
                pending.Clear();
                continue;
            }

            var from = last ?? time;
            var step = time - from <= MaximumSpread ? (time - from) / (pending.Count + 1) : TimeSpan.Zero;
            for (int i = 0; i < pending.Count; i++)
                yield return new NmeaRecordedLine(pending[i], from + (step * (i + 1)));
            pending.Clear();
            yield return new NmeaRecordedLine(line, time);
            last = time;
        }

        foreach (var text in pending)
            yield return new NmeaRecordedLine(text, last ?? Start);
    }

    /// <summary>Reads a recording's lines, without its comments.</summary>
    internal static async IAsyncEnumerable<string> ReadTextAsync(string path, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
        await using (stream.ConfigureAwait(false))
        {
            await foreach (var line in NmeaLineReader.ReadLinesAsync(stream, cancellationToken).ConfigureAwait(false))
            {
                if (!line.StartsWith('#'))
                    yield return line;
            }
        }
    }

    private DateTimeOffset? TimeOf(string line) => Clock switch
    {
        NmeaRecordingClock.TagBlock => TagBlockTime(line),
        NmeaRecordingClock.Sentence => SentenceTime(line),
        _ => BaseStationTime(line) is { } report && report.Station == _station ? report.Time : null,
    };

    // \s:r3,c:1700000000*hh\$...: Unix time in seconds, or in milliseconds from some loggers.
    private static DateTimeOffset? TagBlockTime(string line)
    {
        if (!line.StartsWith('\\') || line.IndexOf('\\', 1) is not (> 0 and var end))
            return null;
        var block = line.AsSpan(1, end - 1);
        if (block.LastIndexOf('*') is >= 0 and var star)
        {
            if (block.Length - star != 3
                || !byte.TryParse(block[(star + 1)..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out byte expected)
                || NmeaSentence.ComputeChecksum(block[..star]) != expected)
            {
                return null;
            }

            block = block[..star];
        }

        foreach (var part in block.Split(','))
        {
            var parameter = block[part];
            if (!parameter.StartsWith("c:")
                || !long.TryParse(parameter[2..], NumberStyles.None, CultureInfo.InvariantCulture, out long value))
            {
                continue;
            }

            return value switch
            {
                <= 0 => null,
                < 100_000_000_000 => DateTimeOffset.FromUnixTimeSeconds(value),
                < 100_000_000_000_000 => DateTimeOffset.FromUnixTimeMilliseconds(value),
                _ => null,
            };
        }

        return null;
    }

    private static DateTimeOffset? SentenceTime(string line)
    {
        if (!line.Contains("RMC,", StringComparison.Ordinal) && !line.Contains("ZDA,", StringComparison.Ordinal))
            return null;
        return NmeaDecoder.TryDecode(line, out var message)
            ? message switch
            {
                RmcSentence { IsValid: true } rmc => rmc.Time,
                ZdaSentence zda => zda.Time,
                _ => null,
            }
            : null;
    }

    // !AIVDM,1,1,,A,4...: the UTC date and time are bits 38 to 77.
    private static (uint Station, DateTimeOffset Time)? BaseStationTime(string line)
    {
        if (!line.Contains(",4", StringComparison.Ordinal)
            || !NmeaSentence.TryParse(line, out var sentence, out _)
            || sentence.Formatter is not ("VDM" or "VDO")
            || sentence.Field(0) != "1"
            || sentence.Field(4) is not { Length: >= 13 } payload
            || payload[0] != '4')
        {
            return null;
        }

        int year = (int)Bits(payload, 38, 14), month = (int)Bits(payload, 52, 4), day = (int)Bits(payload, 56, 5);
        int hour = (int)Bits(payload, 61, 5), minute = (int)Bits(payload, 66, 6), second = (int)Bits(payload, 72, 6);
        // Zeroes, hour 24 and minute or second 60 mean "not available".
        if (year is < 1 or > 9999 || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month)
            || hour > 23 || minute > 59 || second > 59)
        {
            return null;
        }

        return (Bits(payload, 8, 30), new DateTimeOffset(year, month, day, hour, minute, second, TimeSpan.Zero));
    }

    private static uint Bits(string payload, int start, int length)
    {
        uint value = 0;
        for (int bit = start; bit < start + length; bit++)
        {
            int six = payload[bit / 6] - 48;
            if (six > 40)
                six -= 8;
            value = (value << 1) | (uint)((six >> (5 - (bit % 6))) & 1);
        }

        return value;
    }

    private sealed record TimeRange(DateTimeOffset First, DateTimeOffset Last, int Count)
    {
        public static TimeRange Add(TimeRange? range, DateTimeOffset time) =>
            range is null ? new TimeRange(time, time, 1)
            : time < range.Last ? range
            : range with { Last = time, Count = range.Count + 1 };
    }
}
