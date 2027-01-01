using System.Globalization;
using EncDotNet.S100.Core;
using EncDotNet.S100.Viewer.Resources;

namespace EncDotNet.S100.Viewer.Services;

/// <summary>Why a file isn't shown as a route: an error in it, or a newer edition that's already open.</summary>
internal sealed record RouteRefusal
{
    private readonly int _openEdition;

    /// <summary>The file has an error.</summary>
    /// <param name="error">What's wrong with it.</param>
    public RouteRefusal(CodedError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        Error = error;
    }

    /// <summary>A newer edition of the route is open.</summary>
    /// <param name="openEdition">The edition that's open.</param>
    public RouteRefusal(int openEdition) => _openEdition = openEdition;

    /// <summary>What's wrong with the file; <see langword="null"/> when a newer edition is open, which is a choice and not an error.</summary>
    public CodedError? Error { get; }

    /// <summary>The line the viewer shows, in its language.</summary>
    public string Text => Error is { } error
        ? ErrorText.WithDetail(error)
        : string.Format(CultureInfo.CurrentCulture, Strings.Received_OlderEditionFormat, _openEdition);

    /// <summary>The same for MCP, always in English and with the error's code.</summary>
    public string EnglishText => Error?.ToString()
        ?? string.Create(CultureInfo.InvariantCulture, $"Not shown as a route: edition {_openEdition} of this route is already open.");
}
