using EncDotNet.S100.Datasets.Pipelines.Portrayal;

namespace EncDotNet.S100.Viewer.Services.Sources;

/// <summary>
/// An area a source is wanted for whatever the maps show, such as the water
/// around own ship while close approach alerts are on. What an
/// <see cref="ISourceHostExtension"/> attaches can implement it: the source
/// then runs for <see cref="Areas"/> while its dataset is hidden or every view
/// is too wide, and for the area in view as well when there is one.
/// </summary>
internal interface ISourceWatchArea
{
    /// <summary>The areas, or none when only the view counts. Safe to read from any thread.</summary>
    IReadOnlyList<GeographicBounds> Areas { get; }

    /// <summary>Raised after <see cref="Areas"/> changes, on any thread. Each change asks the source again.</summary>
    event EventHandler? AreasChanged;
}
