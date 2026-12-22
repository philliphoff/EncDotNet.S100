using System.Globalization;
using EncDotNet.S100.DynamicSources.Position;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.DynamicSources;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>
/// The words and numbers own ship shows in its panel, status cell and pick
/// card: engine orders as on a telegraph, headings in whole degrees and
/// speeds in knots.
/// </summary>
internal static class OwnShipText
{
    /// <summary>The order as the telegraph reads it: "STOP", "D SLOW", "SLOW", "HALF", "FULL".</summary>
    /// <param name="order">The order.</param>
    public static string Order(EngineOrder order) => order switch
    {
        EngineOrder.DeadSlow => Strings.OwnShip_Order_DeadSlow,
        EngineOrder.Slow => Strings.OwnShip_Order_Slow,
        EngineOrder.Half => Strings.OwnShip_Order_Half,
        EngineOrder.Full => Strings.OwnShip_Order_Full,
        _ => Strings.OwnShip_Order_Stop,
    };

    /// <summary>The order's accessible name, in sentence case: "Stop", "Dead slow", …</summary>
    /// <param name="order">The order.</param>
    public static string OrderName(EngineOrder order) => order switch
    {
        EngineOrder.DeadSlow => Strings.Label_OwnShip_Order_DeadSlow,
        EngineOrder.Slow => Strings.Label_OwnShip_Order_Slow,
        EngineOrder.Half => Strings.Label_OwnShip_Order_Half,
        EngineOrder.Full => Strings.Label_OwnShip_Order_Full,
        _ => Strings.Label_OwnShip_Order_Stop,
    };

    /// <summary>A heading or course in whole degrees, "057°".</summary>
    /// <param name="degrees">Degrees true.</param>
    public static string Degrees(double degrees) =>
        string.Format(CultureInfo.CurrentCulture, Strings.OwnShip_DegreesFormat, Whole(degrees));

    /// <summary>A speed in knots, "9.0 kn".</summary>
    /// <param name="knots">The speed, in knots.</param>
    public static string Knots(double knots) =>
        string.Format(CultureInfo.CurrentCulture, Strings.OwnShip_KnotsFormat, knots);

    /// <summary>An order and its speed, "HALF 9.0 kn", "HALF 9.5 kn" when trimmed; STOP alone.</summary>
    /// <param name="order">The order.</param>
    /// <param name="knots">Its speed with the trim, in knots.</param>
    public static string OrderWithSpeed(EngineOrder order, double knots) => order == EngineOrder.Stop
        ? Order(order)
        : string.Format(CultureInfo.CurrentCulture, Strings.OwnShip_OrderWithSpeedFormat, Order(order), knots);

    /// <summary>A heading rounded to a whole degree in [0, 360).</summary>
    /// <param name="degrees">Degrees true.</param>
    public static int Whole(double degrees) =>
        (int)Math.Round(SteerableOwnShipPositionProvider.Normalize360(degrees), MidpointRounding.AwayFromZero) % 360;

