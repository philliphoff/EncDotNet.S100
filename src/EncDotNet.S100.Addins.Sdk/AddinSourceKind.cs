namespace EncDotNet.S100.Addins.Sdk;

/// <summary>Whether what a provider reports is real and current.</summary>
public enum AddinSourceKind
{
    /// <summary>Real, and reported as it happens.</summary>
    Live,

    /// <summary>Made up, for training, a demonstration or a test.</summary>
    Simulated,

    /// <summary>Real, but recorded earlier and played back.</summary>
    Replayed,
}
