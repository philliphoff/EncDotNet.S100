namespace EncDotNet.S100.Renderers.Skia.ChartSheet;

/// <summary>
/// Placement corner for the nautical chart title and metadata block inside the
/// chart neatline.
/// </summary>
public enum TitleBlockPosition
{
    /// <summary>
    /// Selects a corner automatically (defaulting to top-left, or shifting to
    /// bottom-left if the compass rose occupies top-left).
    /// </summary>
    Auto,

    /// <summary>Places the title block in the top-left corner of the map area.</summary>
    TopLeft,

    /// <summary>Places the title block in the top-right corner of the map area.</summary>
    TopRight,

    /// <summary>Places the title block in the bottom-left corner of the map area.</summary>
    BottomLeft,

    /// <summary>Places the title block in the bottom-right corner of the map area.</summary>
    BottomRight,
}
