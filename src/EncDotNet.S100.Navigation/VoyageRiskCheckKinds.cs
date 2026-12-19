namespace EncDotNet.S100.Navigation;

/// <summary>
/// Which built-in checks a <see cref="VoyageRiskEvaluator"/> runs when
/// evaluating remaining-route risks.
/// </summary>
[Flags]
public enum VoyageRiskCheckKinds
{
    /// <summary>No built-in checks.</summary>
    None = 0,

    /// <summary>The static chart check (<see cref="ChartCheck"/>).</summary>
    Chart = 1,

    /// <summary>The regulated-area check (<see cref="AreaCheck"/>).</summary>
    Areas = 2,

    /// <summary>The S-124 navigational warning check (<see cref="WarningCheck"/>).</summary>
    Warnings = 4,

    /// <summary>The under-keel clearance check (<see cref="ClearanceCheck"/>).</summary>
    Clearance = 8,

    /// <summary>The forecast weather and tropical-cyclone check (<see cref="WeatherCheck"/>).</summary>
    Weather = 16,

    /// <summary>
    /// All time-varying and dynamic checks (<see cref="Areas"/>,
    /// <see cref="Warnings"/>, <see cref="Clearance"/> and
    /// <see cref="Weather"/>), skipping <see cref="Chart"/>.
    /// </summary>
    Dynamic = Areas | Warnings | Clearance | Weather,

    /// <summary>All built-in checks (<see cref="Chart"/> and <see cref="Dynamic"/>).</summary>
    All = Chart | Dynamic,
}
