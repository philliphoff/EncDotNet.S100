namespace EncDotNet.S100.Addins.Sdk.Alerts;

/// <summary>How urgent an alert is, after IMO's bridge alert management (MSC.302(87)).</summary>
public enum AlertSeverity
{
    /// <summary>Needs immediate attention and action: a danger to the ship. The host shows it until acknowledged.</summary>
    Alarm,

    /// <summary>Needs attention: it may become a danger. The host shows it until acknowledged.</summary>
    Warning,

    /// <summary>For awareness of a condition that doesn't warrant an alarm or a warning. The host shows it briefly.</summary>
    Caution,
}

/// <summary>What an alerts provider is doing.</summary>
public enum AlertsProviderState
{
    /// <summary>Getting ready, such as waiting for its first own-ship fix.</summary>
    Starting,

    /// <summary>Watching: alerts it raises are current.</summary>
    Watching,

    /// <summary>It can't watch, such as when a host service isn't granted. The message says why.</summary>
    Error,
}

/// <summary>An alert for the host to show.</summary>
/// <param name="Id">
/// Identifies the alert among the provider's, at most
/// <see cref="MaxIdLength"/> characters. Raising the same id again updates it.
/// </param>
/// <param name="Severity">How urgent it is.</param>
/// <param name="Title">A short title, at most <see cref="MaxTitleLength"/> characters, such as "Shoal ahead".</param>
public sealed record Alert(string Id, AlertSeverity Severity, string Title)
{
    /// <summary>The longest <see cref="Id"/>.</summary>
    public const int MaxIdLength = 128;

    /// <summary>The longest <see cref="Title"/>.</summary>
    public const int MaxTitleLength = 120;

    /// <summary>The longest <see cref="Text"/>.</summary>
    public const int MaxTextLength = 1000;

    /// <summary>A sentence or two for the user, at most <see cref="MaxTextLength"/> characters; empty for none.</summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>Where it is, as a WGS 84 latitude, in degrees; set with <see cref="Longitude"/> or not at all.</summary>
    public double? Latitude { get; init; }

    /// <summary>Where it is, as a WGS 84 longitude, in degrees; set with <see cref="Latitude"/> or not at all.</summary>
    public double? Longitude { get; init; }

    /// <summary>When the condition arose; <see langword="null"/> for when it's sent.</summary>
    public DateTimeOffset? Time { get; init; }

    /// <summary>Throws when a field is out of range.</summary>
    /// <exception cref="ArgumentException">A field is missing, too long or out of range.</exception>
    internal void Validate()
    {
        if (string.IsNullOrWhiteSpace(Id) || Id.Length > MaxIdLength)
        {
            throw new ArgumentException($"An alert's id is from 1 to {MaxIdLength} characters.", nameof(Id));
        }

        if (!Enum.IsDefined(Severity))
        {
            throw new ArgumentException($"'{Severity}' isn't a severity.", nameof(Severity));
        }

        if (string.IsNullOrWhiteSpace(Title) || Title.Length > MaxTitleLength)
        {
            throw new ArgumentException($"An alert's title is from 1 to {MaxTitleLength} characters.", nameof(Title));
        }

        if (Text is null || Text.Length > MaxTextLength)
        {
            throw new ArgumentException($"An alert's text is at most {MaxTextLength} characters.", nameof(Text));
        }

        if (Latitude.HasValue != Longitude.HasValue)
        {
            throw new ArgumentException("Set an alert's latitude and longitude together, or neither.", nameof(Latitude));
        }

        if (Latitude is { } latitude && !(latitude is >= -90 and <= 90))
        {
            throw new ArgumentException("An alert's latitude is from -90 to 90 degrees.", nameof(Latitude));
        }

        if (Longitude is { } longitude && !(longitude is >= -180 and <= 180))
        {
            throw new ArgumentException("An alert's longitude is from -180 to 180 degrees.", nameof(Longitude));
        }
    }
}
