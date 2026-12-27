namespace EncDotNet.S100.Addins.Protocol;

/// <summary>
/// Identifiers, environment variables and the call metadata of the
/// host-context services: the gRPC services in <c>encdotnet.s100.host.v1</c>
/// that a host serves to its local add-ins, so an add-in can read the host's
/// context, such as own ship, with the user's permission.
/// </summary>
/// <remarks>
/// An add-in declares the services it reads in <c>hostServices</c> in
/// <c>addin.json</c> and in <c>GetManifest</c>. The host serves them on a
/// second Unix domain socket for each launch, named by
/// <see cref="UnixSocketEnvironmentVariable"/>, and checks the token in
/// <see cref="TokenEnvironmentVariable"/>, sent as the
/// <see cref="TokenMetadataKey"/> metadata entry, on each call. See
/// <c>docs/design/addin-host-context.md</c>.
/// </remarks>
public static class AddinHostServices
{
    /// <summary>Service identifier of own ship: position, motion and the vessel's dimensions.</summary>
    public const string OwnShipV1 = "host.ownship.v1";

    /// <summary>Service identifier of the environment: depths, with their sources and the water level, at given points.</summary>
    public const string EnvironmentV1 = "host.environment.v1";

    /// <summary>Service identifier of the view: the areas, scales and times the host's maps show, and the display palette.</summary>
    public const string ViewV1 = "host.view.v1";

    /// <summary>Service identifier of managed fleets: fleet definitions, vessels, assigned voyages, passage risk and active fleet alerts.</summary>
    public const string FleetV1 = "host.fleet.v1";

    /// <summary>
    /// Environment variable that gives a local add-in the path of the Unix
    /// domain socket on which the host serves the host-context services. Unset
    /// when the add-in declares none, or the host serves none.
    /// </summary>
    public const string UnixSocketEnvironmentVariable = "S100_ADDIN_HOST_UDS_PATH";

    /// <summary>Environment variable that gives a local add-in the token for this launch.</summary>
    public const string TokenEnvironmentVariable = "S100_ADDIN_HOST_TOKEN";

    /// <summary>Call metadata entry that carries the token on each call to a host-context service.</summary>
    public const string TokenMetadataKey = "s100-addin-host-token";

    /// <summary>
    /// Separator between a service identifier and a scope, such as
    /// <c>host.ownship.v1:dimensions</c>. Reserved: no scope is defined, and a
    /// host refuses a manifest that names one.
    /// </summary>
    public const char ScopeSeparator = ':';

    /// <summary>
    /// Whether <paramref name="id"/> is a well-formed service identifier:
    /// <c>host.</c>, a name of lowercase letters, digits and <c>-</c>, and a
    /// version such as <c>.v1</c>. A scope makes it ill-formed.
    /// </summary>
    /// <param name="id">The identifier to check.</param>
    /// <returns><see langword="true"/> when <paramref name="id"/> is well-formed.</returns>
    public static bool IsValidId(string? id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > AddinIdentifiers.MaxLength || !id.StartsWith("host.", StringComparison.Ordinal))
        {
            return false;
        }

        var parts = id.Split('.');
        if (parts.Length != 3 || parts[1].Length == 0 || parts[2].Length < 2 || parts[2][0] != 'v')
        {
            return false;
        }

        foreach (var ch in parts[1])
        {
            if (!(char.IsAsciiLetterLower(ch) || char.IsAsciiDigit(ch) || ch == '-'))
            {
                return false;
            }
        }

        return parts[2].AsSpan(1).IndexOfAnyExceptInRange('0', '9') < 0 && parts[2][1] != '0';
    }
}
