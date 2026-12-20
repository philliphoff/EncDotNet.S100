namespace EncDotNet.S100.Addins.Sdk;

/// <summary>How an add-in was asked to listen.</summary>
public enum AddinTransport
{
    /// <summary>
    /// On a Unix domain socket, from <c>--uds</c> or <c>S100_ADDIN_UDS_PATH</c>:
    /// a local add-in that the host started.
    /// </summary>
    UnixSocket,

    /// <summary>
    /// On a TCP port of this computer, from <c>--port</c>: an add-in run by hand,
    /// which the user adds to the host as a remote endpoint.
    /// </summary>
    Tcp,
}
