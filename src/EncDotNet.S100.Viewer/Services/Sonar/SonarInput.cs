using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Sonar;
using EncDotNet.S100.DynamicSources.Sonar.Transport;
using EncDotNet.S100.Nmea;
using EncDotNet.S100.Viewer.Resources;

namespace EncDotNet.S100.Viewer.Services.Sonar;

/// <summary>Where a sonar input's pings come from.</summary>
internal enum SonarInputKind
{
    /// <summary>Made up from the loaded charts at own ship's position, for demonstration and testing.</summary>
    Simulator,

    /// <summary>A sonar, or a bridge to one, sending ping messages over the network.</summary>
    PingFrames,

    /// <summary>An echo sounder's depths on an NMEA 0183 input.</summary>
    Nmea,

    /// <summary>A capture file, played back where and as it was recorded.</summary>
    Recording,

    /// <summary>An add-in: a program on this computer that offers <c>sonar.provider.v1</c>.</summary>
    Addin,

    /// <summary>A <c>sonar.provider.v1</c> service at an address.</summary>
    Remote,

    /// <summary>A source of an applied input set. It's never in the user's list or the settings.</summary>
    InputSet,
}

/// <summary>One sonar in the list: where its pings come from and where its transducer is. Lengths are in metres.</summary>
internal sealed record SonarInput
{
    /// <summary>The simulator's id. There's always one, and it can't be removed.</summary>
    public const string SimulatorId = "simulator";

    /// <summary>The id of the input given by <c>--sonar-input</c>.</summary>
    public const string StartupId = "startup";

    /// <summary>The largest clock correction, in seconds.</summary>
    public const double MaximumClockCorrection = 3600;

    /// <summary>The simulator as it is before the user changes anything: the input in use.</summary>
    public static SonarInput Simulator { get; } = new() { Id = SimulatorId, Kind = SonarInputKind.Simulator, IsOn = true };

    /// <summary>The input's id.</summary>
    public required string Id { get; init; }

    /// <summary>Where its pings come from.</summary>
    public required SonarInputKind Kind { get; init; }

    /// <summary>No options.</summary>
    public static IReadOnlyDictionary<string, string> NoOptions { get; } = new Dictionary<string, string>();

    /// <summary>The user's name for it, or <see langword="null"/> for the default.</summary>
    public string? Name { get; init; }

    /// <summary>Its address, or a recording's file, or an add-in's id; empty for the simulator.</summary>
    public string Address { get; init; } = string.Empty;

    /// <summary>Whether it's used while the sonar is on.</summary>
    public bool IsOn { get; init; }

    /// <summary>How far the transducer is behind the bow.</summary>
    public double TransducerAftOfBow { get; init; } = 2;

    /// <summary>How far the transducer is to starboard of the centreline; negative to port.</summary>
    public double TransducerStarboard { get; init; }

    /// <summary>How deep the transducer is below the waterline.</summary>
    public double TransducerDepth { get; init; } = 2;

    /// <summary>Seconds added to the time of each ping, to put it on own ship's clock.</summary>
    public double ClockCorrection { get; init; }

    /// <summary>
    /// An add-in's or endpoint's options, with a reference in place of each
    /// secret. The same object until the options change.
    /// </summary>
    public IReadOnlyDictionary<string, string>? Options { get; init; }

    /// <summary>Whether an add-in or endpoint said, when it was last connected, that its pings are made up.</summary>
    public bool IsSimulated { get; init; }

    /// <summary>The source, for an input set's; <see langword="null"/> for the user's own, which are opened from their address.</summary>
    public ISonarSource? Source { get; init; }

    /// <summary>Whether its soundings are taken now, made up or played back.</summary>
    public DynamicSourceKind SourceKind => Kind switch
    {
        SonarInputKind.Simulator => DynamicSourceKind.Simulated,
        SonarInputKind.Addin or SonarInputKind.Remote when IsSimulated => DynamicSourceKind.Simulated,
        SonarInputKind.Recording => DynamicSourceKind.Replayed,
        SonarInputKind.InputSet when Source is { } source => source.Metadata.Kind,
        _ => DynamicSourceKind.Live,
    };

    /// <summary>The name to show.</summary>
    public string DisplayName => Name ?? Kind switch
    {
        SonarInputKind.Simulator => Strings.Sonar_Input_Simulator,
        SonarInputKind.Recording => Path.GetFileName(Address),
        _ => Address,
    };

