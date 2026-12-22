using System.Text.Json.Serialization;

namespace EncDotNet.S100.Viewer;

/// <summary>One own-ship position input saved in <see cref="ViewerSettings.PositionInputs"/>.</summary>
public sealed record PositionInputSettings
{
    /// <summary>Stable identifier of the input; for local add-ins, matches the manifest id.</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>Where its fixes come from.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<PositionInputKind>))]
    public PositionInputKind Kind { get; init; }

    /// <summary>Optional user-supplied display name, or <see langword="null"/> for the default.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; init; }

    /// <summary>Whether the input is enabled. Off inputs are not connected and off add-ins have no process.</summary>
    public bool IsOn { get; set; } = true;

    /// <summary>Endpoint address (NMEA spec, <c>gpsd</c> host[:port], or remote gRPC URI).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Address { get; init; }

    /// <summary>Option key/value pairs. Secrets are stored as <c>sc-secret:</c> references, never plain text.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string>? Options { get; init; }
}
