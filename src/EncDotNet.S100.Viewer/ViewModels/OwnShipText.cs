using System.Globalization;
using EncDotNet.S100.Viewer.Resources;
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
}
