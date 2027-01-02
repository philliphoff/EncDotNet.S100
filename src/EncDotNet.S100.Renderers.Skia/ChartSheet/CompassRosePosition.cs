namespace EncDotNet.S100.Renderers.Skia.ChartSheet;

/// <summary>
/// Placement corner for the INT 1 compass rose inside the chart neatline.
/// </summary>
public enum CompassRosePosition
{
    /// <summary>
    /// Selects a corner automatically (defaulting to top-right, or shifting to
    /// bottom-right if the title block occupies top-right).
    /// </summary>
    Auto,

    /// <summary>Places the compass rose in the top-right corner of the map area.</summary>
    TopRight,

    /// <summary>Places the compass rose in the top-left corner of the map area.</summary>
    TopLeft,

    /// <summary>Places the compass rose in the bottom-right corner of the map area.</summary>
    BottomRight,

    /// <summary>Places the compass rose in the bottom-left corner of the map area.</summary>
    BottomLeft,
}
