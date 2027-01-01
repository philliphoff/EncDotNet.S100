using System.Globalization;

namespace EncDotNet.S100.Portrayals.Application;

/// <summary>
/// The labels drawn beside vessels, of a close approach alert and of a vessel
/// that stopped reporting, as composite format strings, English
/// by default, so a host can give them in its own language.
/// </summary>
public sealed record VesselAlertText
{
    /// <summary>A vessel without a name; {0} is its MMSI.</summary>
    public string MmsiFormat { get; init; } = "MMSI {0}";

    /// <summary>The predicted approach; {0} is the distance in nautical miles, {1} the time to it in minutes.</summary>
    public string ApproachFormat { get; init; } = "{0:0.00} NM in {1:0} min";

    /// <summary>A predicted approach less than a minute away; {0} is the distance in nautical miles.</summary>
    public string ApproachNowFormat { get; init; } = "{0:0.00} NM in under 1 min";

    /// <summary>The line between the two predicted positions; {0} is its length in nautical miles.</summary>
    public string LinkFormat { get; init; } = "Predicted {0:0.00} NM";

    /// <summary>How long ago a vessel that stopped reporting was last heard, under a minute.</summary>
    public string AgeUnderMinute { get; init; } = "<1m";

    /// <summary>How long ago it was last heard; {0} is whole minutes.</summary>
    public string AgeMinutesFormat { get; init; } = "{0}m";

    /// <summary>How long ago it was last heard; {0} is whole hours.</summary>
    public string AgeHoursFormat { get; init; } = "{0}h";

    /// <summary>How long ago it was last heard; {0} is whole days.</summary>
    public string AgeDaysFormat { get; init; } = "{0}d";

    /// <summary>The culture of the numbers.</summary>
    public IFormatProvider FormatProvider { get; init; } = CultureInfo.InvariantCulture;
}
