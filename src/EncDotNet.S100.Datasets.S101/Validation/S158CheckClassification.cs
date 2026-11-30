namespace EncDotNet.S100.Datasets.S101.Validation;

/// <summary>
/// The class an IHO S-158 validation check gives the condition it reports
/// (S-158:101 Ed 1.1.0, <c>Classification</c> column).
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
