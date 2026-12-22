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

    /// <summary>
    /// The ids of the add-ins whose <c>alerts.provider.v1</c> alerts show, as
    /// notifications, while they are allowed. Switched on with the
    /// <b>Raise alerts</b> toggle on the add-in's row in Settings → Add-ins.
    /// </summary>
    public List<string>? AlertAddins { get; set; }
}