    /// <summary>The place of the transducer on own ship's hull.</summary>
    /// <param name="geometry">Own ship's dimensions, or <see langword="null"/> when they aren't known.</param>
    /// <returns>The place, from the position that own ship reports.</returns>
    public SonarTransducerOffsets Offsets(DynamicVesselGeometry? geometry) => geometry is null
        ? new SonarTransducerOffsets { StarboardMetres = TransducerStarboard, DepthBelowWaterlineMetres = TransducerDepth }
        : SonarTransducerOffsets.FromHull(geometry, TransducerAftOfBow, TransducerStarboard, TransducerDepth);

    /// <summary>Whether two inputs give the same soundings: a new name or switch doesn't change them.</summary>
    /// <param name="other">The other input.</param>
    public bool SoundsLike(SonarInput other) => this with { Name = null, IsOn = false } == other with { Name = null, IsOn = false };

    /// <summary>Checks an address, or a recording's file.</summary>
    /// <param name="kind">The kind of input it's for.</param>
    /// <param name="address">The address.</param>
    /// <returns>What's wrong with it, for the user; <see langword="null"/> when it's fine.</returns>
    public static string? AddressError(SonarInputKind kind, string address)
    {
        switch (kind)
        {
            case SonarInputKind.PingFrames:
                return PacketSonarSource.ForPingFrames("check", "check", address, TimeProvider.System) is null
                    ? Strings.SonarInputs_Error_PingAddress
                    : null;
            case SonarInputKind.Nmea:
                // A recorded file's depths would be placed where own ship is now.
                return NmeaInput.Parse(address) is not null && NmeaLineHub.NormalizeSpec(address) is { } spec
                    && (spec.StartsWith("udp://", StringComparison.OrdinalIgnoreCase) || spec.StartsWith("tcp://", StringComparison.OrdinalIgnoreCase))
                    ? null
                    : Strings.SonarInputs_Error_NmeaAddress;
            case SonarInputKind.Recording:
                return File.Exists(address) ? null : Strings.SonarInputs_Error_File;
            case SonarInputKind.Remote:
                return RemoteAddress(address) is null ? Strings.SonarInputs_Error_Remote : null;
            default:
                return null;
        }
    }

    /// <summary>Reads a remote endpoint's address: https, or http on this computer, with no user name, password or path.</summary>
    /// <param name="address">The address.</param>
    /// <returns>The address, or <see langword="null"/> when it can't be used.</returns>
    public static Uri? RemoteAddress(string address) =>
        Uri.TryCreate(address.Trim(), UriKind.Absolute, out var uri) && AddinChannelFactory.IsAllowedRemoteAddress(uri)
            && uri.UserInfo.Length == 0 && uri.PathAndQuery == "/" && uri.Fragment.Length == 0 ? uri : null;

    /// <summary>Reads a <c>--sonar-input</c> value.</summary>
    /// <param name="value">
    /// <c>simulator</c>; <c>udp:PORT</c>, <c>udp://ADDRESS:PORT</c> or
    /// <c>tcp://HOST:PORT</c> for ping messages; <c>nmea:</c> before any of
    /// those for an echo sounder; <c>recording:PATH</c>; or
    /// <c>https://HOST:PORT</c> for a remote endpoint.
    /// </param>
    /// <param name="error">What's wrong with the value, in English, or <see langword="null"/>.</param>
    /// <returns>The input, switched on, or <see langword="null"/> when the value is wrong.</returns>
    public static SonarInput? FromStartupValue(string value, out string? error)
    {
        ArgumentNullException.ThrowIfNull(value);
        const string nmea = "nmea:";
        const string recording = "recording:";
        value = value.Trim();
        error = null;
        if (value.Equals(SimulatorId, StringComparison.OrdinalIgnoreCase))
            return Simulator;
        var (kind, address) = value.StartsWith(nmea, StringComparison.OrdinalIgnoreCase) ? (SonarInputKind.Nmea, value[nmea.Length..].Trim())
            : value.StartsWith(recording, StringComparison.OrdinalIgnoreCase) ? (SonarInputKind.Recording, FullPath(value[recording.Length..].Trim()))
            : value.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? (SonarInputKind.Remote, value)
            : (SonarInputKind.PingFrames, value);
        if (AddressError(kind, address) is null)
            return new SonarInput { Id = StartupId, Kind = kind, Address = address, IsOn = true };
        error = kind == SonarInputKind.Recording
            ? $"the recording '{address}' doesn't exist."
            : $"'{value}' isn't a sonar input. Use simulator, udp:PORT, udp://ADDRESS:PORT, tcp://HOST:PORT, nmea:udp:PORT, nmea:tcp://HOST:PORT, recording:PATH or https://HOST:PORT.";
        return null;
    }

    private static string FullPath(string path) => path.Length == 0 ? path : Path.GetFullPath(path);
}
