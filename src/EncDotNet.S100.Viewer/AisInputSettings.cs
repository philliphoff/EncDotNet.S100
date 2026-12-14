using System.Text.Json.Serialization;

namespace EncDotNet.S100.Viewer;

/// <summary>Where an AIS input's messages come from.</summary>
internal enum AisInputKind
{
    /// <summary>NMEA 0183 over UDP or TCP, or a recording.</summary>
    Receiver,

    /// <summary>The aisstream.io internet feed, or another service that speaks its protocol.</summary>
    AisStream,

    /// <summary>Another computer that serves AIS to SoundCharts.</summary>
    Remote,

    /// <summary>An add-in that runs on this computer.</summary>
    Addin,

    /// <summary>The Open Waters internet feed, which needs no key.</summary>
    OpenWaters,
}

/// <summary>One AIS input as saved in <see cref="AisOverlaySettings.Inputs"/>.</summary>
internal sealed record AisInputSettings
{
    /// <summary>The input's stable identifier; an add-in's is its manifest's.</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>Where its messages come from.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<AisInputKind>))]
    public AisInputKind Kind { get; init; }

    /// <summary>The user's name for it, or <see langword="null"/> for the usual one.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; init; }

    /// <summary>Whether it's used. An input that's off isn't connected, and an add-in that's off has no process.</summary>
    /// <remarks>
    /// Settable so that a file without it reads as on: the source-generated
    /// reader gives every init-only property a value, the default when missing.
    /// </remarks>
    public bool IsOn { get; set; } = true;

    /// <summary>
    /// A receiver's NMEA input or a remote endpoint's address. A receiver
    /// without one uses the <c>ENCDOTNET_AIS_NMEA_INPUT</c> environment variable.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Address { get; init; }

    /// <summary>Its options by name, as invariant text. A secret is an <c>sc-secret:</c> reference, never its value.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string>? Options { get; init; }
}
