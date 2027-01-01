using System.Resources;

namespace EncDotNet.S100.Core;

/// <summary>
/// The error codes of opening and saving files, and the one for an error nobody
/// foresaw. <see cref="CodedError.From"/> chooses the code of an exception.
/// </summary>
/// <remarks>The codes are fixed: don't renumber one, or use it for another error.</remarks>
public static class FileErrors
{
    private static readonly ResourceManager Text = new("EncDotNet.S100.Core.ErrorText", typeof(FileErrors).Assembly);

    /// <summary><c>SND1001</c>: a file or folder isn't there.</summary>
    public static ErrorCode NotFound { get; } = new(1001, Text, saysEnough: true);

    /// <summary><c>SND1002</c>: the operating system doesn't allow reading or writing a file.</summary>
    public static ErrorCode AccessDenied { get; } = new(1002, Text, saysEnough: true);

    /// <summary><c>SND1003</c>: reading or writing a file failed.</summary>
    public static ErrorCode ReadWriteFailed { get; } = new(1003, Text);

    /// <summary><c>SND1004</c>: a file's content isn't what its format requires.</summary>
    public static ErrorCode Damaged { get; } = new(1004, Text);

    /// <summary><c>SND1005</c>: a dataset lacks something its product specification requires.</summary>
    public static ErrorCode SchemaInvalid { get; } = new(1005, Text);

    /// <summary><c>SND1006</c>: a dataset uses a part of its specification that isn't implemented.</summary>
    public static ErrorCode FeatureNotSupported { get; } = new(1006, Text);

    /// <summary><c>SND1007</c>: a file needs something that isn't implemented.</summary>
    public static ErrorCode NotSupported { get; } = new(1007, Text);

    /// <summary><c>SND1008</c>: no product recognises a file.</summary>
    public static ErrorCode TypeUnrecognized { get; } = new(1008, Text);

    /// <summary><c>SND1009</c>: an exchange set has no catalogue, or an empty one.</summary>
    public static ErrorCode CatalogueMissing { get; } = new(1009, Text);

    /// <summary><c>SND1010</c>: a folder or an S-57 exchange set has no cells to draw.</summary>
    public static ErrorCode NoDatasets { get; } = new(1010, Text);

    /// <summary><c>SND1011</c>: a file isn't a route.</summary>
    public static ErrorCode RouteUnrecognized { get; } = new(1011, Text);

    /// <summary><c>SND1012</c>: a route file's version isn't supported.</summary>
    public static ErrorCode RouteVersionNotSupported { get; } = new(1012, Text);

    /// <summary><c>SND1013</c>: a route has fewer than two waypoints.</summary>
    public static ErrorCode RouteTooShort { get; } = new(1013, Text);

    /// <summary><c>SND9001</c>: an error that has no code of its own.</summary>
    public static ErrorCode Unexpected { get; } = new(9001, Text);

    /// <summary>Every code, in order.</summary>
    public static IReadOnlyList<ErrorCode> All { get; } =
    [
        NotFound, AccessDenied, ReadWriteFailed, Damaged, SchemaInvalid, FeatureNotSupported, NotSupported,
        TypeUnrecognized, CatalogueMissing, NoDatasets, RouteUnrecognized, RouteVersionNotSupported,
        RouteTooShort, Unexpected,
    ];
}
