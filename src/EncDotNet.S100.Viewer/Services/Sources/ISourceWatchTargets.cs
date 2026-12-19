namespace EncDotNet.S100.Viewer.Services.Sources;

/// <summary>
/// Specific vessels (by MMSI) a source is wanted for whatever the maps show,
/// such as pinned vessels that should keep updating while their dataset is
/// hidden or every view is too wide. What an
/// <see cref="ISourceHostExtension"/> attaches can implement it: the source
/// then runs for <see cref="Mmsis"/> while its dataset is hidden or every view
/// is too wide, and for the area in view as well when there is one.
/// </summary>
internal interface ISourceWatchTargets
{
    /// <summary>The watched vessel MMSIs, or empty when none are watched. Safe to read from any thread.</summary>
    IReadOnlySet<uint> Mmsis { get; }

    /// <summary>Raised after <see cref="Mmsis"/> changes, on any thread. Each change updates the source.</summary>
    event EventHandler? TargetsChanged;
}
