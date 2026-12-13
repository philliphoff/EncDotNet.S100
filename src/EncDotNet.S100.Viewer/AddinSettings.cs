namespace EncDotNet.S100.Viewer;

/// <summary>
/// Generic settings for local out-of-process gRPC add-ins across all
/// capabilities. Persisted under <see cref="ViewerSettings.Addins"/>.
/// </summary>
internal sealed class AddinSettings
{
    /// <summary>
    /// Optional additional directories to scan for drop-in add-in manifests
    /// (<c>addin.json</c>), in addition to <see cref="ViewerDataPaths.AddinsDirectory"/>.
    /// </summary>
    public List<string>? SearchDirectories { get; set; }
}
