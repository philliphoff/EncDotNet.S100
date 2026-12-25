namespace EncDotNet.S100.Cli.Infrastructure.Logging;

/// <summary>
/// The CLI's own log categories (issue #2206). They're names a user types
/// after <c>--log-level</c>, so they're documented and don't follow the types
/// that log.
/// </summary>
internal static class LogCategories
{
    /// <summary>One entry for each HTTP request a serve command answers.</summary>
    public const string Requests = "S100.Http.Requests";

    /// <summary>
    /// Whether the <see cref="Requests"/> entries include the client's IP
    /// address. Nothing logs to it; it's a switch, off by default.
    /// </summary>
    public const string ClientAddress = "S100.Http.ClientAddress";

    /// <summary><c>tiles serve</c>: dataset changes, failed requests, and at debug each block rendered.</summary>
    public const string Tiles = "S100.Tiles";

    /// <summary><c>feed serve</c>: the datasets downloaded.</summary>
    public const string Feed = "S100.Feed";

    /// <summary>Datasets left out, or read with a reservation: an unsupported product or edition, a swapped axis order.</summary>
    public const string Datasets = "S100.Datasets";

    /// <summary>The conversion commands' reservations about their source.</summary>
    public const string Convert = "S100.Convert";

    /// <summary>Fleets: vessels, routes and AIS sources left out or not heard.</summary>
    public const string Fleet = "S100.Fleet";

    /// <summary>The tide station catalogue's sources.</summary>
    public const string Tides = "S100.Tides";

    /// <summary>Live data sources and the Library.</summary>
    public const string Sources = "S100.Sources";

    /// <summary>What the libraries trace, such as portrayal and Lua rule diagnostics, at debug.</summary>
    public const string Diagnostics = "S100.Diagnostics";
}
