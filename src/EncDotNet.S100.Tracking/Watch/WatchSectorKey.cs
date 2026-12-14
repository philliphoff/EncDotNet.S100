namespace EncDotNet.S100.Tracking.Watch;

/// <summary>A sector by the ids of its area and itself, as <see cref="WatchSectorSelection"/> keeps it.</summary>
/// <param name="AreaId">The <see cref="WatchArea.Id"/>.</param>
/// <param name="SectorId">The <see cref="WatchSector.Id"/> within that area.</param>
public readonly record struct WatchSectorKey(string AreaId, string SectorId);
