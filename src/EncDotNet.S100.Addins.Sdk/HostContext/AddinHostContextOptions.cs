using EncDotNet.S100.Addins.Protocol;

namespace EncDotNet.S100.Addins.Sdk;

/// <summary>
/// Where <see cref="IHostContext"/> reaches the host's services. By default
/// it's read from <see cref="AddinHostServices.UnixSocketEnvironmentVariable"/>
/// and <see cref="AddinHostServices.TokenEnvironmentVariable"/>, which the host
/// sets when it starts the add-in; a test sets it to its own services.
/// </summary>
public sealed class AddinHostContextOptions
{
    /// <summary>The host's socket, or <see langword="null"/> without a host.</summary>
    public string? SocketPath { get; set; }

    /// <summary>The token to send with every call, or <see langword="null"/> without a host.</summary>
    public string? Token { get; set; }
}
