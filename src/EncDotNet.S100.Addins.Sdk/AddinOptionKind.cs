namespace EncDotNet.S100.Addins.Sdk;

/// <summary>
/// The kind of an add-in option, which decides how the host's settings form
/// shows and checks it. Mirrors <c>OptionKind</c> in
/// <c>encdotnet.s100.addins.v1</c>.
/// </summary>
public enum AddinOptionKind
{
    /// <summary>Free text.</summary>
    Text,

    /// <summary>A secret, such as an API key, kept in the host's secret store.</summary>
    Secret,

    /// <summary><c>true</c> or <c>false</c>.</summary>
    Boolean,

    /// <summary>A whole number.</summary>
    Integer,

    /// <summary>A finite number.</summary>
    Number,

    /// <summary>A non-negative <see cref="TimeSpan"/> in the invariant <c>c</c> format, such as <c>00:00:10</c>.</summary>
    Duration,

    /// <summary>An absolute URL.</summary>
    Url,

    /// <summary>One of a fixed list of choices.</summary>
    Choice,
}
