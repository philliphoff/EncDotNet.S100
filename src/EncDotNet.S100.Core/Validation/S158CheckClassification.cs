namespace EncDotNet.S100.Validation;

/// <summary>
/// The class an IHO S-158 validation check gives the condition it reports
/// (<c>Classification</c> column of the S-158:100 Ed 1.0.0 and S-158:101
/// Ed 1.1.0 check lists, which spell it <c>C</c>, <c>E</c>, <c>W</c> and
/// <c>Critical Error</c>, <c>Error</c>, <c>Warning</c>).
/// </summary>
internal enum S158CheckClassification
{
    /// <summary>
    /// <c>Critical Error</c>: the data must not be released until it is
    /// fixed, because it may prevent an ECDIS loading the cell or make the
    /// display unsafe.
    /// </summary>
    CriticalError,

    /// <summary><c>Error</c>: the data must be fixed, or the producer must explain why it is right.</summary>
    Error,

    /// <summary><c>Warning</c>: the data may be wrong and should be reviewed.</summary>
    Warning,
}

/// <summary>Maps <see cref="S158CheckClassification"/> to finding severities.</summary>
internal static class S158CheckClassificationExtensions
{
    /// <summary>The severity of the findings a check of this class reports.</summary>
    public static ValidationSeverity ToSeverity(this S158CheckClassification classification) => classification switch
    {
        S158CheckClassification.CriticalError => ValidationSeverity.Critical,
        S158CheckClassification.Error => ValidationSeverity.Error,
        _ => ValidationSeverity.Warning,
    };
}
