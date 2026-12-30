using EncDotNet.S100.ExchangeSets.Protection;
using EncDotNet.S100.Viewer.Resources;

namespace EncDotNet.S100.Viewer.Services.ProtectedData;

/// <summary>Why a data-protected dataset can't be opened, as the user is told.</summary>
internal enum ProtectedDataProblem
{
    /// <summary>SoundCharts has no hardware ID.</summary>
    NoSystem,

    /// <inheritdoc cref="ProtectionFailure.PermitMissing"/>
    PermitMissing,

    /// <inheritdoc cref="ProtectionFailure.PermitInvalid"/>
    PermitInvalid,

    /// <inheritdoc cref="ProtectionFailure.PermitUntrusted"/>
    PermitUntrusted,

    /// <inheritdoc cref="ProtectionFailure.PermitExpired"/>
    PermitExpired,

    /// <inheritdoc cref="ProtectionFailure.PermitNotApplicable"/>
    PermitNotApplicable,

    /// <inheritdoc cref="ProtectionFailure.PermitForAnotherSystem"/>
    PermitForAnotherSystem,

    /// <inheritdoc cref="ProtectionFailure.WrongKey"/>
    WrongKey,

    /// <inheritdoc cref="ProtectionFailure.DataCorrupt"/>
    DataCorrupt,
}

/// <summary>Classifies and words <see cref="ProtectedDataProblem"/>s.</summary>
internal static class ProtectedDataProblems
{
    /// <summary>The problem for a library failure.</summary>
    public static ProtectedDataProblem From(ProtectionFailure failure) => failure switch
    {
        ProtectionFailure.PermitMissing => ProtectedDataProblem.PermitMissing,
        ProtectionFailure.PermitInvalid => ProtectedDataProblem.PermitInvalid,
        ProtectionFailure.PermitUntrusted => ProtectedDataProblem.PermitUntrusted,
        ProtectionFailure.PermitExpired => ProtectedDataProblem.PermitExpired,
        ProtectionFailure.PermitNotApplicable => ProtectedDataProblem.PermitNotApplicable,
        ProtectionFailure.PermitForAnotherSystem => ProtectedDataProblem.PermitForAnotherSystem,
        ProtectionFailure.WrongKey => ProtectedDataProblem.WrongKey,
        ProtectionFailure.DataCorrupt => ProtectedDataProblem.DataCorrupt,
        _ => throw new ArgumentOutOfRangeException(nameof(failure), failure, null),
    };

    /// <summary>A localized sentence saying what's wrong.</summary>
    public static string Describe(ProtectedDataProblem problem) => problem switch
    {
        ProtectedDataProblem.NoSystem => Strings.ProtectedData_NoSystem,
        ProtectedDataProblem.PermitMissing => Strings.ProtectedData_PermitMissing,
        ProtectedDataProblem.PermitInvalid => Strings.ProtectedData_PermitInvalid,
        ProtectedDataProblem.PermitUntrusted => Strings.ProtectedData_PermitUntrusted,
        ProtectedDataProblem.PermitExpired => Strings.ProtectedData_PermitExpired,
        ProtectedDataProblem.PermitNotApplicable => Strings.ProtectedData_PermitNotApplicable,
        ProtectedDataProblem.PermitForAnotherSystem => Strings.ProtectedData_PermitForAnotherSystem,
        ProtectedDataProblem.WrongKey => Strings.ProtectedData_WrongKey,
        ProtectedDataProblem.DataCorrupt => Strings.ProtectedData_DataCorrupt,
        _ => throw new ArgumentOutOfRangeException(nameof(problem), problem, null),
    };

    /// <summary>The same in a few words, to follow "3 closed:".</summary>
    public static string DescribeShort(ProtectedDataProblem problem) => problem switch
    {
        ProtectedDataProblem.NoSystem => Strings.ProtectedData_NoSystemShort,
        ProtectedDataProblem.PermitMissing => Strings.ProtectedData_PermitMissingShort,
        ProtectedDataProblem.PermitInvalid => Strings.ProtectedData_PermitInvalidShort,
        ProtectedDataProblem.PermitUntrusted => Strings.ProtectedData_PermitUntrustedShort,
        ProtectedDataProblem.PermitExpired => Strings.ProtectedData_PermitExpiredShort,
        ProtectedDataProblem.PermitNotApplicable => Strings.ProtectedData_PermitNotApplicableShort,
        ProtectedDataProblem.PermitForAnotherSystem => Strings.ProtectedData_PermitForAnotherSystemShort,
        ProtectedDataProblem.WrongKey => Strings.ProtectedData_WrongKeyShort,
        ProtectedDataProblem.DataCorrupt => Strings.ProtectedData_DataCorruptShort,
        _ => throw new ArgumentOutOfRangeException(nameof(problem), problem, null),
    };
}
