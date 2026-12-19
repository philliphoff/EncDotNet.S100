using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.DynamicSources.Sonar;

/// <summary>
/// Vessel position, orientation, and vertical motion at the instant a forward-looking
/// sonar ping is transmitted.
/// </summary>
/// <param name="Position">WGS-84 position of the vessel reference point (CCRP / GNSS antenna).</param>
/// <param name="Heading">True heading, degrees clockwise from north.</param>
/// <param name="TimestampUtc">UTC timestamp of the pose and ping.</param>
/// <param name="Pitch">Optional vessel pitch angle (positive bow up).</param>
/// <param name="Roll">Optional vessel roll angle (positive starboard down).</param>
/// <param name="HeaveMetres">
/// Optional vessel heave relative to the mean waterline, in metres (positive up).
/// When the vessel heaves upward by <c>+h</c>, a hull-mounted transducer sits
/// <c>h</c> metres higher and measures <c>h</c> metres greater depth to the
/// seabed, so heave is subtracted when converting to mean-waterline depth.
/// </param>
/// <param name="SpeedOverGround">Optional speed over ground.</param>
public readonly record struct SonarVesselPose(
    GeoPosition Position,
    Angle Heading,
    DateTimeOffset TimestampUtc,
    Angle? Pitch = null,
    Angle? Roll = null,
    double HeaveMetres = 0.0,
    Speed? SpeedOverGround = null);
