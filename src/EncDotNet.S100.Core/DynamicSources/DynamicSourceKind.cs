namespace EncDotNet.S100.DynamicSources;

/// <summary>Whether what a live source reports is real and current.</summary>
/// <remarks>
/// Every AIS, position and sonar source says which it is, so an application can
/// tell its user when what's shown isn't happening now.
/// </remarks>
public enum DynamicSourceKind
{
    /// <summary>Real, and reported as it happens.</summary>
    Live,

    /// <summary>Made up, for training, a demonstration or a test.</summary>
    Simulated,

    /// <summary>Real, but recorded earlier and played back.</summary>
    Replayed,
}
