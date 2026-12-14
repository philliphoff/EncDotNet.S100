namespace EncDotNet.S100.Tracking.Watch;

/// <summary>Where a position is in the watch: an area, and the sector of it, if any.</summary>
/// <param name="Area">The watch area the position is inside.</param>
/// <param name="Sector">The sector of <paramref name="Area"/> the position is in, or <see langword="null"/> when it is in none.</param>
public readonly record struct WatchLocation(WatchArea Area, WatchSector? Sector);
