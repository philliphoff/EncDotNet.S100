namespace EncDotNet.S100.Tracking.Watch;

/// <summary>
/// A pair of vessels the operator chose to ignore: quiet until either vessel
/// leaves <see cref="AreaId"/>, or until <see cref="Until"/>, whichever comes
/// first.
/// </summary>
/// <param name="Pair">The two vessels.</param>
/// <param name="AreaId">The watch area the pair was in when it was ignored.</param>
/// <param name="Until">When the ignore ends, or <see langword="null"/> to end it only when a vessel leaves the area.</param>
public sealed record IgnoredPair(TargetPair Pair, string AreaId, DateTimeOffset? Until);
