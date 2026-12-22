using EncDotNet.S100.DynamicSources;

namespace EncDotNet.S100.Portrayals.Application;

/// <summary>
/// The colours a <see cref="VesselMark"/> can take. None is the red or amber
/// of an alert, so a marked vessel never reads as one that alerts.
/// </summary>
public enum VesselMarkColour
{
    /// <summary>Teal (Day <c>#0F766E</c>).</summary>
    Teal,

    /// <summary>Violet (Day <c>#7C3AED</c>).</summary>
    Violet,

    /// <summary>Blue (Day <c>#1D4ED8</c>).</summary>
    Blue,

    /// <summary>Slate (Day <c>#475569</c>).</summary>
    Slate,

    /// <summary>Olive green (Day <c>#4D7C0F</c>).</summary>
    Olive,

    /// <summary>Sky blue (Day <c>#0369A1</c>).</summary>
    Sky,
}

/// <summary>
/// A vessel the user marked: <see cref="VesselPortrayal"/> rings it in
/// <see cref="Colour"/> and writes <see cref="Label"/> beside it. A host
/// gives marks with <see cref="VesselPortrayalOptions.Marks"/>.
/// </summary>
/// <param name="Colour">The ring's and the label's colour.</param>
/// <param name="Label">A short label, such as <c>"DG · Pilot"</c>.</param>
public sealed record VesselMark(VesselMarkColour Colour, string Label);

/// <summary>Gives the mark of a vessel, or <see langword="null"/> for none. Called on any thread.</summary>
/// <param name="feature">The vessel.</param>
public delegate VesselMark? VesselMarkProvider(DynamicFeature feature);