    /// <summary>
    /// The vessel own ship uses (own-ship UX design P7): "Shadowing NORTHERN
    /// PETREL" or "Started from NORTHERN PETREL".
    /// </summary>
    /// <param name="vessel">The linked vessel.</param>
    public static string VesselSource(HelmVesselStatus vessel)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        return string.Format(
            CultureInfo.CurrentCulture,
            vessel.IsShadowing ? Strings.OwnShipPanel_ShadowingFormat : Strings.OwnShipPanel_StartedFromFormat,
            VesselText.Name(vessel.Name, vessel.Mmsi));
    }

    /// <summary>
    /// How a shadowed vessel is doing: "Lost 3 min ago, dead-reckoning",
    /// "Waiting for its first report", or empty while it reports (and
    /// always after Start from, once copied).
    /// </summary>
    /// <param name="vessel">The linked vessel.</param>
    public static string VesselState(HelmVesselStatus vessel)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        if (vessel.IsWaiting)
            return Strings.OwnShipPanel_VesselWaiting;
        if (vessel.LostFor is { } lost)
            return string.Format(CultureInfo.CurrentCulture, Strings.OwnShipPanel_VesselLostFormat, Math.Max(1, (int)lost.TotalMinutes));
        return string.Empty;
    }

    /// <summary>The followed route's name, or "the route" when it has none.</summary>
    /// <param name="name">The route's name.</param>
    public static string RouteName(string? name) =>
        string.IsNullOrWhiteSpace(name) ? Strings.OwnShipTrack_UnnamedRoute : name.Trim();

    /// <summary>
    /// A cross-track error in nautical miles and its side, "0.03 NM S": the
    /// side is S to starboard of the leg and P to port.
    /// </summary>
    /// <param name="format">The format, with the miles as {0} and the side as {1}.</param>
    /// <param name="crossTrackMetres">The cross-track error, in metres, positive to starboard.</param>
    public static string CrossTrack(string format, double crossTrackMetres) => string.Format(
        CultureInfo.CurrentCulture,
        format,
        Math.Abs(Quantities.Length.FromMetres(crossTrackMetres).TotalNauticalMiles),
        crossTrackMetres < 0.0 ? Strings.OwnShip_SidePort : Strings.OwnShip_SideStarboard);

    /// <summary>A time to go, "8 min" or "1 h 05 min", or "–" when unknown.</summary>
    /// <param name="time">The time, or <see langword="null"/>.</param>
    public static string TimeToGo(TimeSpan? time)
    {
        if (time is not { } t)
            return Strings.OwnShipPanel_TimeUnknown;
        var minutes = (long)Math.Round(t.TotalMinutes, MidpointRounding.AwayFromZero);
        return minutes < 60
            ? string.Format(CultureInfo.CurrentCulture, Strings.OwnShipPanel_TimeMinutesFormat, minutes)
            : string.Format(CultureInfo.CurrentCulture, Strings.OwnShipPanel_TimeHoursFormat, minutes / 60, minutes % 60);
    }

    /// <summary>Formats a <see cref="PositionFixQuality"/> for display ("GPS", "DGPS", "RTK Fixed", "Wi-Fi / Network", …).</summary>
    /// <param name="quality">The fix quality.</param>
    public static string? FixQuality(PositionFixQuality quality) => quality switch
    {
        PositionFixQuality.Autonomous => Strings.OwnShip_Quality_Gps,
        PositionFixQuality.Differential => Strings.OwnShip_Quality_Dgps,
        PositionFixQuality.RtkFloat => Strings.OwnShip_Quality_RtkFloat,
        PositionFixQuality.RtkFixed => Strings.OwnShip_Quality_RtkFixed,
        PositionFixQuality.Network => Strings.OwnShip_Quality_Network,
        PositionFixQuality.DeadReckoned => Strings.OwnShip_Quality_DeadReckoned,
        PositionFixQuality.Simulated => Strings.OwnShip_Quality_Simulated,
        PositionFixQuality.NoFix => Strings.OwnShip_Quality_NoFix,
        _ => null,
    };

    /// <summary>Formats a serialized <see cref="PositionFixQuality"/> enum name for display.</summary>
    /// <param name="qualityName">The quality name, or <see langword="null"/>.</param>
    public static string? FixQuality(string? qualityName) =>
        Enum.TryParse<PositionFixQuality>(qualityName, ignoreCase: true, out var quality)
            ? FixQuality(quality)
            : string.IsNullOrWhiteSpace(qualityName) ? null : qualityName.Trim();

    /// <summary>Formats a horizontal accuracy radius in metres ("±3.2 m" or "±120 m").</summary>
    /// <param name="metres">Radius in metres.</param>
    public static string Accuracy(double metres)
    {
        var clamped = Math.Max(0.0, metres);
        return string.Format(
            CultureInfo.CurrentCulture,
            clamped >= 100.0 ? Strings.OwnShipPanel_AccuracyMetresWholeFormat : Strings.OwnShipPanel_AccuracyMetresFormat,
            clamped);
    }

    /// <summary>Formats the age of a fix relative to <paramref name="now"/> ("just now", "4 s ago", "2 min ago", "1 h ago").</summary>
    /// <param name="receivedAtUtc">When the fix was received.</param>
    /// <param name="now">Current UTC time.</param>
    public static string FixAge(DateTimeOffset receivedAtUtc, DateTimeOffset now)
    {
        var elapsed = now - receivedAtUtc;
        if (elapsed < TimeSpan.FromSeconds(2))
            return Strings.OwnShipPanel_FixAgeJustNow;
        if (elapsed < TimeSpan.FromMinutes(1))
            return string.Format(CultureInfo.CurrentCulture, Strings.OwnShipPanel_FixAgeSecondsFormat, (int)elapsed.TotalSeconds);
        if (elapsed < TimeSpan.FromHours(1))
            return string.Format(CultureInfo.CurrentCulture, Strings.OwnShipPanel_FixAgeMinutesFormat, (int)elapsed.TotalMinutes);
        return string.Format(CultureInfo.CurrentCulture, Strings.OwnShipPanel_FixAgeHoursFormat, (int)elapsed.TotalHours);
    }

    /// <summary>Formats the satellite count ("11 sats").</summary>
    /// <param name="satellites">Satellites in use.</param>
    public static string Satellites(int satellites) =>
        string.Format(CultureInfo.CurrentCulture, Strings.OwnShipPanel_SatellitesFormat, satellites);

    /// <summary>Formats HDOP ("HDOP 0.8").</summary>
    /// <param name="hdop">Horizontal dilution of precision.</param>
    public static string Hdop(double hdop) =>
        string.Format(CultureInfo.CurrentCulture, Strings.OwnShipPanel_HdopFormat, hdop);

    /// <summary>Formats a live connection state when waiting for a fix.</summary>
    /// <param name="state">The connection state.</param>
    public static string LiveConnectionState(PositionConnectionState state) => state switch
    {
        PositionConnectionState.Connecting => Strings.PositionInputs_State_Connecting,
        PositionConnectionState.AcquiringFix => Strings.PositionInputs_State_AcquiringFix,
        PositionConnectionState.NoFix => Strings.PositionInputs_State_NoFix,
        PositionConnectionState.PermissionDenied => Strings.PositionInputs_State_PermissionDenied,
        PositionConnectionState.Unavailable => Strings.PositionInputs_State_Unavailable,
        PositionConnectionState.WaitingToRetry => Strings.PositionInputs_State_Retrying,
        PositionConnectionState.Restarting => Strings.PositionInputs_State_Restarting,
        PositionConnectionState.Stopped => Strings.PositionInputs_State_Stopped,
        _ => Strings.OwnShipPanel_LiveWaiting,
    };

    /// <summary>Formats a compact detail line for a live fix ("DGPS · ±2.4 m · 11 sats · HDOP 0.8").</summary>
    public static string LiveFixDetails(
        PositionFixQuality quality,
        double? horizontalAccuracyMetres,
        int? satellitesInUse,
        double? hdop)
    {
        var parts = new List<string>(4);
        if (FixQuality(quality) is { } q)
            parts.Add(q);
        if (horizontalAccuracyMetres is { } acc && double.IsFinite(acc) && acc >= 0.0)
            parts.Add(Accuracy(acc));
        if (satellitesInUse is { } sats && sats > 0)
            parts.Add(Satellites(sats));
        if (hdop is { } h && double.IsFinite(h) && h > 0.0)
            parts.Add(Hdop(h));
        return string.Join(" · ", parts);
    }
}
