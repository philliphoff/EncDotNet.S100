namespace EncDotNet.S100.ExchangeSets;

/// <summary>
/// The period a dataset's or a coverage's data are for: an exchange
/// catalogue's <c>temporalExtent</c> (S-100 Part 17,
/// <c>S100_TemporalExtent</c>).
/// </summary>
/// <remarks>
/// A missing begin or end means that the period is open in that direction,
/// up to the dataset's issue, cancellation or supersession.
/// </remarks>
/// <param name="Begin">
/// The first instant in UTC (<c>timeInstantBegin</c>), or <see langword="null"/> when open.
/// </param>
/// <param name="End">
/// The last instant in UTC (<c>timeInstantEnd</c>), or <see langword="null"/> when open.
/// </param>
public sealed record TemporalExtent(DateTime? Begin, DateTime? End);
