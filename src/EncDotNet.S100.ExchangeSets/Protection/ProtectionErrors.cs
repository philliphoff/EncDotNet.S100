using System.Resources;
using EncDotNet.S100.Core;

namespace EncDotNet.S100.ExchangeSets.Protection;

/// <summary>The error codes of protected data: why it can't be read.</summary>
/// <remarks>
/// S-100 Edition 5.2.1 Part 15. The codes are fixed: don't renumber one, or use
/// it for another error.
/// </remarks>
public static class ProtectionErrors
{
    private static readonly ResourceManager Text = new("EncDotNet.S100.ExchangeSets.ErrorText", typeof(ProtectionErrors).Assembly);

    /// <summary><c>SND2101</c>: there's no hardware ID to open protected data with (§15-7.3).</summary>
    public static ErrorCode HardwareIdMissing { get; } = new(2101, Text);

    /// <summary><c>SND2102</c>: <see cref="ProtectionFailure.PermitMissing"/>.</summary>
    public static ErrorCode PermitMissing { get; } = new(2102, Text);

    /// <summary><c>SND2103</c>: <see cref="ProtectionFailure.PermitInvalid"/>.</summary>
    public static ErrorCode PermitInvalid { get; } = new(2103, Text);

    /// <summary><c>SND2104</c>: <see cref="ProtectionFailure.PermitUntrusted"/>.</summary>
    public static ErrorCode PermitUntrusted { get; } = new(2104, Text);

    /// <summary><c>SND2105</c>: <see cref="ProtectionFailure.PermitExpired"/>.</summary>
    public static ErrorCode PermitExpired { get; } = new(2105, Text);

    /// <summary><c>SND2106</c>: <see cref="ProtectionFailure.PermitNotApplicable"/>.</summary>
    public static ErrorCode PermitNotApplicable { get; } = new(2106, Text);

    /// <summary><c>SND2107</c>: <see cref="ProtectionFailure.PermitForAnotherSystem"/>.</summary>
    public static ErrorCode PermitForAnotherSystem { get; } = new(2107, Text);

    /// <summary><c>SND2108</c>: <see cref="ProtectionFailure.WrongKey"/>.</summary>
    public static ErrorCode WrongKey { get; } = new(2108, Text);

    /// <summary><c>SND2109</c>: <see cref="ProtectionFailure.DataCorrupt"/>.</summary>
    public static ErrorCode DataCorrupt { get; } = new(2109, Text);

    /// <summary>Every code, in order.</summary>
    public static IReadOnlyList<ErrorCode> All { get; } =
    [
        HardwareIdMissing, PermitMissing, PermitInvalid, PermitUntrusted, PermitExpired,
        PermitNotApplicable, PermitForAnotherSystem, WrongKey, DataCorrupt,
    ];

    /// <summary>The code of a failure.</summary>
    /// <param name="failure">The failure.</param>
    public static ErrorCode Of(ProtectionFailure failure) => failure switch
    {
        ProtectionFailure.PermitMissing => PermitMissing,
        ProtectionFailure.PermitInvalid => PermitInvalid,
        ProtectionFailure.PermitUntrusted => PermitUntrusted,
        ProtectionFailure.PermitExpired => PermitExpired,
        ProtectionFailure.PermitNotApplicable => PermitNotApplicable,
        ProtectionFailure.PermitForAnotherSystem => PermitForAnotherSystem,
        ProtectionFailure.WrongKey => WrongKey,
        ProtectionFailure.DataCorrupt => DataCorrupt,
        _ => throw new ArgumentOutOfRangeException(nameof(failure), failure, null),
    };
}
