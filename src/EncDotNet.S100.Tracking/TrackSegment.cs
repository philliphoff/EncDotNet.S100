namespace EncDotNet.S100.Tracking;

/// <summary>
/// A contiguous chronological segment of a target's past track. Reporting gaps
/// or relocked position jumps split history into separate segments so renderers
/// do not draw straight lines across missing coverage.
/// </summary>
public sealed class TrackSegment
{
    private readonly TrackSample[] _samples;

    /// <summary>Creates a segment from one or more chronologically ordered samples.</summary>
    /// <param name="samples">Non-empty ordered samples belonging to this segment.</param>
    public TrackSegment(IReadOnlyList<TrackSample> samples)
    {
        ArgumentNullException.ThrowIfNull(samples);
        if (samples.Count == 0)
        {
            throw new ArgumentException("A track segment must contain at least one sample.", nameof(samples));
        }

        _samples = [.. samples];
    }

    /// <summary>Chronologically ordered samples in this contiguous segment.</summary>
    public IReadOnlyList<TrackSample> Samples => _samples;

    /// <summary>UTC timestamp of the first sample in this segment.</summary>
    public DateTimeOffset StartTime => _samples[0].Timestamp;

    /// <summary>UTC timestamp of the last sample in this segment.</summary>
    public DateTimeOffset EndTime => _samples[^1].Timestamp;
}
