using EncDotNet.S100.DynamicSources;

namespace EncDotNet.S100.Viewer.Services.Liveness;

/// <summary>What a source of the situation shown supplies.</summary>
internal enum LiveSourceRole
{
    /// <summary>AIS traffic.</summary>
    Ais,

    /// <summary>Own ship's position.</summary>
    OwnShip,

    /// <summary>The forward-looking sonar's depths.</summary>
    Sonar,
}

/// <summary>A source in use.</summary>
/// <param name="Role">What it supplies.</param>
/// <param name="Name">The input's name, or <see langword="null"/> for SoundCharts' own-ship simulator.</param>
/// <param name="Kind">Whether its data is real and current.</param>
internal sealed record LiveSource(LiveSourceRole Role, string? Name, DynamicSourceKind Kind);

/// <summary>How operational time compares with real time.</summary>
/// <param name="Now">Operational time now.</param>
/// <param name="IsPaused">Whether it is stopped.</param>
/// <param name="Rate">How fast it runs when it isn't stopped; 1 is real pace.</param>
/// <param name="Offset">How far it is ahead of the real time; negative when behind.</param>
/// <param name="IsRealTime">Whether it tells the real time.</param>
internal sealed record LiveClock(DateTimeOffset Now, bool IsPaused, double Rate, TimeSpan Offset, bool IsRealTime);

/// <summary>Whether the situation shown is happening now, and if not, why.</summary>
/// <param name="Clock">Operational time.</param>
/// <param name="Sources">The AIS, position and sonar sources in use, live or not.</param>
internal sealed record LiveStatus(LiveClock Clock, IReadOnlyList<LiveSource> Sources)
{
    /// <summary>The sources in use that aren't live.</summary>
    public IEnumerable<LiveSource> NotLiveSources => Sources.Where(static s => s.Kind != DynamicSourceKind.Live);

    /// <summary>Whether the clock tells the real time and every source in use is live.</summary>
    public bool IsLive => Clock.IsRealTime && !NotLiveSources.Any();
}
