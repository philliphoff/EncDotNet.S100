namespace EncDotNet.S100.Datasets.S101.Validation;

/// <summary>
/// What a <c>valueOfSounding</c> cell of an S-158:101 linked table
/// (<c>101_1236</c>, <c>101_1247</c>, <c>101_1261</c>, <c>101_1272</c>)
/// allows. A cell such as <c>not present, or unknown</c> sets more than one flag.
/// </summary>
[Flags]
internal enum S158SoundingCondition
{
    /// <summary>Nothing is allowed.</summary>
    None = 0,

    /// <summary><c>not present</c>: the attribute is absent.</summary>
    NotPresent = 1,

    /// <summary><c>unknown</c>: the attribute is present with no value.</summary>
    Unknown = 2,

    /// <summary><c>&lt; 0</c>: a drying height.</summary>
    Negative = 4,

    /// <summary><c>0</c>.</summary>
    Zero = 8,

    /// <summary><c>&gt; 0</c>.</summary>
    Positive = 16,

    /// <summary>Anything, absence included: the table has no <c>valueOfSounding</c> column.</summary>
    Any = NotPresent | Unknown | Negative | Zero | Positive,
}

/// <summary>Tests a sounding against an <see cref="S158SoundingCondition"/>.</summary>
internal static class S158SoundingConditionExtensions
{
    /// <summary>Tests <c>valueOfSounding</c> against the condition.</summary>
    /// <param name="condition">The condition.</param>
    /// <param name="present">Whether the attribute is present.</param>
    /// <param name="value">Its value in metres, or <see langword="null"/> when it is unknown.</param>
    /// <returns><see langword="true"/> when the condition allows it.</returns>
    public static bool Matches(this S158SoundingCondition condition, bool present, double? value)
    {
        var flag = !present ? S158SoundingCondition.NotPresent
            : value is not { } v ? S158SoundingCondition.Unknown
            : v < 0 ? S158SoundingCondition.Negative
            : v > 0 ? S158SoundingCondition.Positive
            : S158SoundingCondition.Zero;
        return (condition & flag) != 0;
    }
}
