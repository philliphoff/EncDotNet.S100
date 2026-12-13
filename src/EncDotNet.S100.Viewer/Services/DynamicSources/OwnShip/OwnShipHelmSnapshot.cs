namespace EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;

/// <summary>
/// The helm state that survives a restart (own-ship UX design P2):
/// where own ship is, what course it was ordered, the engine order it resumes
/// at and how fast it turns. Taken by
/// <see cref="SteerableOwnShipPositionProvider.Capture"/> and put back,
/// held, by <see cref="SteerableOwnShipPositionProvider.RestoreHeld"/>.
/// </summary>
/// <param name="Latitude">WGS-84 latitude in decimal degrees.</param>
/// <param name="Longitude">WGS-84 longitude in decimal degrees.</param>
/// <param name="CourseDeg">Ordered course over ground, degrees true.</param>
/// <param name="SpeedMs">The last ordered speed, in metres per second: the speed Resume restores.</param>
/// <param name="TurnRateDegPerSec">How fast the vessel turns toward an ordered course, in degrees per second.</param>
/// <param name="ResumeOrder">
/// The engine order Resume returns to, or <see langword="null"/> to take the
/// order nearest <paramref name="SpeedMs"/> (settings saved before engine orders).
/// </param>
/// <param name="ResumeTrimKnots">The trim on <paramref name="ResumeOrder"/>, in knots.</param>
internal sealed record OwnShipHelmSnapshot(
    double Latitude,
    double Longitude,
    double CourseDeg,
    double SpeedMs,
    double TurnRateDegPerSec,
    EngineOrder? ResumeOrder = null,
    double ResumeTrimKnots = 0.0);
