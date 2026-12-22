using EncDotNet.S100.DataModel;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.DynamicSources.Sonar.Transport;

/// <summary>How far <see cref="SonarPoseHistory"/> trusts its samples in time.</summary>
public sealed record SonarPoseHistoryOptions
{
    /// <summary>The longest gap between two fixes or headings to interpolate across. Default 3 s.</summary>
    public TimeSpan MaximumGap { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>
    /// The longest gap between two attitude samples to interpolate across.
    /// Default 0.5 s, since a vessel rolls and heaves within seconds.
    /// </summary>
    public TimeSpan MaximumAttitudeGap { get; init; } = TimeSpan.FromSeconds(0.5);

    /// <summary>
    /// How far past the last fix and heading to carry the motion on. Default
    /// 1 s. Attitude is never extrapolated.
    /// </summary>
    public TimeSpan MaximumExtrapolation { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>How long to keep samples, or <c>null</c> to keep them all, as for a recording. Default 1 minute.</summary>
    public TimeSpan? Retention { get; init; } = TimeSpan.FromMinutes(1);
}

/// <summary>
/// The vessel's recent position, heading and attitude, each from its own sensor
/// at its own rate, and the pose between their samples at a ping's time.
/// </summary>
/// <remarks>
/// <para>
/// A ping placed with the latest fix rather than the pose at its own time is
/// off by the distance run in between, and by the turn times the range: a
/// heading 2° late moves a return at 300 m by 10 m.
/// </para>
/// <para>
/// All times must be on one clock. Attitude is optional, but once any has been
/// added a pose needs it: a ping isn't placed uncorrected because the motion
/// sensor stopped. Every member is safe to call from several threads at once.
/// </para>
/// </remarks>
public sealed class SonarPoseHistory
{
    private readonly Lock _gate = new();
    private readonly Track<(GeoPosition Position, Speed? Speed)> _positions = new();
    private readonly Track<Angle> _headings = new();
    private readonly Track<(Angle Pitch, Angle Roll, double Heave)> _attitudes = new();
    private TaskCompletionSource _added = NewSignal();

    /// <summary>Creates an empty history.</summary>
    /// <param name="options">The limits; <c>null</c> for the defaults.</param>
    public SonarPoseHistory(SonarPoseHistoryOptions? options = null)
    {
        Options = options ?? new SonarPoseHistoryOptions();
        if (Options.MaximumGap <= TimeSpan.Zero
            || Options.MaximumAttitudeGap <= TimeSpan.Zero
            || Options.MaximumExtrapolation < TimeSpan.Zero
            || Options.Retention <= TimeSpan.Zero)
        {
            throw new ArgumentException("The gaps and retention must be positive, and the extrapolation not negative.", nameof(options));
        }
    }

    /// <summary>The limits.</summary>
    public SonarPoseHistoryOptions Options { get; }

    /// <summary>Adds a position fix.</summary>
    /// <param name="timestampUtc">The time of the fix, not of its arrival.</param>
    /// <param name="position">The vessel's reference point, in WGS-84.</param>
    /// <param name="speedOverGround">The speed over the ground, when known.</param>
    public void AddPosition(DateTimeOffset timestampUtc, GeoPosition position, Speed? speedOverGround = null) =>
        Add(_positions, timestampUtc, (position, speedOverGround));

    /// <summary>Adds a heading.</summary>
    /// <param name="timestampUtc">The time of the measurement.</param>
    /// <param name="trueHeading">The true heading.</param>
    public void AddHeading(DateTimeOffset timestampUtc, Angle trueHeading) =>
        Add(_headings, timestampUtc, trueHeading);

    /// <summary>Adds an attitude from a motion sensor.</summary>
    /// <param name="timestampUtc">The time of the measurement.</param>
    /// <param name="pitch">The pitch, positive bow up.</param>
    /// <param name="roll">The roll, positive starboard down.</param>
    /// <param name="heaveMetres">The heave in metres, positive up.</param>
    public void AddAttitude(DateTimeOffset timestampUtc, Angle pitch, Angle roll, double heaveMetres) =>
        Add(_attitudes, timestampUtc, (pitch, roll, heaveMetres));

    /// <summary>The pose at a time.</summary>
    /// <param name="timestampUtc">The time, usually a ping's.</param>
    /// <param name="pose">The pose.</param>
    /// <returns>
    /// <see langword="false"/> when the samples around the time are missing or
    /// too far apart (<see cref="Options"/>).
    /// </returns>
    public bool TryGetPose(DateTimeOffset timestampUtc, out SonarVesselPose pose)
    {
        lock (_gate)
        {
            pose = default;
            var ticks = timestampUtc.UtcTicks;
            if (_positions.Find(ticks, Options.MaximumGap, Options.MaximumExtrapolation) is not { } p
                || _headings.Find(ticks, Options.MaximumGap, Options.MaximumExtrapolation) is not { } h)
            {
                return false;
            }

            Angle? pitch = null;
            Angle? roll = null;
            double heave = 0;
            if (!_attitudes.IsEmpty)
            {
                if (_attitudes.Find(ticks, Options.MaximumAttitudeGap, TimeSpan.Zero) is not { } a)
                {
                    return false;
                }

                pitch = a.From.Pitch + (a.Fraction * (a.To.Pitch - a.From.Pitch));
                roll = a.From.Roll + (a.Fraction * (a.To.Roll - a.From.Roll));
                heave = a.From.Heave + (a.Fraction * (a.To.Heave - a.From.Heave));
            }

            // The short way round between two headings.
            var turn = Math.IEEERemainder(h.To.TotalDegrees - h.From.TotalDegrees, 360.0);
            pose = new SonarVesselPose(
                Interpolate(p.From.Position, p.To.Position, p.Fraction),
                Angle.FromDegrees(h.From.TotalDegrees + (h.Fraction * turn)).Normalized(),
                timestampUtc,
                pitch,
                roll,
                heave,
                p.Fraction < 0.5 ? p.From.Speed : p.To.Speed);
            return true;
        }
    }

    /// <summary>
    /// Waits until every sensor has a sample at or after a time, so the pose
    /// there can be interpolated rather than extrapolated.
    /// </summary>
    /// <param name="timestampUtc">The time.</param>
    /// <param name="timeout">The longest to wait.</param>
    /// <param name="timeProvider">The clock the wait runs on.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>Whether the samples came in time.</returns>
    public async Task<bool> WaitUntilAsync(DateTimeOffset timestampUtc, TimeSpan timeout, TimeProvider timeProvider, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        var ticks = timestampUtc.UtcTicks;
        Task? delay = null;
        while (true)
        {
            Task added;
            lock (_gate)
            {
                if (_positions.Reaches(ticks) && _headings.Reaches(ticks) && (_attitudes.IsEmpty || _attitudes.Reaches(ticks)))
                {
                    return true;
                }

                added = _added.Task;
            }

            if (timeout <= TimeSpan.Zero)
            {
                return false;
            }

            delay ??= Task.Delay(timeout, timeProvider, cancellationToken);
            if (await Task.WhenAny(added, delay).ConfigureAwait(false) == delay)
            {
                await delay.ConfigureAwait(false);
                return false;
            }
        }
    }

    private static GeoPosition Interpolate(GeoPosition from, GeoPosition to, double fraction)
    {
        if (fraction <= 1)
        {
            return Wgs84Geodesy.GeodesicInterpolate(from, to, fraction);
        }

        var distance = Wgs84Geodesy.GeodesicDistanceMetres(from, to);
        return distance > 0
            ? Wgs84Geodesy.GeodesicDestination(from, Wgs84Geodesy.GeodesicInitialBearingDegrees(from, to), distance * fraction)
            : to;
    }

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private void Add<T>(Track<T> track, DateTimeOffset timestampUtc, T value)
    {
        TaskCompletionSource signal;
        lock (_gate)
        {
            track.Add(timestampUtc.UtcTicks, value, Options.Retention?.Ticks);
            signal = _added;
            _added = NewSignal();
        }

        signal.SetResult();
    }

    /// <summary>One sensor's samples in time order.</summary>
    private sealed class Track<T>
    {
        private readonly List<(long Ticks, T Value)> _samples = [];

        public bool IsEmpty => _samples.Count == 0;

        public bool Reaches(long ticks) => _samples.Count > 0 && _samples[^1].Ticks >= ticks;

        public void Add(long ticks, T value, long? retention)
        {
            var index = _samples.Count;
            while (index > 0 && _samples[index - 1].Ticks > ticks)
            {
                index--;
            }

            if (index > 0 && _samples[index - 1].Ticks == ticks)
            {
                _samples[index - 1] = (ticks, value);
            }
            else
            {
                _samples.Insert(index, (ticks, value));
            }

            if (retention is { } keep)
            {
                var expired = _samples.FindIndex(s => s.Ticks >= _samples[^1].Ticks - keep);

                // In batches, so a full history isn't shifted on every sample.
                if (expired > 64 || expired > _samples.Count / 2)
                {
                    _samples.RemoveRange(0, expired);
                }
            }
        }

        // The samples either side of a time and how far it is between them; a
        // fraction above 1 carries the last two on.
        public (T From, T To, double Fraction)? Find(long ticks, TimeSpan maximumGap, TimeSpan maximumExtrapolation)
        {
            int low = 0, high = _samples.Count;
            while (low < high)
            {
                var middle = (low + high) / 2;
                if (_samples[middle].Ticks < ticks)
                {
                    low = middle + 1;
                }
                else
                {
                    high = middle;
                }
            }

            if (low < _samples.Count && _samples[low].Ticks == ticks)
            {
                return (_samples[low].Value, _samples[low].Value, 0);
            }

            if (low == 0)
            {
                return null;
            }

            if (low == _samples.Count)
            {
                if (ticks - _samples[^1].Ticks > maximumExtrapolation.Ticks || _samples.Count < 2)
                {
                    return null;
                }

                low--;
            }

            var from = _samples[low - 1];
            var to = _samples[low];
            return to.Ticks - from.Ticks > maximumGap.Ticks
                ? null
                : (from.Value, to.Value, (ticks - from.Ticks) / (double)(to.Ticks - from.Ticks));
        }
    }
}
