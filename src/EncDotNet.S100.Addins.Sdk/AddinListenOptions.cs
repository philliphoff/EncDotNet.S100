using System.Globalization;
using EncDotNet.S100.Addins.Protocol;

namespace EncDotNet.S100.Addins.Sdk;

/// <summary>Where the add-in listens, from its command line and environment.</summary>
internal sealed record AddinListenOptions(AddinTransport Transport, string? SocketPath, int Port)
{
    public const string SocketArgument = "--uds";
    public const string PortArgument = "--port";

    /// <summary>
    /// Reads <c>--port &lt;number&gt;</c>, then <c>--uds &lt;path&gt;</c>, then
    /// <c>S100_ADDIN_UDS_PATH</c>; <c>null</c> when none is given.
    /// </summary>
    public static AddinListenOptions? Parse(IReadOnlyList<string> args, Func<string, string?> environment)
    {
        if (ArgumentAfter(args, PortArgument) is { } portText)
        {
            return int.TryParse(portText, NumberStyles.None, CultureInfo.InvariantCulture, out var port) && port <= 65535
                ? new AddinListenOptions(AddinTransport.Tcp, null, port)
                : throw new ArgumentException($"{PortArgument} must be a port number from 0 to 65535, not '{portText}'.", nameof(args));
        }

        var socketPath = ArgumentAfter(args, SocketArgument)
            ?? environment(AddinCapabilities.UnixSocketEnvironmentVariable);
        return string.IsNullOrWhiteSpace(socketPath)
            ? null
            : new AddinListenOptions(AddinTransport.UnixSocket, socketPath, 0);
    }

    private static string? ArgumentAfter(IReadOnlyList<string> args, string name)
    {
        for (var i = 0; i < args.Count - 1; i++)
        {
            if (string.Equals(args[i], name, StringComparison.Ordinal))
            {
                return args[i + 1];
            }
        }

        return null;
    }
}
